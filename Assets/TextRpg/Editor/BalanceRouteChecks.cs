using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    // Deterministic, authored-content simulations. This is not a timed human playtest.
    public static class BalanceRouteChecks
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Output = "Docs/Development/Week10";
        private static RpgEventMap map;
        private static RpgPlayerState authored;
        private static readonly List<Row> rows = new List<Row>();
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();

        [Serializable]
        private sealed class Row
        {
            public string scenario, stage, coordinate, encounter, action, inventory;
            public int hpBefore, hpAfter, maxHealth, strength, agility, intelligence, luck, turns;
            public bool alive, pending, combatWon;
        }

        [Serializable]
        private sealed class Results
        {
            public string method = "Actual Unity assets and runtime rules; deterministic simulation, not a timed human test";
            public string route = "A1 -> B2 -> C2 -> D2 -> E3 -> F4";
            public List<string> passed, failed;
            public List<Row> rows;
        }

        private sealed class RunState
        {
            public RpgPlayerState player;
            public RpgEventSession session;
            public RpgMapTravel travel;
        }

        [MenuItem("Tools/Text RPG/Run balance route checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run balance checks in Edit mode.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] original = EditorSceneManager.GetSceneManagerSetup();
            rows.Clear(); passed.Clear(); failed.Clear();
            try
            {
                EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
                var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
                Require(controller != null, "The saved scene has no authored player.");
                authored = Copy(controller.Player);
                map = AssetDatabase.LoadAssetAtPath<RpgEventMap>("Assets/TextRpg/Examples/Example Event Map.asset");
                Require(map != null && map.IsValid(out _), "The example map is invalid.");
                Check("six-cell basic route reaches the goal with health and earned resources", () => Tutorial(false));
                Check("a failed experiment costs one item but does not block the six-cell route", () => Tutorial(true));
                Check("attack and skill/guard policies are measured against all three actual enemies", CompareCombatPolicies);
                Check("prepared three-enemy challenge remains survivable with exploration growth and rest", PreparedChallenge);
                Check("weak fire and quantity shortfall spend exactly one item and close the encounter", FailureCosts);
                Check("two-unit successful reaction costs two and improves recovery over basic rest", ResinRecovery);
                Check("flee has no reward and resolved victories cannot be farmed", ReplayAndFlee);
                WriteResults();
                if (failed.Count > 0) throw new InvalidOperationException(failed.Count + " balance route checks failed. See " + Output + "/balance-results.md");
                Debug.Log(passed.Count + " balance route checks passed. " + Output);
            }
            finally
            {
                if (original.Any(s => s.isLoaded && s.isActive && !string.IsNullOrEmpty(s.path))) EditorSceneManager.RestoreSceneManagerSetup(original);
                else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static void Check(string name, Action action)
        {
            try { action(); passed.Add(name); }
            catch (Exception error) { failed.Add(name + ": " + error.Message); Debug.LogError("FAIL " + name + ": " + error); }
        }

        private static RpgPlayerState Copy(RpgPlayerState player)
            => (RpgPlayerState)typeof(RpgPlayerState).GetMethod("Copy", Hidden).Invoke(player, null);

        private static RunState Fresh()
        {
            var player = Copy(authored);
            var session = new RpgEventSession(player);
            return new RunState { player = player, session = session, travel = new RpgMapTravel(session, map, 0, 1, true) };
        }

        private static void Enter(RunState state, int column, int row)
        { Require(state.session.TryEnter(map, column, row, out string error), error); }

        private static void Choose(RunState state, int index)
        { Require(state.session.TryChoose(index, out string error), error); }

        private static int Fight(RunState state, bool skills)
        {
            int turns = 0;
            while (state.session.IsInCombat && turns < 100)
            {
                Choose(state, skills ? state.session.Combat.Focus > 0 ? 2 : 1 : 0);
                turns++;
            }
            Require(!state.session.IsInCombat, "A combat policy did not terminate within 100 actions.");
            return turns;
        }

        private static void Tutorial(bool failedExperiment)
        {
            var state = Fresh();
            string scenario = failedExperiment ? "tutorial-after-failure" : "tutorial-basic";
            int bandages = state.player.CountItem(Item("Bandage.asset"));
            Vector2Int[] cells = { new Vector2Int(0, 1), new Vector2Int(1, 2), new Vector2Int(2, 2), new Vector2Int(3, 2), new Vector2Int(4, 3), new Vector2Int(5, 4) };
            for (int step = 0; step < cells.Length; step++)
            {
                var cell = cells[step];
                if (step == 0) Enter(state, cell.x, cell.y);
                else Require(state.travel.TryMoveTo(cell.x, cell.y, out string error), error);
                string title = state.session.CurrentTitle;
                int before = state.player.Health, turns = 0;
                string action;
                if (step == 0 && failedExperiment)
                {
                    Require(state.session.TryUseItem(Item("Bandage.asset"), out string error), error);
                    Require(!state.session.HasPendingChoice && state.player.CountItem(Item("Bandage.asset")) == bandages - 1,
                        "The unsuitable A1 bandage experiment did not cost exactly one and close the cell.");
                    action = "wrong bandage attempt (cost1, event ends)";
                }
                else if (state.session.IsInCombat)
                {
                    turns = Fight(state, true);
                    Require(state.player.IsAlive && state.session.LastCheckSucceeded, "The beginner route could not defeat the wolf.");
                    action = "skill; guard when focus is empty";
                }
                else
                {
                    // Observe B2, cross D2, take E3's safe detour; investigate the spring
                    // when A1 supplied intelligence, otherwise take its safe rest option.
                    int choice = step == 4 || (step == 5 && failedExperiment) ? 1 : 0;
                    action = state.session.CurrentChoices[choice].label;
                    Choose(state, choice);
                }
                Record(scenario, "step" + (step + 1), cell.x, cell.y, title, action, state, before, turns);
                Require(!state.session.HasPendingChoice && state.player.IsAlive, "A tutorial step left an unresolved or dead exploration.");
            }
            var saved = SessionProgress(state);
            Require(saved.completedCells.Count >= 6 && saved.completedCells.Contains(17) && saved.completedCells.Contains(50),
                "The six-cell route did not complete C2, F4 and six distinct encounters.");
            Require(state.player.Health >= 50, "The beginner/failure route leaves too little health for further exploration.");
            if (!failedExperiment) Require(state.player.CountItem(Item("Healing Herb.asset")) >= 5, "The resource route did not preserve its herb rewards.");
        }

        private static void CompareCombatPolicies()
        {
            foreach (Vector2Int cell in EnemyCells())
                foreach (bool skills in new[] { false, true })
                {
                    var state = Fresh();
                    Enter(state, cell.x, cell.y);
                    string title = state.session.CurrentTitle;
                    int before = state.player.Health, turns = Fight(state, skills);
                    Record(skills ? "combat-skill-guard" : "combat-attack-only", "fresh-player", cell.x, cell.y, title,
                        skills ? "skill; guard at focus0" : "attack only", state, before, turns);
                    // Late bosses are allowed to punish an unprepared entry-level player.
                    if (cell.x == 2) Require(state.player.IsAlive && state.session.LastCheckSucceeded, "The first wolf is not survivable with a basic combat policy.");
                }
            var attackWolf = rows.First(r => r.scenario == "combat-attack-only" && r.coordinate == "C2");
            var skillWolf = rows.First(r => r.scenario == "combat-skill-guard" && r.coordinate == "C2");
            Require(skillWolf.turns <= attackWolf.turns, "Skill use offers no action-efficiency benefit against the first wolf.");
        }

        private static void PreparedChallenge()
        {
            var state = Fresh();
            Enter(state, 0, 1); Choose(state, 0);
            Enter(state, 1, 2); Choose(state, 0);
            foreach (Vector2Int cell in EnemyCells())
            {
                Enter(state, cell.x, cell.y);
                string title = state.session.CurrentTitle;
                int before = state.player.Health, turns = Fight(state, true);
                Record("prepared-three-enemy", "combat", cell.x, cell.y, title, "A1/B2 growth; skill/guard", state, before, turns);
                Require(state.player.IsAlive && state.session.LastCheckSucceeded, "The prepared three-enemy route died at " + Cell(cell.x, cell.y));
                if (cell.x == 2) Rest(state, 5, 4, 1, "spring recovery6");
                if (cell.x == 6)
                {
                    Vector2Int shelter = FirstCell(Event("Rain Shelter.asset"));
                    Rest(state, shelter.x, shelter.y, 0, "shelter agility recovery8");
                }
            }
            Require(state.player.MaxHealth >= authored.MaxHealth + 10, "The guardian did not award its maximum-health growth.");
        }

        private static void Rest(RunState state, int column, int row, int choice, string action)
        {
            Enter(state, column, row);
            string title = state.session.CurrentTitle;
            int before = state.player.Health;
            Choose(state, choice);
            Record("prepared-three-enemy", "recovery", column, row, title, action, state, before, 0);
        }

        private static void FailureCosts()
        {
            var state = Fresh();
            Vector2Int cell = FirstCell(Event("Damp Thicket.asset"));
            Enter(state, cell.x, cell.y);
            var torch = Item("Torch.asset");
            int count = state.player.CountItem(torch), hp = state.player.Health;
            Require(count > 0, "The authored player has no torch for the weak-fire experiment.");
            Require(state.session.TryUseItem(torch, out string error), error);
            Require(!state.session.HasPendingChoice && !state.session.LastItemAttemptAdvanced
                && state.player.CountItem(torch) == count - 1 && state.player.Health == hp, "Weak fire spent the wrong cost or left a second chance.");
            Record("item-failure", "weak-fire", cell.x, cell.y, "Damp Thicket", "authored torch1 -> spent1; no health loss", state, hp, 0);
            state = Fresh();
            var resin = Item("Resin.asset");
            state.player.AddItem(resin, 1); // Explicit isolated quantity fixture, not campaign loot.
            cell = FirstCell(Event("Rain Shelter.asset"));
            Enter(state, cell.x, cell.y);
            hp = state.player.Health;
            Require(state.session.TryUseItem(resin, out error), error);
            Require(!state.session.HasPendingChoice && state.player.CountItem(resin) == 0 && state.player.Health == hp,
                "A one-unit shortfall did not spend exactly one and end the event.");
            Record("item-failure", "quantity-fixture", cell.x, cell.y, "Rain Shelter", "fixture resin1; requirement2; spent1", state, hp, 0);
        }

        private static void ResinRecovery()
        {
            Vector2Int cell = FirstCell(Event("Rain Shelter.asset"));
            var basic = Fresh(); Enter(basic, cell.x, cell.y); Choose(basic, 0);
            Record("resin-recovery", "basic", cell.x, cell.y, "Rain Shelter", "agility basic action; no item cost", basic, authored.Health, 0);
            var special = Fresh(); var resin = Item("Resin.asset"); special.player.AddItem(resin, 2);
            Enter(special, cell.x, cell.y);
            Require(special.session.TryUseItem(resin, out string error), error);
            Require(special.session.IsSpecialInteraction && special.player.CountItem(resin) == 0, "Successful roof repair did not consume two resin.");
            Choose(special, 0);
            Record("resin-recovery", "special-fixture", cell.x, cell.y, "Rain Shelter", "fixture resin2; both spent; rest branch", special, authored.Health, 0);
            Require(special.player.Health > basic.player.Health && special.player.MaxHealth == basic.player.MaxHealth + 1,
                "Spending two resin does not improve the successful basic recovery.");
        }

        private static void ReplayAndFlee()
        {
            var state = Fresh(); Enter(state, 2, 2);
            string inventory = Inventory(state.player);
            for (int attempt = 0; attempt < 10 && state.session.IsInCombat; attempt++) Choose(state, 3);
            Require(state.player.IsAlive && !state.session.HasPendingChoice && Inventory(state.player) == inventory
                && !SessionProgress(state).completedCells.Contains(17), "Flee granted a reward, completed a cell or killed the seeded test run.");
            Record("reward-safety", "flee", 2, 2, "Forest Wolf", "flee until success; no loot", state, authored.Health, 0);
            Require(state.session.TryVisit(map, 2, 2, out string error), error);
            Require(state.session.IsInCombat && state.session.Combat.EnemyHealth == map.GetEvent(2, 2).combat.maxHealth, "A fled combat could not be retried.");
            Fight(state, true);
            Require(state.player.IsAlive && state.session.LastCheckSucceeded, "The retry could not win.");
            string before = JsonUtility.ToJson(state.player);
            Require(!state.session.TryChoose(0, out _) && state.session.TryVisit(map, 2, 2, out error) && !state.session.HasPendingChoice,
                "A won combat cell reopened for another reward.");
            Require(JsonUtility.ToJson(state.player) == before, "Victory growth or loot was granted more than once.");
            Record("reward-safety", "revisit", 2, 2, "Forest Wolf", "repeat choice and revisit rejected; no extra reward", state, state.player.Health, 0);
        }

        private static RpgSessionProgress SessionProgress(RunState state)
            => (RpgSessionProgress)typeof(RpgEventSession).GetMethod("CaptureProgress", Hidden).Invoke(state.session, null);
        private static Vector2Int[] EnemyCells() => new[] { new Vector2Int(2, 2), new Vector2Int(6, 4), new Vector2Int(11, 8) };
        private static RpgItem Item(string file) => AssetDatabase.LoadAssetAtPath<RpgItem>("Assets/TextRpg/Examples/" + file);
        private static RpgEvent Event(string file) => AssetDatabase.LoadAssetAtPath<RpgEvent>("Assets/TextRpg/Examples/" + file);
        private static Vector2Int FirstCell(RpgEvent encounter)
        {
            for (int row = 1; row <= RpgEventMap.Rows; row++) for (int column = 0; column < RpgEventMap.Columns; column++)
                if (map.GetEvent(column, row) == encounter) return new Vector2Int(column, row);
            throw new InvalidOperationException("The requested actual event is not mapped.");
        }
        private static string Cell(int column, int row) => ((char)('A' + column)).ToString() + row;
        private static string Inventory(RpgPlayerState player)
            => string.Join("; ", player.Inventory.Select(s => s.item.displayName + "=" + player.CountItem(s.item)));
        private static void Record(string scenario, string stage, int column, int row, string encounter, string action, RunState state, int hpBefore, int turns)
        {
            rows.Add(new Row { scenario = scenario, stage = stage, coordinate = Cell(column, row), encounter = encounter,
                action = action, hpBefore = hpBefore, hpAfter = state.player.Health, maxHealth = state.player.MaxHealth,
                strength = state.player.GetStat(RpgStat.Strength), agility = state.player.GetStat(RpgStat.Agility),
                intelligence = state.player.GetStat(RpgStat.Intelligence), luck = state.player.GetStat(RpgStat.Luck), turns = turns,
                inventory = Inventory(state.player), alive = state.player.IsAlive, pending = state.session.HasPendingChoice,
                combatWon = !state.session.HasPendingChoice && state.session.LastCheckSucceeded });
        }

        private static void WriteResults()
        {
            Directory.CreateDirectory(Output); Directory.CreateDirectory("Logs");
            File.WriteAllText(Output + "/balance-results.json", JsonUtility.ToJson(new Results { passed = passed, failed = failed, rows = rows }, true), new UTF8Encoding(false));
            string Csv(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
            var csv = new StringBuilder("scenario,stage,cell,event,action,hpBefore,hpAfter,maxHealth,strength,agility,intelligence,luck,turns,alive,inventory\n");
            foreach (Row row in rows) csv.AppendLine(string.Join(",", new[] { Csv(row.scenario), Csv(row.stage), Csv(row.coordinate), Csv(row.encounter), Csv(row.action),
                row.hpBefore.ToString(CultureInfo.InvariantCulture), row.hpAfter.ToString(CultureInfo.InvariantCulture), row.maxHealth.ToString(CultureInfo.InvariantCulture),
                row.strength.ToString(CultureInfo.InvariantCulture), row.agility.ToString(CultureInfo.InvariantCulture), row.intelligence.ToString(CultureInfo.InvariantCulture),
                row.luck.ToString(CultureInfo.InvariantCulture), row.turns.ToString(CultureInfo.InvariantCulture), row.alive.ToString(), Csv(row.inventory) }));
            File.WriteAllText(Output + "/balance-results.csv", csv.ToString(), new UTF8Encoding(true));
            var md = new StringBuilder("# 대표 경로와 비용 검증\n\n실제 Map 씬의 시작 플레이어와 실제 사건 에셋, 런타임 규칙을 사용한 결정적 자동 시뮬레이션이다. 사람의 플레이 시간이나 사용성 평가로 해석하지 않는다. 원본 씬과 사용자 저장은 변경하지 않는다.\n\n");
            md.Append("짧은 원정 경로는 A1 → B2 → C2 → D2 → E3 → F4다. E3는 기본 배치의 여우 사건이며 우회 선택으로 민첩을 얻는다.\n\n");
            md.Append("| 시나리오 | 단계 | 칸 | 체력 전후 | 스탯 힘/민/지/운 | 전투 행동 수 |\n| --- | --- | --- | --- | --- | --- |\n");
            foreach (Row row in rows) md.AppendLine($"| {row.scenario} | {row.stage} | {row.coordinate} | {row.hpBefore} → {row.hpAfter}/{row.maxHealth} | {row.strength}/{row.agility}/{row.intelligence}/{row.luck} | {row.turns} |");
            md.Append("\n공격만 하는 비교는 초기 스탯의 개별 전투를 측정한다. 준비된 3연전은 A1·B2에서 지능을 성장시킨 뒤 C2·G4·L8을 연속으로 검사하며, 늑대 뒤 F4 휴식·도적 뒤 일반 쉼터 회복을 사용한다. 전투 사이의 실제 이동 경로를 생략한 전투·회복 자원 압력 비교로, 여섯 칸 목표 경로의 인접 이동 검사는 별도로 수행한다.\n\n");
            md.Append("부족 수량과 수지 2개 성공 반응은 각각 수지 1개·2개를 주입한 격리 시험이다. 시작 가방에 실제로 수지가 있었다고 기록하지 않는다. 약한 횃불은 실제 시작 가방에서 사용한다.\n\n");
            md.Append("## 판정\n\n");
            foreach (string name in passed) md.AppendLine("- 통과: " + name);
            foreach (string name in failed) md.AppendLine("- 실패: " + name);
            md.Append("\n세부 선택, 수량, 실제 사건 이름은 인접 JSON·CSV에 보관한다. 결과가 모든 초기 스탯·행동 조합의 승리를 보장하지는 않는다. 후기 수호자에 준비 없이 공격만 하는 경우의 패배도 난도 비교로 기록한다.\n");
            File.WriteAllText(Output + "/balance-results.md", md.ToString(), new UTF8Encoding(false));
            File.WriteAllLines("Logs/balance-route-result.txt", passed.Select(s => "PASS " + s).Concat(failed.Select(s => "FAIL " + s)));
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
