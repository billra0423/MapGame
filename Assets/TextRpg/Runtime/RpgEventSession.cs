using System;
using System.Collections.Generic;
using System.Text;

namespace MapGame.TextRpg
{
    // One session belongs to one player. Shared event assets never store play progress.
    public sealed class RpgEventSession
    {
        public RpgPlayerState Player { get; }
        public RpgEvent ActiveEvent { get; private set; }
        public ItemInteraction ActiveInteraction { get; private set; }
        public RpgCombatState Combat { get; private set; }
        public bool IsInCombat => ActiveEvent != null && Combat != null;
        public int EscapeChance => !IsInCombat ? 0 : (int)Math.Max(15L, Math.Min(95L,
            35L + 5L * Player.GetStat(RpgStat.Agility) - 3L * ActiveEvent.combat.agility));
        private static readonly List<EventChoice> CombatChoices = new List<EventChoice>
        {
            new EventChoice { label = "공격", description = "힘으로 무기를 휘두릅니다. 행운에 따라 치명타가 발생합니다." },
            new EventChoice { label = "방어", description = "집중 1을 회복하고 견제하며 이번 반격의 피해를 절반으로 줄입니다." },
            new EventChoice { label = "기술", description = "집중 1을 사용해 지능에 따른 강한 공격을 합니다." },
            new EventChoice { label = "도주", description = "민첩에 따라 도주합니다. 실패하면 적이 반격합니다." }
        };
        public bool IsSpecialInteraction => ActiveInteraction != null;
        public IReadOnlyList<EventChoice> CurrentChoices => IsInCombat ? CombatChoices : ActiveInteraction != null ? ActiveInteraction.choices : ActiveEvent?.choices;
        public string CurrentTitle => IsInCombat ? ActiveEvent.title + " · " + ActiveEvent.combat.enemyName
            : ActiveInteraction != null ? ActiveInteraction.title : ActiveEvent?.title;
        public bool HasPendingChoice => ActiveEvent != null;
        public int CompletedCellCount => completedCells.Count;
        public bool ExpeditionAcknowledged { get; private set; }
        public bool IsCellCompleted(int column, int row)
            => RpgEventMap.InBounds(column, row) && completedCells.Contains(RpgEventMap.CellIndex(column, row));
        public bool IsCombatCellCompleted(int column, int row)
            => IsCellCompleted(column, row) && sessionMap != null && GetObservedEvent(column, row)?.combat != null;
        public int EncounterSeed { get; }
        public int LastExperienceScore { get; private set; }
        public int ObservedCount => observations.Count;
        public string LastNarrative { get; private set; }
        public bool LastCheckSucceeded { get; private set; }
        public bool LastItemAttemptAdvanced { get; private set; }
        public string LastItemAttemptNarrative { get; private set; }
        private readonly HashSet<int> completedCells = new HashSet<int>();
        private readonly HashSet<ItemInteraction> activatedInteractions = new HashSet<ItemInteraction>();
        private readonly List<RpgObservedEncounter> observations = new List<RpgObservedEncounter>();
        private RpgEvent[] assignedEvents;
        private RpgEncounterDirector director;
        private int activeCell;
        private RpgEventMap sessionMap;
        private string encounterNarrative;

        public RpgEventSession(RpgPlayerState player, int encounterSeed = 0)
        {
            Player = player ?? throw new ArgumentNullException(nameof(player));
            EncounterSeed = Math.Max(0, encounterSeed);
        }

        public RpgEvent GetObservedEvent(int column, int row)
        {
            if (sessionMap == null || !RpgEventMap.InBounds(column, row)) return null;
            if (EncounterSeed == 0 || !sessionMap.CanDiscover(column, row)) return sessionMap.GetEvent(column, row);
            return assignedEvents?[RpgEventMap.CellIndex(column, row)];
        }

        public RpgEncounterScore PreviewScore(RpgEncounterDirector scorer, RpgEvent encounter, int column, int row,
            List<string> explanation = null)
            => scorer.Score(encounter, Player, observations, LastExperienceScore, RpgEventMap.CellIndex(column, row), explanation);

