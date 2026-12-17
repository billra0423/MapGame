using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    // Exercises the saved Map scene and real content without touching player saves.
    public static class RpgProgressChecks
    {
        private const BindingFlags PrivateFields = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string ReportPath = "Logs/text-rpg-progress-result.txt";
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();
        private static string testDirectory;

        [MenuItem("Tools/Text RPG/Run progress save checks")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play mode before running progress checks.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] originalScenes = EditorSceneManager.GetSceneManagerSetup();
            passed.Clear();
            failed.Clear();
            testDirectory = Path.GetFullPath("Temp/TextRpgProgressChecks/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(testDirectory);
            try
            {
                Check("real asset IDs and authored starting state", ValidateAuthoredState);
                Check("consumed special interaction survives controller recreation", ValidatePendingInteraction);
                Check("resolved cells remain resolved and rewards are not duplicated", ValidateCompletedCells);
                Check("death and new exploration restore the authored starting state", ValidateDeathAndNewGame);
                Check("corrupt and incompatible loads leave current state and files intact", ValidateRejectedLoads);
                Check("corrupt startup save stays protected until explicit new exploration", ValidateProtectedStartup);
                Check("failed writes leave the previous successful save intact", ValidateWriteFailure);
                Check("saved progress buttons and new exploration confirmation", ValidateSceneControls);
                Directory.CreateDirectory("Logs");
                File.WriteAllLines(ReportPath, passed.Select(value => "PASS " + value).Concat(failed.Select(value => "FAIL " + value)));
                if (failed.Count > 0) throw new InvalidOperationException(failed.Count + " progress checks failed. " + ReportPath);
                Debug.Log(passed.Count + " progress checks passed. Report: " + Path.GetFullPath(ReportPath));
            }
            finally
            {
                // Never serialize simulated player state back into the authored scene.
                if (originalScenes.Any(scene => scene.isLoaded && scene.isActive && !string.IsNullOrEmpty(scene.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(originalScenes);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
        }

        private static void Check(string name, Action action)
        {
            try { action(); passed.Add(name); Debug.Log("PASS " + name); }
            catch (Exception exception) { failed.Add(name + ": " + exception); Debug.LogError("FAIL " + name + ": " + exception); }
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static string TestPath(string name) => Path.Combine(testDirectory, name + ".json");

        private static RpgEventController Boot(string path)
        {
            Require(Path.GetFullPath(path).StartsWith(testDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "Progress check attempted to use a non-test save path.");
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            Require(controller != null, "The saved Map scene is missing its RPG controller.");
            controller.PersistencePath = path;
            controller.GetType().GetMethod("Start", PrivateFields).Invoke(controller, null);
            return controller;
        }

        private static T Load<T>(string name) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>("Assets/TextRpg/Examples/" + name);
            Require(asset != null, "Missing content asset " + name);
            return asset;
        }

        private static string State(RpgEventController controller)
        {
            RpgPlayerState player = controller.Player;
            string inventory = string.Join(";", player.Inventory.Select(stack => stack.item.name + "=" + stack.amount));
            string stats = string.Join(",", Enum.GetValues(typeof(RpgStat)).Cast<RpgStat>().Select(player.GetStat));
            return controller.Column + "," + controller.Row + "|" + player.Health + "/" + player.MaxHealth + "|" + stats + "|" + inventory
                + "|" + controller.Session.HasPendingChoice + "|" + controller.Session.IsSpecialInteraction + "|" + controller.Narrative;
        }

        private static void Save(RpgEventController controller)
        {
            Require(controller.TrySaveProgress(out string error), error);
            Require(File.Exists(controller.PersistencePath), "A successful save did not produce a file.");
        }

        private static void ValidateAuthoredState()
        {
            var controller = Boot(TestPath("authored"));
            var bandage = Load<RpgItem>("Bandage.asset");
            var key = Load<RpgItem>("Old Key.asset");
            Require(controller.Column == 0 && controller.Row == 1 && controller.Session.HasPendingChoice,
                "A fresh exploration must begin at the A1 encounter.");
            Require(controller.Player.Health == 80 && controller.Player.CountItem(bandage) == 2 && controller.Player.CountItem(key) == 1,
                "Persistence changed the authored health or starting inventory.");
            Save(controller);
            Require(controller.HasSavedProgress && !string.IsNullOrWhiteSpace(controller.SaveStatus), "The controller does not expose its successful save status.");
            string before = State(controller);
            Require(State(Boot(controller.PersistencePath)) == before, "The actual initial assets failed a JSON roundtrip.");
        }

        private static RpgEventController PendingTraveller(string path)
        {
            var controller = Boot(path);
            controller.Choose(0);
            Require(controller.MoveToCell(1, 2), controller.LastError);
            var bandage = Load<RpgItem>("Bandage.asset");
            controller.UseItem(bandage);
            Require(controller.Session.IsSpecialInteraction && controller.Player.CountItem(bandage) == 1,
                "The B2 bandage use must consume exactly one item and open its follow-up choices.");
            return controller;
        }

        private static void ValidatePendingInteraction()
        {
            string path = TestPath("pending");
            var controller = PendingTraveller(path);
            Set(controller.Player, "maxHealth", 120);
            Set(controller.Player, "health", 88);
            Set(controller.Player, "strength", 12);
            Set(controller.Player, "agility", 9);
            Set(controller.Player, "intelligence", 8);
            Set(controller.Player, "luck", 4);
            string before = State(controller);
            Save(controller);
            controller = Boot(path);
            Require(State(controller) == before, "Position, player values, bag, or pending interaction did not survive recreation.");
            Require(controller.CurrentEvent == Load<RpgEvent>("Injured Traveler.asset")
                && controller.Session.ActiveInteraction == controller.CurrentEvent.itemInteractions[0],
                "Pending progress did not resolve back to the actual authored event/interaction.");
            controller.UseItem(Load<RpgItem>("Bandage.asset"));
            Require(!controller.Session.HasPendingChoice && controller.Player.CountItem(Load<RpgItem>("Bandage.asset")) == 0,
                "Reload forgot the already-used reaction and let the same cost advance it again.");
        }

        private static void ValidateCompletedCells()
        {
            string path = TestPath("completed");
            var controller = PendingTraveller(path);
            controller.Choose(1);
            Require(!controller.Session.HasPendingChoice, "The traveller follow-up did not finish.");
            string before = State(controller);
            Save(controller);
            controller = Boot(path);
            Require(State(controller) == before, "Completed encounter result or player state changed after reload.");
            string inventory = Inventory(controller);
            int health = controller.Player.Health;
            int intelligence = controller.Player.GetStat(RpgStat.Intelligence);
            Require(controller.MoveToCell(0, 1) && !controller.Session.HasPendingChoice,
                "The completed starting cell reopened after reload.");
            Require(controller.MoveToCell(1, 2) && !controller.Session.HasPendingChoice,
                "The completed traveller cell reopened after reload.");
            controller.Choose(1);
            Require(Inventory(controller) == inventory && controller.Player.Health == health
                && controller.Player.GetStat(RpgStat.Intelligence) == intelligence,
                "A completed cell granted its outcome or reward twice after reload.");
        }

        private static string Inventory(RpgEventController controller)
            => string.Join(";", controller.Player.Inventory.Select(stack => stack.item.name + "=" + stack.amount));

        private static void ValidateDeathAndNewGame()
        {
            string path = TestPath("death");
            var controller = Boot(path);
            string authored = State(controller);
            controller.Choose(1);
            Set(controller.Player, "health", 0);
            Save(controller);
            controller = Boot(path);
            Require(!controller.Player.IsAlive && !controller.Session.HasPendingChoice && !controller.MoveToCell(1, 1),
                "A dead exploration was revived or allowed to move on load.");
            controller.NewExploration();
            Require(State(controller) == authored, "New exploration copied the dead runtime state instead of the authored starting state.");
            Require(State(Boot(path)) == authored, "New exploration did not replace the save with its fresh starting state.");
        }

        private static void ValidateRejectedLoads()
        {
            string path = TestPath("invalid");
            var controller = Boot(path);
            Save(controller);
            string valid = File.ReadAllText(path);
            string before = State(controller);
            foreach (string invalid in new[] { "{ not valid JSON", "{}", Regex.Replace(valid, "\\\"version\\\"\\s*:\\s*\\d+", "\"version\":999") })
            {
                Require(invalid != valid, "The incompatible-format fixture did not change the version.");
                File.WriteAllText(path, invalid);
                Require(!controller.TryLoadProgress(out string error) && !string.IsNullOrWhiteSpace(error), "An invalid save loaded without a readable error.");
                Require(State(controller) == before && File.ReadAllText(path) == invalid,
                    "A rejected load changed live progress or overwrote the invalid save.");
            }
        }

        private static void ValidateWriteFailure()
        {
            string path = TestPath("last-good");
            var controller = Boot(path);
            Save(controller);
            string original = File.ReadAllText(path);
            string before = State(controller);
            // Lock the actual destination, exercising the replacement path rather than
            // only failure to create an unrelated save. Windows must preserve the old file.
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Require(!controller.TrySaveProgress(out string lockedError) && !string.IsNullOrWhiteSpace(lockedError),
                    "Replacing the locked current save must report a write failure.");
            Require(State(controller) == before && File.ReadAllText(path) == original,
                "A failed replacement changed current progress or the last successful save.");
            string blockedPath = Path.Combine(testDirectory, "directory-is-not-a-save-file");
            Directory.CreateDirectory(blockedPath);
            controller.PersistencePath = blockedPath;
            Require(!controller.TrySaveProgress(out string error) && !string.IsNullOrWhiteSpace(error), "Writing a save over a directory must fail visibly.");
            Require(State(controller) == before && File.ReadAllText(path) == original,
                "A failed write changed current progress or the prior successful save.");
        }

        private static void ValidateProtectedStartup()
        {
            string path = TestPath("protected-startup");
            const string corrupt = "{ not valid JSON";
            File.WriteAllText(path, corrupt);
            var controller = Boot(path);
            Require(controller.Column == 0 && controller.Row == 1 && controller.Session.HasPendingChoice,
                "A corrupt startup save did not leave the authored starting encounter usable.");
            Require(!string.IsNullOrWhiteSpace(controller.SaveStatus) && File.ReadAllText(path) == corrupt,
                "Startup silently replaced the corrupt save or omitted a readable status.");
            controller.Choose(0);
            Require(!controller.TrySaveProgress(out string error) && !string.IsNullOrWhiteSpace(error)
                && File.ReadAllText(path) == corrupt,
                "Continuing a fresh temporary run overwrote the protected corrupt save.");
            controller.NewExploration();
            Require(controller.Player.Health == 80 && controller.Column == 0 && controller.Row == 1
                && controller.Session.HasPendingChoice && File.ReadAllText(path) != corrupt,
                "Explicit new exploration did not replace the corrupt file with a fresh authored run.");
            Require(controller.TryLoadProgress(out error) && controller.TrySaveProgress(out error),
                "Explicit recovery left the new save unreadable or permanently blocked: " + error);
        }

        private static void ValidateSceneControls()
        {
            string path = TestPath("scene-controls");
            var controller = Boot(path);
            string authored = State(controller);
            var panel = Object.FindFirstObjectByType<RpgProgressPanel>(FindObjectsInactive.Include);
            Require(panel != null && Get<RpgEventController>(panel, "controller") == controller,
                "The progress panel does not reference the saved scene's controller.");
            Require(Get<Text>(panel, "statusLabel") != null && Get<Button>(panel, "continueButton") != null
                && Get<Text>(panel, "newExplorationLabel") != null && Get<GameObject>(panel, "cancelButton") != null,
                "Progress controls are missing a serialized UI reference.");
            Button save = ProgressButton(panel, "Progress Save", nameof(RpgProgressPanel.SaveProgress));
            Button resume = ProgressButton(panel, "Progress Continue", nameof(RpgProgressPanel.ContinueExploration));
            Button fresh = ProgressButton(panel, "Progress New Exploration", nameof(RpgProgressPanel.RequestNewExploration));
            Button cancel = ProgressButton(panel, "Progress Cancel", nameof(RpgProgressPanel.CancelNewExploration));
            controller.Choose(0);
            string saved = State(controller);
            save.onClick.Invoke();
            Require(File.Exists(path) && resume.interactable, "The saved scene's save button did not enable continuing.");
            controller.Player.AddItem(Load<RpgItem>("Bandage.asset"), 3);
            resume.onClick.Invoke();
            Require(State(controller) == saved, "The saved scene's continue button did not restore progress.");
            string bytes = File.ReadAllText(path);
            fresh.onClick.Invoke();
            Require(State(controller) == saved && File.ReadAllText(path) == bytes
                && Get<GameObject>(panel, "cancelButton").activeSelf,
                "The first new exploration click reset progress instead of requesting confirmation.");
            cancel.onClick.Invoke();
            Require(State(controller) == saved && !Get<GameObject>(panel, "cancelButton").activeSelf,
                "Cancelling a new exploration changed progress or left confirmation active.");
            fresh.onClick.Invoke();
            fresh.onClick.Invoke();
            Require(State(controller) == authored && !Get<GameObject>(panel, "cancelButton").activeSelf,
                "Confirming a new exploration through scene buttons did not reset to the authored start.");
            Require(State(Boot(path)) == authored, "The confirmed scene reset was not persisted.");
        }

        private static Button ProgressButton(RpgProgressPanel panel, string name, string method)
        {
            Button button = panel.GetComponentsInChildren<Button>(true).FirstOrDefault(candidate => candidate.name == name);
            Require(button != null, "Missing saved scene button " + name);
            bool found = false;
            for (int index = 0; index < button.onClick.GetPersistentEventCount(); index++)
            {
                if (button.onClick.GetPersistentTarget(index) != panel || button.onClick.GetPersistentMethodName(index) != method) continue;
                Require(button.onClick.GetPersistentListenerState(index) != UnityEventCallState.Off, name + " callback is disabled.");
                // Promote in memory only; the simulated scene is discarded after this check.
                button.onClick.SetPersistentListenerState(index, UnityEventCallState.EditorAndRuntime);
                found = true;
            }
            Require(found, "Missing persistent progress callback " + name + " -> " + method);
            return button;
        }

        private static T Get<T>(object target, string field)
            => (T)target.GetType().GetField(field, PrivateFields).GetValue(target);

        private static void Set(object target, string field, object value)
            => target.GetType().GetField(field, PrivateFields).SetValue(target, value);
    }
}
