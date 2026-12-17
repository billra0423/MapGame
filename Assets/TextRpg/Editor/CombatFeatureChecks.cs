using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    // Real saved scene, real enemy assets and Unity JSON; all progress files stay in Temp.
    public static class CombatFeatureChecks
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Report = "Logs/combat-feature-result.txt";
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();
        private static string directory;

        [MenuItem("Tools/Text RPG/Run combat feature checks")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play mode before combat checks.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] original = EditorSceneManager.GetSceneManagerSetup();
            passed.Clear();
            failed.Clear();
            directory = Path.GetFullPath("Temp/CombatFeatureChecks/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                Check("three authored combat encounters preserve ordinary content", CheckContent);
                Check("scene combat choices, status and stat values update each turn", CheckSceneChoices);
                Check("combat blocks travel and generic item experiments without mutation", CheckRestrictions);
                Check("strength intelligence and guard alter actual combat results", CheckStatEffects);
                Check("skill focus is spent, blocked at zero and recovered by guarding", CheckFocus);
                Check("mid-combat Unity JSON restores state and the next deterministic turn", CheckProgress);
                Check("victory rewards and completed cells survive reload without duplication", CheckVictory);
                Check("fleeing grants no reward and permits another attempt after reload", CheckFlee);
                Check("defeat persists death and new exploration restores the authored player", CheckDeath);
                Directory.CreateDirectory("Logs");
                File.WriteAllLines(Report, passed.Select(s => "PASS " + s).Concat(failed.Select(s => "FAIL " + s)));
                if (failed.Count != 0) throw new InvalidOperationException(failed.Count + " combat feature checks failed. " + Report);
                Debug.Log(passed.Count + " combat feature checks passed. " + Path.GetFullPath(Report));
            }
            finally
            {
                if (original.Any(s => s.isLoaded && s.isActive && !string.IsNullOrEmpty(s.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(original);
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
            try { action(); passed.Add(name); Debug.Log("PASS " + name); }
            catch (Exception error) { failed.Add(name + ": " + error); Debug.LogError("FAIL " + name + ": " + error); }
        }

        private static void Require(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); }

        private static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field, Fields).GetValue(owner);
        private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Fields).SetValue(owner, value);
        private static string TestPath(string name) => Path.Combine(directory, name + ".json");

        private static void Promote(UnityEventBase callbacks)
        {
            // Change callback mode only in this discarded in-memory scene.
            for (int i = 0; i < callbacks.GetPersistentEventCount(); i++)
                if (callbacks.GetPersistentListenerState(i) != UnityEventCallState.Off)
                    callbacks.SetPersistentListenerState(i, UnityEventCallState.EditorAndRuntime);
        }

        private static RpgEventController Boot(string path)
        {
            Require(Path.GetFullPath(path).StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "Combat validation attempted to use a real player progress path.");
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            Require(controller != null, "The Map scene is missing its RPG controller.");
            controller.PersistencePath = path;
            foreach (string field in new[] { "onEventOpened", "onEventResolved", "onRejected", "onPositionChanged" })
                Promote(Get<UnityEvent>(controller, field));
            controller.GetType().GetMethod("Start", Fields).Invoke(controller, null);
            return controller;
        }

        private static RpgEventController Encounter(string name, int column = 2, int row = 2)
        {
            var controller = Boot(TestPath(name));
            if (controller.Session.HasPendingChoice) ChooseUi(controller, 1);
            Require(controller.EnterCell(column, row), controller.LastError);
            Require(controller.Session.IsInCombat, "Expected an authored combat encounter at " + column + "," + row);
            return controller;
        }

        private static RpgEventPanel Panel() => Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);

        private static void ChooseUi(RpgEventController controller, int choice)
        {
            RpgEventPanel panel = Panel();
            Require(panel != null, "The Map scene is missing its event panel.");
            Button button;
            if (controller.Session.IsInCombat && choice == 3)
                button = Get<Button>(panel, "combatFleeButton");
            else
            {
                Button[] buttons = Get<Button[]>(panel, "choiceButtons");
                int targetPage = controller.Session.IsInCombat ? 0 : choice / buttons.Length;
                for (int i = 0; Get<int>(panel, "page") != targetPage && i < 10; i++) panel.NextPage();
                button = buttons[choice % buttons.Length];
            }
            Require(button != null && button.gameObject.activeInHierarchy && button.interactable,
                "Combat choice " + choice + " must be visible and interactable.");
            Promote(button.onClick);
            button.onClick.Invoke();
            Require(string.IsNullOrEmpty(controller.LastError), controller.LastError);
        }

        private static RpgProgress Capture(RpgEventController controller)
        {
            var catalog = new RpgProgressCatalog(Get<RpgEventMap>(controller, "eventMap"), Get<RpgPlayerState>(controller, "initialPlayer"));
            return RpgProgressStore.Capture(catalog, controller.Session, controller.Column, controller.Row);
        }

        private static string Snapshot(RpgEventController controller) => JsonUtility.ToJson(Capture(controller));
        private static string PlayerSnapshot(RpgEventController controller) => JsonUtility.ToJson(Capture(controller).player);
        private static string Inventory(RpgEventController controller)
            => string.Join(";", controller.Player.Inventory.Select(s => s.item.persistentId + "=" + s.amount));

        private static void Save(RpgEventController controller)
        { Require(controller.TrySaveProgress(out string error), error); }

        private static void CheckContent()
        {
            var controller = Boot(TestPath("content"));
            var map = Get<RpgEventMap>(controller, "eventMap");
            var combatEvents = new HashSet<RpgEvent>();
            foreach (Vector2Int cell in new[] { new Vector2Int(2, 2), new Vector2Int(6, 4), new Vector2Int(11, 8) })
            {
                RpgEvent encounter = map.GetEvent(cell.x, cell.y);
                Require(encounter != null && encounter.combat != null && encounter.IsValid(out _), "Invalid authored combat at " + cell);
                Require(!string.IsNullOrWhiteSpace(encounter.persistentId) && combatEvents.Add(encounter), "Combat assets need distinct stable IDs.");
                Require(encounter.combat.victory.rewards.Count > 0 && encounter.combat.victory.stats.Count > 0,
                    "Combat victory must provide the authored item reward and stat growth.");
            }
            for (int row = 1; row <= RpgEventMap.Rows; row++)
                for (int column = 0; column < RpgEventMap.Columns; column++)
                {
                    var encounter = map.GetEvent(column, row);
                    if (encounter.combat != null) Require(combatEvents.Contains(encounter), "An ordinary event unexpectedly became combat.");
                }
            Require(map.GetEvent(0, 1).combat == null && map.GetEvent(1, 2).combat == null,
                "Ordinary A1 and the traveller encounter must retain their original behavior.");
        }

        private static void CheckSceneChoices()
        {
            var controller = Encounter("scene-choices");
            var panel = Panel();
            Require(Get<GameObject>(panel, "panel").activeInHierarchy && controller.Session.CurrentChoices.Count == 4,
                "Combat must open its scene panel with four actions.");
            Text status = Get<Text>(panel, "combatStatus");
            Require(status != null && status.gameObject.activeInHierarchy && status.text.Contains(controller.Session.Combat.EnemyHealth.ToString()),
                "The enemy's current health is missing from the combat status.");
            Require(Get<Text>(panel, "playerSummary").text.Contains(controller.Player.PhysicalAttack.ToString()),
                "The player's derived attack value is missing from the sidebar.");
            Require(!Get<GameObject>(panel, "itemSlot").activeSelf && !Get<Button>(panel, "nextPageButton").gameObject.activeSelf,
                "Generic item experiments and ordinary pagination must be hidden during combat.");
            for (int action = 0; action < 3; action++)
                Require(Get<Text[]>(panel, "choiceLabels")[action].text.StartsWith(controller.Session.CurrentChoices[action].label, StringComparison.Ordinal),
                    "The scene displays the wrong combat action label.");
            Require(Get<Button>(panel, "combatFleeButton").gameObject.activeInHierarchy, "The separate flee action is missing.");
            int previous = controller.Session.Combat.EnemyHealth;
            ChooseUi(controller, 0);
            Require(controller.Session.IsInCombat && controller.Session.Combat.Round == 2 && controller.Session.Combat.EnemyHealth < previous,
                "An attack must damage the enemy and advance to the next turn.");
            Require(Get<Text>(panel, "narrative").text == controller.Narrative && status.text.Contains(controller.Session.Combat.EnemyHealth.ToString()),
                "The scene failed to refresh the combat log or current enemy health.");
        }

        private static void CheckRestrictions()
        {
            var controller = Encounter("restrictions");
            string before = Snapshot(controller);
            Require(!controller.MoveToCell(2, 3), "Walking out of a pending combat must be blocked.");
            RpgItem item = controller.Player.Inventory.First(s => s.amount > 0).item;
            Require(!controller.Session.CanUseItem(item, out _), "Combat must reject the generic item experiment path.");
            controller.UseItem(item);
            Require(Snapshot(controller) == before, "Rejected travel or item use changed the battle or inventory.");
            Save(controller);
        }

        private static int DamageWith(string fixture, string stat, int value, int action)
        {
            var controller = Encounter(fixture);
            Set(controller.Player, stat, value);
            int before = controller.Session.Combat.EnemyHealth;
            ChooseUi(controller, action);
            return before - (controller.Session.IsInCombat ? controller.Session.Combat.EnemyHealth : 0);
        }

        private static void CheckStatEffects()
        {
            int weak = DamageWith("strength-weak", "strength", 1, 0);
            int strong = DamageWith("strength-strong", "strength", 8, 0);
            Require(strong > weak, "Increasing strength did not increase actual attack damage.");
            weak = DamageWith("intelligence-weak", "intelligence", 0, 2);
            strong = DamageWith("intelligence-strong", "intelligence", 8, 2);
            Require(strong > weak, "Increasing intelligence did not increase actual skill damage.");
            var attack = Encounter("unguarded");
            Set(attack.Player, "agility", 0);
            int health = attack.Player.Health;
            ChooseUi(attack, 0);
            int normalDamage = health - attack.Player.Health;
            var guard = Encounter("guarded");
            Set(guard.Player, "agility", 0);
            health = guard.Player.Health;
            ChooseUi(guard, 1);
            Require(normalDamage > 0 && health - guard.Player.Health < normalDamage, "Guarding did not reduce the enemy's counterattack.");
            int armor = guard.Player.Armor, escape = guard.Session.EscapeChance, critical = guard.Player.CriticalChance;
            Set(guard.Player, "agility", 12);
            Set(guard.Player, "luck", 12);
            Require(guard.Player.Armor > armor && guard.Session.EscapeChance > escape && guard.Player.CriticalChance > critical,
                "Agility and luck must affect combat mitigation, escape or critical values.");
        }

        private static void CheckFocus()
        {
            var controller = Encounter("focus", 11, 8);
            Set(controller.Player, "maxHealth", 500);
            Set(controller.Player, "health", 500);
            Set(controller.Player, "intelligence", 0);
            int initial = controller.Session.Combat.Focus;
            Require(initial > 0, "The guardian encounter should provide initial skill focus.");
            for (int i = 0; i < initial; i++) ChooseUi(controller, 2);
            Require(controller.Session.IsInCombat && controller.Session.Combat.Focus == 0, "Skill focus was not consumed once per skill.");
            Require(!controller.Session.CanChoose(2, out _) && !Get<Button[]>(Panel(), "choiceButtons")[2].interactable,
                "A skill with no focus must be blocked in both rules and scene UI.");
            string before = Snapshot(controller);
            controller.Choose(2);
            Require(Snapshot(controller) == before, "Rejecting an exhausted skill changed the battle.");
            ChooseUi(controller, 1);
            Require(controller.Session.Combat.Focus == 1 && Get<Button[]>(Panel(), "choiceButtons")[2].interactable,
                "Guarding must restore focus and reenable the skill action.");
        }

        private static void CheckProgress()
        {
            string path = TestPath("progress");
            var controller = Encounter("progress");
            ChooseUi(controller, 1);
            ChooseUi(controller, 2);
            Require(controller.Session.IsInCombat && controller.Session.Combat.Round > 1 && controller.Session.Combat.Focus < 3,
                "The checkpoint must be inside a partially played battle with spent focus.");
            string before = Snapshot(controller);
            Save(controller);
            controller = Boot(path);
            Require(Snapshot(controller) == before && controller.Session.IsInCombat, "Unity JSON lost enemy HP, round, focus, RNG or player state.");
            ChooseUi(controller, 0);
            string next = Snapshot(controller);
            controller = Boot(path);
            ChooseUi(controller, 0);
            Require(Snapshot(controller) == next, "Reloading the same battle rerolled the next combat turn.");
        }

        private static void CheckVictory()
        {
            string path = TestPath("victory");
            var controller = Encounter("victory");
            Set(controller.Player, "strength", 100);
            string oldInventory = Inventory(controller);
            ChooseUi(controller, 0);
            Require(!controller.Session.HasPendingChoice && controller.Session.LastCheckSucceeded && Inventory(controller) != oldInventory,
                "Victory did not resolve the event and grant its configured reward.");
            Save(controller);
            string state = Snapshot(controller);
            controller = Boot(path);
            Require(Snapshot(controller) == state, "Victory results changed after reload.");
            string player = PlayerSnapshot(controller);
            controller.Choose(0);
            Require(PlayerSnapshot(controller) == player, "A duplicate victory choice granted its outcome twice.");
            Require(controller.MoveToCell(1, 1), controller.LastError);
            if (controller.Session.HasPendingChoice) ChooseUi(controller, 1);
            player = PlayerSnapshot(controller);
            Require(controller.MoveToCell(2, 2) && !controller.Session.HasPendingChoice && PlayerSnapshot(controller) == player,
                "The completed combat reopened or granted another reward when revisited.");
        }

        private static void CheckFlee()
        {
            string path = TestPath("flee");
            var controller = Encounter("flee");
            Set(controller.Player, "maxHealth", 500);
            Set(controller.Player, "health", 500);
            Set(controller.Player, "agility", 100);
            string inventory = Inventory(controller);
            for (int i = 0; i < 30 && controller.Session.IsInCombat; i++) ChooseUi(controller, 3);
            Require(!controller.Session.HasPendingChoice && controller.Player.IsAlive && !controller.Session.LastCheckSucceeded
                && Inventory(controller) == inventory, "Fleeing must finish the encounter without victory rewards.");
            Save(controller);
            controller = Boot(path);
            Require(controller.EnterCell(2, 2) && controller.Session.IsInCombat
                && controller.Session.Combat.EnemyHealth == controller.CurrentEvent.combat.maxHealth,
                "Fleeing incorrectly completed the combat cell or prevented another attempt after reload.");
        }

        private static void CheckDeath()
        {
            string path = TestPath("death");
            var controller = Encounter("death");
            Set(controller.Player, "health", 1);
            Set(controller.Player, "agility", 0);
            ChooseUi(controller, 0);
            Require(!controller.Player.IsAlive && !controller.Session.HasPendingChoice && !controller.Session.IsInCombat,
                "The enemy counterattack did not resolve a lethal defeat.");
            Save(controller);
            controller = Boot(path);
            Require(!controller.Player.IsAlive && !controller.MoveToCell(2, 3), "Reload revived a defeated player or allowed walking.");
            controller.NewExploration();
            Require(controller.Player.Health == 80 && controller.Column == 0 && controller.Row == 1 && controller.Session.HasPendingChoice,
                "New exploration did not restore the scene-authored player after defeat.");
        }
    }
}