        internal RpgSessionProgress CaptureProgress()
        {
            var saved = new RpgSessionProgress { active = HasPendingChoice, activeCell = activeCell,
                activeInteraction = ActiveInteraction == null ? -1 : ActiveEvent.itemInteractions.IndexOf(ActiveInteraction),
                narrative = LastNarrative, encounterNarrative = encounterNarrative,
                lastCheckSucceeded = LastCheckSucceeded, lastItemAttemptAdvanced = LastItemAttemptAdvanced,
                lastItemAttemptNarrative = LastItemAttemptNarrative, combatActive = IsInCombat, combat = Combat?.Capture(),
                expeditionAcknowledged = ExpeditionAcknowledged, encounterSeed = EncounterSeed,
                lastExperienceScore = LastExperienceScore, observations = new List<RpgObservedEncounter>(observations.Count) };
            foreach (var observed in observations)
                saved.observations.Add(new RpgObservedEncounter { cell = observed.cell, eventId = observed.eventId });
            saved.completedCells.AddRange(completedCells);
            saved.completedCells.Sort();
            if (ActiveEvent != null)
                for (int i = 0; i < ActiveEvent.itemInteractions.Count; i++)
                    if (activatedInteractions.Contains(ActiveEvent.itemInteractions[i])) saved.activatedInteractions.Add(i);
            return saved;
        }

        internal static RpgEventSession FromProgress(RpgPlayerState player, RpgEventMap map, RpgSessionProgress saved)
        {
            var result = new RpgEventSession(player, saved.encounterSeed) { sessionMap = map, activeCell = saved.activeCell,
                LastNarrative = saved.narrative, encounterNarrative = saved.encounterNarrative,
                LastCheckSucceeded = saved.lastCheckSucceeded, LastItemAttemptAdvanced = saved.lastItemAttemptAdvanced,
                LastItemAttemptNarrative = saved.lastItemAttemptNarrative, ExpeditionAcknowledged = saved.expeditionAcknowledged,
                LastExperienceScore = saved.lastExperienceScore };
            foreach (int cell in saved.completedCells) result.completedCells.Add(cell);
            if (map.adaptiveEncounters && saved.encounterSeed != 0)
            {
                result.director = new RpgEncounterDirector(map);
                result.assignedEvents = new RpgEvent[RpgEventMap.Columns * RpgEventMap.Rows];
                if (saved.observations != null)
                    foreach (var observed in saved.observations)
                    {
                        result.observations.Add(new RpgObservedEncounter { cell = observed.cell, eventId = observed.eventId });
                        result.assignedEvents[observed.cell] = result.director.Find(observed.eventId);
                    }
            }
            if (saved.active)
            {
                result.ActiveEvent = result.GetObservedEvent(saved.activeCell % RpgEventMap.Columns, saved.activeCell / RpgEventMap.Columns + 1);
                if (saved.combatActive) result.Combat = RpgCombatState.Restore(saved.combat);
                if (saved.activeInteraction >= 0) result.ActiveInteraction = result.ActiveEvent.itemInteractions[saved.activeInteraction];
                foreach (int index in saved.activatedInteractions) result.activatedInteractions.Add(result.ActiveEvent.itemInteractions[index]);
            }
            return result;
        }

        public bool TryAcknowledgeExpedition(out string error)
        {
            if (!Player.IsAlive) { error = "체력이 0인 상태에서는 원정을 마칠 수 없습니다."; return false; }
            if (HasPendingChoice) { error = "현재 사건의 결과를 먼저 확인하세요."; return false; }
            if (!RpgExpeditionGoalRules.IsComplete(this)) { error = "첫 원정의 목표를 먼저 완료하세요."; return false; }
            ExpeditionAcknowledged = true;
            error = null;
            return true;
        }

        internal void RestoreExpeditionAcknowledgement(bool acknowledged) { ExpeditionAcknowledged = acknowledged; }

        public bool TryEnter(RpgEventMap map, int column, int row, out string error)
            => TryEnterInternal(map, column, row, false, out error);

        // Walking through a resolved cell is allowed without granting its outcome again.
        public bool TryVisit(RpgEventMap map, int column, int row, out string error)
            => TryEnterInternal(map, column, row, true, out error);

