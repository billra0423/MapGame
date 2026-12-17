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
    // Actual six-cell Map route, authored goal UI and Unity JSON. Test saves never
    // use a personal progress path and simulated scene state is never saved.
    public static class ExpeditionGoalChecks
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Report = "Logs/expedition-goal-result.txt";
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();
        private static string directory;

        [MenuItem("Tools/Text RPG/Run expedition goal checks")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play mode before goal checks.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] original = EditorSceneManager.GetSceneManagerSetup();
            directory = Path.GetFullPath("Temp/ExpeditionGoalChecks/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            passed.Clear(); failed.Clear();
            try
            {
                Check("authored goal references and initial zero progress", CheckScene);
                Check("six adjacent encounters complete the goal after the result is closed", CheckRoute);
                Check("acknowledgment button saves once and does not return on reload", CheckAcknowledgment);
                Check("new exploration resets goal facts and acknowledgment", CheckNewExploration);
                Check("locked progress file rolls acknowledgment back and permits retry", CheckFailedAcknowledgment);
                Directory.CreateDirectory("Logs");
                File.WriteAllLines(Report, passed.Select(value => "PASS " + value).Concat(failed.Select(value => "FAIL " + value)));
                if (failed.Count != 0) throw new InvalidOperationException(failed.Count + " expedition goal checks failed. " + Report);
                Debug.Log(passed.Count + " expedition goal checks passed. " + Path.GetFullPath(Report));
            }
            finally
            {
                if (original.Any(scene => scene.isLoaded && scene.isActive && !string.IsNullOrEmpty(scene.path)))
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
        private static void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Fields).GetValue(target);
        private static T Find<T>() where T : Object => Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
        private static string PathFor(string name) => Path.Combine(directory, name + ".json");

        private static RpgEventController Boot(string path)
        {
            Require(Path.GetFullPath(path).StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "A goal save path escaped Temp.");
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var controller = Find<RpgEventController>();
            Require(controller != null, "Map has no RPG controller.");
            controller.PersistencePath = path;
            foreach (string field in new[] { "onEventOpened", "onEventResolved", "onRejected", "onPositionChanged" })
            {
                UnityEvent callback = Get<UnityEvent>(controller, field);
                for (int index = 0; index < callback.GetPersistentEventCount(); index++)
                    callback.SetPersistentListenerState(index, UnityEventCallState.EditorAndRuntime);
            }
            controller.GetType().GetMethod("Start", Fields).Invoke(controller, null);
            Goal().RefreshGoal();
            return controller;
        }

        private static RpgExpeditionGoal Goal()
        {
            var goal = Find<RpgExpeditionGoal>();
            Require(goal != null, "Install the First Expedition scene controls before this check.");
            return goal;
        }
        private static RpgEventPanel Panel() => Find<RpgEventPanel>();

        private static Button AcknowledgeButton()
        {
            var goal = Goal();
            GameObject panel = Get<GameObject>(goal, "completionPanel");
            Button button = panel.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(candidate => candidate.name == "Expedition Continue" || candidate.name == "Expedition Continue Button");
            Require(button != null, "The completion panel has no continue button.");
            bool linked = false;
            for (int index = 0; index < button.onClick.GetPersistentEventCount(); index++)
            {
                if (button.onClick.GetPersistentTarget(index) != goal || button.onClick.GetPersistentMethodName(index) != nameof(RpgExpeditionGoal.AcknowledgeCompletion)) continue;
                Require(button.onClick.GetPersistentListenerState(index) != UnityEventCallState.Off, "Completion acknowledgment callback is disabled.");
                button.onClick.SetPersistentListenerState(index, UnityEventCallState.EditorAndRuntime);
                linked = true;
            }
            Require(linked, "Completion acknowledgment is not linked to its saved scene component.");
            return button;
        }

        private static void CheckScene()
        {
            var controller = Boot(PathFor("scene"));
            var goal = Goal();
            Require(Get<RpgEventController>(goal, "controller") == controller && Get<Text>(goal, "statusLabel") != null
                && Get<GameObject>(goal, "completionPanel") != null && Get<Text>(goal, "completionSummary") != null
                && Get<GameObject>(goal, "eventPanel") == Get<GameObject>(Panel(), "panel"), "Goal UI references are incomplete.");
            Require(!goal.IsComplete && goal.CompletedCount == 0 && goal.Status.Contains("0/6")
                && !Get<GameObject>(goal, "completionPanel").activeSelf, "An initial expedition should have zero progress and no completion panel.");
            AcknowledgeButton();
        }

        private static void CompleteRoute(RpgEventController controller, bool closeLastResult)
        {
            Vector2Int[] route = { new Vector2Int(0, 1), new Vector2Int(1, 2), new Vector2Int(2, 2),
                new Vector2Int(3, 2), new Vector2Int(4, 3), new Vector2Int(5, 4) };
            var goal = Goal();
            for (int step = 0; step < route.Length; step++)
            {
                Vector2Int cell = route[step];
                if (step > 0) Require(controller.MoveToCell(cell.x, cell.y), "Demo route cannot move to " + cell + ": " + controller.LastError);
                Require(controller.Session.HasPendingChoice, "A new route cell did not open its encounter.");
                if (controller.Session.IsInCombat)
                {
                    for (int turn = 0; turn < 100 && controller.Session.IsInCombat && controller.Player.IsAlive; turn++)
                        controller.Choose(controller.Session.Combat.Round % 2 == 1 && controller.Session.Combat.Focus > 0 ? 2 : 1);
                    Require(!controller.Session.IsInCombat && controller.Player.IsAlive && controller.Session.LastCheckSucceeded,
                        "The authored player could not defeat the C2 wolf on the demo route.");
                }
                else controller.Choose(step == 4 ? 1 : 0);
                Require(controller.Player.IsAlive && !controller.Session.HasPendingChoice && controller.Session.IsCellCompleted(cell.x, cell.y),
                    "The demo route did not resolve " + cell + " alive.");
                goal.RefreshGoal();
                Require(goal.CompletedCount == step + 1, "Goal count does not follow distinct route cells.");
                Require(!Get<GameObject>(goal, "completionPanel").activeSelf, "Goal completion interrupted the event's result text.");
                if (step < route.Length - 1 || closeLastResult)
                {
                    Panel().CloseResult();
                    goal.RefreshGoal();
                }
            }
        }

        private static void CheckRoute()
        {
            var controller = Boot(PathFor("route"));
            CompleteRoute(controller, false);
            var goal = Goal();
            Require(goal.IsComplete && goal.CompletedCount == 6 && controller.Session.IsCombatCellCompleted(2, 2)
                && controller.Session.IsCellCompleted(5, 4), "The complete six-cell route did not satisfy all required facts.");
            Require(Get<GameObject>(Panel(), "panel").activeSelf && !Get<GameObject>(goal, "completionPanel").activeSelf,
                "The last encounter result must remain visible before completion is shown.");
            Panel().CloseResult(); goal.RefreshGoal();
            Require(Get<GameObject>(goal, "completionPanel").activeInHierarchy, "Closing the final result did not show expedition completion.");
            Text summary = Get<Text>(goal, "completionSummary");
            Canvas.ForceUpdateCanvases();
            Require(summary.text.Contains("6칸") && summary.text.Contains("C2") && summary.text.Contains("F4"), "Completion summary omitted route facts.");
            Require(summary.preferredHeight <= summary.rectTransform.rect.height + 1, "Completion summary is clipped by its authored panel.");
        }

        private static void CheckAcknowledgment()
        {
            string path = PathFor("acknowledgment");
            var controller = Boot(path); CompleteRoute(controller, true);
            string before = JsonUtility.ToJson(controller.Player);
            AcknowledgeButton().onClick.Invoke();
            Require(controller.Session.ExpeditionAcknowledged && !Get<GameObject>(Goal(), "completionPanel").activeSelf
                && File.Exists(path) && JsonUtility.ToJson(controller.Player) == before,
                "The scene acknowledgment did not save completion or granted another outcome.");
            controller = Boot(path); Panel().CloseResult(); Goal().RefreshGoal();
            Require(Goal().IsComplete && controller.Session.ExpeditionAcknowledged
                && !Get<GameObject>(Goal(), "completionPanel").activeSelf, "Saved acknowledged completion reopened after loading.");
            Require(controller.MoveToCell(6, 4), "Acknowledged completion prevented continued exploration.");
        }

        private static void CheckNewExploration()
        {
            string path = PathFor("new-exploration");
            var controller = Boot(path); CompleteRoute(controller, true); AcknowledgeButton().onClick.Invoke();
            controller.NewExploration(); Goal().RefreshGoal();
            Require(controller.Column == 0 && controller.Row == 1 && controller.Session.HasPendingChoice
                && !controller.Session.ExpeditionAcknowledged && !Goal().IsComplete && Goal().CompletedCount == 0
                && !Get<GameObject>(Goal(), "completionPanel").activeSelf, "New exploration kept old completion state.");
            controller = Boot(path);
            Require(!controller.Session.ExpeditionAcknowledged && Goal().CompletedCount == 0, "New expedition goal reset was not persisted.");
        }

        private static void CheckFailedAcknowledgment()
        {
            string path = PathFor("failed-acknowledgment");
            var controller = Boot(path); CompleteRoute(controller, true);
            Require(controller.TrySaveProgress(out string error), error);
            string oldFile = File.ReadAllText(path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                AcknowledgeButton().onClick.Invoke();
                Require(!controller.Session.ExpeditionAcknowledged && !string.IsNullOrEmpty(controller.LastError)
                    && Get<GameObject>(Goal(), "completionPanel").activeSelf, "A failed acknowledgment save hid completion or kept an unsaved acknowledgment.");
            }
            Require(File.ReadAllText(path) == oldFile, "Failed acknowledgment changed the previous save.");
            AcknowledgeButton().onClick.Invoke();
            Require(controller.Session.ExpeditionAcknowledged && string.IsNullOrEmpty(controller.LastError)
                && !Get<GameObject>(Goal(), "completionPanel").activeSelf, "Acknowledgment did not recover after the file lock was released.");
            controller = Boot(path);
            Require(controller.Session.ExpeditionAcknowledged && Goal().IsComplete, "Retried acknowledgment was not saved.");
        }
    }
}