        private bool TryEnterInternal(RpgEventMap map, int column, int row, bool allowResolved, out string error)
        {
            if (HasPendingChoice) { error = "현재 이벤트의 선택을 먼저 완료하세요."; return false; }
            if (!Player.IsAlive) { error = "체력이 0인 상태에서는 탐험할 수 없습니다."; return false; }
            if (map == null) { error = "이벤트 맵을 연결하세요."; return false; }
            if (sessionMap != null && sessionMap != map) { error = "새 맵은 새로운 세션에서 시작하세요."; return false; }
            if (!RpgEventMap.InBounds(column, row)) { error = "맵 범위를 벗어난 좌표입니다."; return false; }
            bool adaptive = map.adaptiveEncounters && EncounterSeed != 0;
            if ((!adaptive || director == null) && !map.IsValid(out error)) return false;
            if (adaptive && director == null)
            {
                director = new RpgEncounterDirector(map);
                assignedEvents = new RpgEvent[RpgEventMap.Columns * RpgEventMap.Rows];
            }
            int key = RpgEventMap.CellIndex(column, row);
            bool discover = adaptive && map.CanDiscover(column, row);
            RpgEvent encounter = discover ? assignedEvents[key] : map.GetEvent(column, row);
            if (discover && encounter == null)
            {
                encounter = director.Pick(Player, EncounterSeed, key, observations, LastExperienceScore);
                if (encounter == null) { error = "이 칸에 배치할 사건이 없습니다."; return false; }
                assignedEvents[key] = encounter;
                observations.Add(new RpgObservedEncounter { cell = key, eventId = encounter.persistentId });
            }
            if (!encounter.repeatable && completedCells.Contains(key))
            {
                if (!allowResolved) { error = "이미 해결한 칸입니다."; return false; }
                LastNarrative = "이미 탐색한 칸입니다. 주변 칸으로 이동할 수 있습니다.";
                error = null;
                return true;
            }
            sessionMap = map;
            activeCell = key;
            activatedInteractions.Clear();
            LastItemAttemptAdvanced = false;
            LastItemAttemptNarrative = null;
            ActiveEvent = encounter;
            ActiveInteraction = null;
            Combat = encounter.combat == null ? null : new RpgCombatState(encounter.combat, encounter.persistentId, key);
            encounterNarrative = encounter.narrative;
            LastNarrative = encounterNarrative;
            if (IsInCombat) AddCombatLog("전투가 시작됐다. 공격·방어·기술·도주 중 행동을 선택하세요.");
            error = null;
            return true;
        }

        public bool CanChoose(int index, out string error)
        {
            if (!HasPendingChoice) { error = "진행 중인 이벤트가 없습니다."; return false; }
            if (!Player.IsAlive) { error = "체력이 0입니다."; return false; }
            if (!ActiveEvent.IsValid(out error)) return false;
            if (index < 0 || index >= CurrentChoices.Count) { error = "잘못된 선택지입니다."; return false; }
            if (IsInCombat && index == 2 && Combat.Focus <= 0) { error = "집중을 모두 사용했습니다."; return false; }
            error = null;
            return true;
        }

        public bool TryChoose(int index, out string error)
        {
            // Validate all requirements before changing inventory or stats.
            if (!CanChoose(index, out error)) return false;
            if (IsInCombat) { ResolveCombatTurn(index); return true; }
            EventChoice choice = CurrentChoices[index];
            LastCheckSucceeded = !choice.useStatCheck || Player.GetStat(choice.checkStat) >= choice.minimumStat;
            EventOutcome outcome = LastCheckSucceeded ? choice.success : choice.failure;
            LastExperienceScore = RpgEncounterDirector.OutcomeScore(outcome, Player);
            Player.Apply(outcome);
            LastNarrative = outcome.narrative;
            if (!ActiveEvent.repeatable) completedCells.Add(activeCell);
            ActiveEvent = null;
            ActiveInteraction = null;
            encounterNarrative = null;
            activatedInteractions.Clear();
            LastItemAttemptAdvanced = false;
            LastItemAttemptNarrative = null;
            return true;
        }

        public bool CanUseItem(RpgItem item, out string error)
        {
            if (!HasPendingChoice) { error = "아이템을 사용할 사건이 없습니다."; return false; }
            if (IsInCombat) { error = "전투에서는 공격·방어·기술·도주 중 행동을 선택하세요."; return false; }
            if (!Player.IsAlive) { error = "체력이 0입니다."; return false; }
            if (!ActiveEvent.IsValid(out error)) return false;
            if (item == null) { error = "가방에서 아이템을 선택하세요."; return false; }
            if (!item.IsValid(out error)) return false;
            if (Player.CountItem(item) < 1) { error = "가방에 없는 물건입니다."; return false; }
            // Whether an item will work is learned by trying, not by this UI guard.
            error = null;
            return true;
        }

        public bool CanUseRecoveryItem(RpgItem item, out string error)
        {
            if (item == null) { error = "회복 아이템을 골라 주세요."; return false; }
            if (!Player.IsAlive) { error = "쓰러진 상태에서는 사용할 수 없습니다."; return false; }
            if (item.selfHeal <= 0) { error = "직접 사용할 수 없는 물건입니다."; return false; }
            if (Player.CountItem(item) == 0) { error = "가방에 남아 있지 않습니다."; return false; }
            if (Player.Health >= Player.MaxHealth) { error = "이미 체력이 가득합니다."; return false; }
            error = null;
            return true;
        }

        public bool TryUseRecoveryItem(RpgItem item, out string message)
        {
            if (!CanUseRecoveryItem(item, out message)) return false;
            Player.SetItemCount(item, Player.CountItem(item) - 1);
            int restored = Player.RecoverHealth(item.selfHeal);
            message = $"{item.displayName} 1개 사용 · 체력 +{restored}";
            if (IsInCombat)
            {
                var turn = new StringBuilder($"{Combat.Round}턴 · {message}. ");
                ResolveCounterattack(ActiveEvent.combat, turn, guarding: false);
            }
            return true;
        }

        public bool TryUseItem(RpgItem item, out string error)
        {
            if (!CanUseItem(item, out error)) return false;
            LastItemAttemptAdvanced = false;
            int count = Player.CountItem(item);
            ItemInteraction ready = null, shortAmount = null, weak = null;
            foreach (ItemInteraction candidate in ActiveEvent.itemInteractions)
            {
                int level = item.GetTagLevel(candidate.requiredTag);
                if (level == 0) continue;
                if (level < candidate.minimumLevel)
                {
                    if (weak == null || candidate.minimumLevel < weak.minimumLevel) weak = candidate;
                }
                else if (count >= candidate.amount || activatedInteractions.Contains(candidate))
                {
                    if (ready == null || candidate.minimumLevel > ready.minimumLevel) ready = candidate;
                }
                else if (shortAmount == null || candidate.minimumLevel > shortAmount.minimumLevel) shortAmount = candidate;
            }
            if (ready == null)
            {
                string response = shortAmount != null ? shortAmount.insufficientAmountNarrative
                    : weak != null ? weak.insufficientLevelNarrative : ActiveEvent.unsupportedItemNarrative;
                ResolveFailedItemAttempt(item, response);
                return true;
            }
            ItemInteraction interaction = ready;
            if (activatedInteractions.Contains(interaction))
            {
                ResolveFailedItemAttempt(item, interaction.alreadyUsedNarrative);
                return true;
            }
            if (interaction.consume) Player.SetItemCount(item, count - interaction.amount);
            activatedInteractions.Add(interaction);
            ActiveInteraction = interaction;
            LastItemAttemptAdvanced = true;
            LastItemAttemptNarrative = FormatItemNarrative(interaction.narrative, item);
            encounterNarrative = LastItemAttemptNarrative;
            LastNarrative = LastItemAttemptNarrative;
            return true;
        }

        private void ShowItemAttempt(RpgItem item, string narrative, string fallback)
        {
            LastItemAttemptNarrative = FormatItemNarrative(string.IsNullOrWhiteSpace(narrative) ? fallback : narrative, item);
            LastNarrative = encounterNarrative + "\n\n" + LastItemAttemptNarrative;
        }

        private void ResolveFailedItemAttempt(RpgItem item, string narrative)
        {
            ShowItemAttempt(item, narrative, "물건을 이용해 방법을 시험했지만 상황은 그대로였다.");
            Player.SetItemCount(item, Player.CountItem(item) - 1);
            string name = string.IsNullOrWhiteSpace(item.displayName) ? "물건" : item.displayName;
            string cost = name + " 1개를 소모했다.";
            LastItemAttemptNarrative += "\n" + cost;
            LastNarrative += "\n" + cost;
            LastCheckSucceeded = false;
            LastExperienceScore = -12;
            if (!ActiveEvent.repeatable) completedCells.Add(activeCell);
            ActiveEvent = null;
            ActiveInteraction = null;
            encounterNarrative = null;
            activatedInteractions.Clear();
        }

        private static string FormatItemNarrative(string narrative, RpgItem item)
            => (narrative ?? "").Replace("{item}", item.displayName ?? "물건");

        private void AddCombatLog(string entry)
        {
            string text = (LastNarrative ?? "") + "\n\n" + entry;
            LastNarrative = text.Length <= 7000 ? text : text.Substring(text.Length - 6000);
        }

        private void ResolveCombatTurn(int action)
        {
            CombatDefinition enemy = ActiveEvent.combat;
            var turn = new StringBuilder($"{Combat.Round}턴 · ");
            if (action == 3)
            {
                if (Combat.Roll() < EscapeChance)
                {
                    LastExperienceScore = RpgEncounterDirector.CombatResultScore(false, true, Player.Health, Player.MaxHealth, Combat.EnemyHealth, enemy.maxHealth);
                    AddCombatLog(turn + "틈을 찾아 도주했다. 보상은 얻지 못했지만 다시 도전할 수 있다.");
                    FinishCombat(false, false);
                    return;
                }
                turn.Append("도주로를 찾지 못했다. ");
            }
            else
            {
                int power = action == 0 ? Player.PhysicalAttack : action == 1 ? Player.PhysicalAttack / 3 : Player.SkillPower;
                if (action == 2) Combat.SpendFocus();
                if (action == 1) Combat.RecoverFocus(enemy.focus);
                int damage = RpgPlayerState.CombatValue((long)power - (action == 2 ? enemy.defense / 2 : enemy.defense));
                bool critical = action != 1 && Combat.Roll() < Player.CriticalChance;
                if (critical) damage = RpgPlayerState.CombatValue((long)damage * 3 / 2);
                Combat.DamageEnemy(damage);
                turn.Append(action == 0 ? "공격" : action == 1 ? "방어하며 견제" : "기술")
                    .Append(critical ? " 치명타" : "").Append("로 ").Append(damage).Append(" 피해. ");
                if (Combat.EnemyHealth == 0)
                {
                    LastExperienceScore = RpgEncounterDirector.CombatResultScore(true, false, Player.Health, Player.MaxHealth, 0, enemy.maxHealth);
                    Player.Apply(enemy.victory);
                    turn.Append(enemy.enemyName).Append("을(를) 물리쳤다.\n").Append(enemy.victory.narrative);
                    AddCombatLog(turn.ToString());
                    FinishCombat(true, true);
                    return;
                }
            }
            ResolveCounterattack(enemy, turn, guarding: action == 1);
        }

        private void ResolveCounterattack(CombatDefinition enemy, StringBuilder turn, bool guarding)
        {
            int dodge = (int)Math.Max(0L, Math.Min(35L, 3L * ((long)Player.GetStat(RpgStat.Agility) - enemy.agility)));
            if (Combat.Roll() < dodge) turn.Append("적의 반격을 피했다.");
            else
            {
                int damage = RpgPlayerState.CombatValue((long)enemy.attack - Player.Armor);
                if (guarding) damage = (damage + 1) / 2;
                Player.TakeCombatDamage(damage);
                turn.Append("적의 반격으로 ").Append(damage).Append(" 피해를 입었다.");
            }
            if (!Player.IsAlive)
            {
                LastExperienceScore = RpgEncounterDirector.CombatResultScore(false, false, 0, Player.MaxHealth, Combat.EnemyHealth, enemy.maxHealth);
                turn.Append("\n체력이 0이 되어 쓰러졌다. 새 탐험으로 다시 시작할 수 있다.");
                AddCombatLog(turn.ToString());
                FinishCombat(false, false);
            }
            else
            {
                AddCombatLog(turn.ToString());
                Combat.NextRound();
            }
        }

        private void FinishCombat(bool completed, bool success)
        {
            if (completed && !ActiveEvent.repeatable) completedCells.Add(activeCell);
            LastCheckSucceeded = success;
            ActiveEvent = null;
            ActiveInteraction = null;
            Combat = null;
            encounterNarrative = null;
            activatedInteractions.Clear();
            LastItemAttemptAdvanced = false;
            LastItemAttemptNarrative = null;
        }
    }
}
