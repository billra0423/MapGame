#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MapGame.Drawing;
using MapGame.MapStamps;
using MapGame.Notebook;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg
{
    // Opt-in checks run inside the Windows player, using a dedicated data directory.
    // A normal launch never creates this component or touches the check data.
    public sealed class Week10PlayerSmoke : MonoBehaviour
    {
        [Serializable] private sealed class Checkpoint
        {
            public int health, enemyHealth, round, focus, random;
            public string player, narrative;
        }
        [Serializable] private sealed class Result
        {
            public string stage, detail, utc;
            public bool passed;
            public int health, completedCells;
            public bool expeditionComplete, acknowledged;
        }
        private static string directory, stage;
        private static string runtimeError;
        private static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private float deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (Application.isEditor) return;
            string[] args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "--week10-smoke-root");
            if (flag < 0) return;
            if (flag + 1 >= args.Length) { Application.Quit(2); return; }
            directory = Path.GetFullPath(args[flag + 1]);
            int stageFlag = Array.IndexOf(args, "--week10-smoke-stage");
            stage = stageFlag >= 0 && stageFlag + 1 < args.Length ? args[stageFlag + 1] : "first";
            Directory.CreateDirectory(directory);
            Directory.CreateDirectory(Path.Combine(directory, "State"));
            Application.logMessageReceived += (message, stack, type) =>
            { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) runtimeError = message + "\n" + stack; };
            SceneManager.sceneLoaded += Redirect;
            var owner = new GameObject("Week 10 player verification");
            DontDestroyOnLoad(owner);
            owner.AddComponent<Week10PlayerSmoke>();
        }

        private static string Data(string name) => Path.Combine(directory, "State", name);
        private static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field, Fields).GetValue(owner);
        private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Fields).SetValue(owner, value);
        private static T Find<T>() where T : Object => Object.FindFirstObjectByType<T>();
        private static Transform Named(string name) => Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .First(t => t.name == name && t.gameObject.scene.IsValid());
        private static Button Button(string name) => Named(name).GetComponent<Button>();
        private static void Require(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); }

        private static void Redirect(Scene scene, LoadSceneMode mode)
        {
            string path = Data("map.png");
            if (!File.Exists(path))
                using (var blank = new MapDrawingCanvas()) Require(blank.TrySave(path, out string error), error);
            var painter = Find<MapPainter>();
            Set(painter, "savePath", path); Set(painter, "savePending", false);
            Require(Get<MapDrawingCanvas>(painter, "canvas").TryLoad(path, out _, out string loadError), loadError);
            Set(Find<NotebookController>(), "storageDirectory", Data("Notebook"));
            var controller = Find<RpgEventController>();
            controller.PersistencePath = Data("progress.json");
            if (stage != "random-start" && stage != "random-start-resume")
                Set(controller, "startingCells", Array.Empty<Vector2Int>());
            Find<MapStampController>().PersistencePath = Data("stamps.json");
        }

        private void Start()
        {
            deadline = Time.realtimeSinceStartup + 180f;
            StartCoroutine(Checked(Run()));
        }

        private void Update()
        { if (Time.realtimeSinceStartup > deadline) Finish(false, "Player verification timed out."); }

        private IEnumerator Checked(IEnumerator routine)
        {
            while (true)
            {
                bool more;
                try { more = routine.MoveNext(); }
                catch (Exception error) { Finish(false, error.ToString()); yield break; }
                if (!more) break;
                yield return routine.Current;
            }
            Finish(string.IsNullOrEmpty(runtimeError), runtimeError ?? "Windows player route, saved state and completion checks passed.");
        }

        private IEnumerator Run()
        {
            for (int frame = 0; frame < 5; frame++) yield return null;
            var controller = Find<RpgEventController>();
            var goal = Find<RpgExpeditionGoal>();
            var stamps = Find<MapStampController>();
            if (stage == "first")
            {
                Require(controller.Column == 0 && controller.Row == 1 && controller.Player.Health == 80, "Fresh Windows player did not start at authored A1.");
                ResolveCurrent(); yield return null;
                Require(controller.MoveToCell(1, 2), controller.LastError); ResolveCurrent();
                for (int frame = 0; frame < 3; frame++) yield return null;
                Find<MapPainter>().FitMap(); Canvas.ForceUpdateCanvases();
                Click(Button("Stamp Palette Toggle")); Click(Button("Stamp Combat")); MapClick(2, 2);
                Require(stamps.GetAt(2, 2) == MapStampKind.Combat, "Windows player stamp did not persist its map click.");
                Require(controller.MoveToCell(2, 2), controller.LastError);
                for (int frame = 0; frame < 3; frame++) yield return null;
                Click(Button("Event Choice 3")); Click(Button("Event Choice 2"));
                Require(controller.Session.IsInCombat && controller.Session.Combat.Round == 3, "The build did not reach a pending battle checkpoint.");
                Require(controller.TrySaveProgress(out string error), error);
                var checkpoint = new Checkpoint { health = controller.Player.Health, enemyHealth = controller.Session.Combat.EnemyHealth,
                    round = controller.Session.Combat.Round, focus = controller.Session.Combat.Focus, random = controller.Session.Combat.RandomState,
                    player = JsonUtility.ToJson(controller.Player.CaptureProgress()), narrative = controller.Narrative };
                File.WriteAllText(Path.Combine(directory, "checkpoint.json"), JsonUtility.ToJson(checkpoint, true));
                Capture("01-combat-checkpoint.png");
            }
            else if (stage == "resume")
            {
                var checkpoint = JsonUtility.FromJson<Checkpoint>(File.ReadAllText(Path.Combine(directory, "checkpoint.json")));
                Require(controller.Column == 2 && controller.Row == 2 && controller.Session.IsInCombat
                    && controller.Player.Health == checkpoint.health && controller.Session.Combat.EnemyHealth == checkpoint.enemyHealth
                    && controller.Session.Combat.Round == checkpoint.round && controller.Session.Combat.Focus == checkpoint.focus
                    && controller.Session.Combat.RandomState == checkpoint.random
                    && JsonUtility.ToJson(controller.Player.CaptureProgress()) == checkpoint.player && controller.Narrative == checkpoint.narrative,
                    "A fresh player process did not restore the full pending battle.");
                Require(stamps.GetAt(2, 2) == MapStampKind.Combat, "The separate stamp file did not survive a player restart.");
                Capture("02-restored-combat.png");
                ResolveCurrent(); yield return null;
                foreach (Vector2Int cell in new[] { new Vector2Int(3, 2), new Vector2Int(4, 3), new Vector2Int(5, 4) })
                {
                    Require(controller.MoveToCell(cell.x, cell.y), controller.LastError);
                    ResolveCurrent(); yield return null;
                }
                goal.RefreshGoal();
                Require(goal.IsComplete && goal.CompletedCount == 6 && Named("Expedition Complete Panel").gameObject.activeInHierarchy,
                    "Six resolved cells, C2 victory and F4 did not open the expedition completion screen.");
                Capture("03-expedition-complete.png");
                Click(Button("Expedition Continue"));
                Require(controller.Session.ExpeditionAcknowledged && !Named("Expedition Complete Panel").gameObject.activeSelf,
                    "The completion acknowledgment button did not save and close the result.");
                for (int frame = 0; frame < 3; frame++) yield return null;
                Find<MapPainter>().FitMap(); Canvas.ForceUpdateCanvases();
                Click(Button("Stamp Palette Toggle")); Click(Button("Stamp Complete")); MapClick(2, 2);
                Require(stamps.GetAt(2, 2) == MapStampKind.Complete, "The defeated enemy's stamp could not be changed to complete.");
                Require(controller.TrySaveProgress(out string error), error);
                Capture("04-expedition-map.png");
            }
            else if (stage == "verify")
            {
                Require(goal.IsComplete && controller.Session.ExpeditionAcknowledged && controller.Column == 5 && controller.Row == 4
                    && controller.Session.CompletedCellCount == 6 && stamps.GetAt(2, 2) == MapStampKind.Complete,
                    "The third player process did not restore acknowledged completion and map status.");
                Find<RpgEventPanel>().CloseResult();
                goal.RefreshGoal();
                Require(!Named("Expedition Complete Panel").gameObject.activeSelf, "Acknowledged completion was presented again after restart.");
                Find<MapPainter>().FitMap();
                Capture("05-completed-restart.png");
                Require(controller.Session.EncounterSeed > 0 && controller.Session.GetObservedEvent(5, 5) == null,
                    "F5 should be an undiscovered cell in a new seeded expedition.");
                Require(controller.MoveToCell(5, 5), controller.LastError);
                string eventId = controller.CurrentEvent.persistentId;
                Require(controller.Session.ObservedCount == 1 && controller.TryLoadProgress(out _)
                    && controller.CurrentEvent.persistentId == eventId && controller.Session.GetObservedEvent(5, 5) == controller.CurrentEvent,
                    "Loading a pending first observation remapped F5.");
                Capture("06-adaptive-observation.png");
            }
            else if (stage == "recover")
            {
                var bandage = controller.Player.Inventory.First(stack => stack.item.selfHeal == 12).item;
                string textBefore = controller.Narrative;
                Click(Button("Bag Slot 1"));
                Capture("07-self-recovery.png");
                Click(Button("Bag Recover Player"));
                Require(controller.Player.Health == 92 && controller.Player.CountItem(bandage) == 1 &&
                    controller.Session.HasPendingChoice && controller.Narrative == textBefore,
                    "Personal healing during a normal event changed the encounter or failed to consume one bandage.");
                ResolveCurrent();
                Require(controller.MoveToCell(1, 2), controller.LastError);
                ResolveCurrent();
                Require(controller.MoveToCell(2, 2), controller.LastError);
                for (int attempt = 0; attempt < 6 && controller.Player.Health == controller.Player.MaxHealth; attempt++)
                    Click(Button("Event Choice 2"));
                Require(controller.Player.Health < controller.Player.MaxHealth, "The scripted fight never created a recovery opportunity.");
                int turn = controller.Session.Combat.Round;
                int enemyHealth = controller.Session.Combat.EnemyHealth;
                Click(Button("Bag Slot 1"));
                Click(Button("Bag Recover Player"));
                Require(controller.Player.CountItem(bandage) == 0 && controller.Session.Combat.Round == turn + 1 &&
                    controller.Session.Combat.EnemyHealth == enemyHealth && controller.Narrative.Contains("체력 +"),
                    "Combat healing did not spend exactly one turn and one item.");
                int health = controller.Player.Health;
                Require(controller.TryLoadProgress(out _) && controller.Player.Health == health &&
                    controller.Player.CountItem(bandage) == 0 && controller.Session.Combat.Round == turn + 1,
                    "Recovery and the enemy response were not written to the RPG save.");
                Capture("08-combat-recovery.png");
            }
            else if (stage == "random-start")
            {
                var candidates = Get<Vector2Int[]>(controller, "startingCells");
                Require(candidates.Length == 5, "Five introductory starting cells should be configured in the scene.");
                var starts = new HashSet<Vector2Int> { CheckStartingCell(controller) };
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    controller.NewExploration();
                    Require(string.IsNullOrEmpty(controller.LastError), controller.LastError);
                    starts.Add(CheckStartingCell(controller));
                }
                Require(starts.Count > 1, "Fresh explorations kept choosing the same starting cell.");

                foreach (Vector2Int start in candidates)
                {
                    Set(controller, "startingCells", new[] { start });
                    controller.NewExploration();
                    Require(CheckStartingCell(controller) == start, "The configured starting cell was not used.");
                    ResolveCurrent();
                    while (controller.Column != 1)
                    {
                        int nextColumn = controller.Column + Math.Sign(1 - controller.Column);
                        Require(controller.MoveToCell(nextColumn, 1), controller.LastError);
                        ResolveCurrent();
                    }
                    foreach (Vector2Int cell in new[] { new Vector2Int(1, 2), new Vector2Int(2, 2),
                        new Vector2Int(3, 2), new Vector2Int(4, 3), new Vector2Int(5, 4) })
                    {
                        Require(controller.MoveToCell(cell.x, cell.y), controller.LastError);
                        ResolveCurrent();
                    }
                    goal.RefreshGoal();
                    Require(goal.IsComplete, $"The route from {(char)('A' + start.x)}{start.y} did not complete the first expedition.");
                    Require(controller.TryAcknowledgeExpedition(out string error), error);
                    yield return null;
                }
            }
            else if (stage == "random-start-resume")
            {
                Require(controller.Column == 5 && controller.Row == 4 && goal.IsComplete && controller.Session.ExpeditionAcknowledged,
                    "Relaunch changed the saved coordinate or goal state of the randomized expedition.");
            }
            else throw new ArgumentException("Unknown Windows player verification stage.");
        }

        private static Vector2Int CheckStartingCell(RpgEventController controller)
        {
            var cell = new Vector2Int(controller.Column, controller.Row);
            Require(cell.x >= 0 && cell.x < 5 && cell.y == 1 && controller.Player.Health == 80 &&
                controller.Session.HasPendingChoice && !controller.Session.IsInCombat && controller.HasSavedProgress,
                "A new exploration did not open and save a safe starting cell.");
            string encounterId = controller.CurrentEvent.persistentId;
            Require(controller.TryLoadProgress(out string error) && controller.Column == cell.x && controller.Row == cell.y &&
                controller.CurrentEvent != null && controller.CurrentEvent.persistentId == encounterId,
                "Continue changed the chosen start or its encounter. " + error);
            return cell;
        }

        private static void ResolveCurrent()
        {
            var controller = Find<RpgEventController>();
            if (controller.Session.IsInCombat)
            {
                for (int turn = 0; turn < 30 && controller.Session.IsInCombat; turn++)
                    Click(Button(controller.Session.Combat.Focus > 0 ? "Event Choice 3" : "Event Choice 2"));
            }
            else if (controller.Session.HasPendingChoice) Click(Button("Event Choice 2"));
            Require(controller.Player.IsAlive && !controller.Session.HasPendingChoice, "Demonstration route failed to resolve its encounter alive.");
            Click(Button("Continue Exploring"));
        }

        private static void Click(Button button)
        {
            Require(button != null && button.gameObject.activeInHierarchy && button.IsInteractable(), "Inactive player control: " + (button == null ? "null" : button.name));
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        }

        private static void MapClick(int column, int row)
        {
            var painter = Find<MapPainter>(); var board = Get<RectTransform>(painter, "mapBoard");
            var canvas = board.GetComponentInParent<Canvas>();
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 local = new Vector2(board.rect.xMin + (column + 0.5f) / RpgEventMap.Columns * board.rect.width,
                board.rect.yMax - (row - 0.5f) / RpgEventMap.Rows * board.rect.height);
            var pointer = new PointerEventData(EventSystem.current) { pointerId = 902, button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(camera, board.TransformPoint(local)) };
            ExecuteEvents.Execute(painter.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(painter.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(painter.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        }

        private static void Capture(string name)
        {
            var canvas = Named("Map UI").GetComponent<Canvas>(); var camera = Find<Camera>();
            var mode = canvas.renderMode; var oldCamera = canvas.worldCamera; float distance = canvas.planeDistance;
            var target = new RenderTexture(1280, 800, 24); target.Create(); camera.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
            Canvas.ForceUpdateCanvases(); camera.Render();
            var previous = RenderTexture.active; RenderTexture.active = target;
            var image = new Texture2D(1280, 800, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 800), 0, 0); image.Apply();
            File.WriteAllBytes(Path.Combine(directory, name), image.EncodeToPNG());
            RenderTexture.active = previous; camera.targetTexture = null; target.Release(); Destroy(target); Destroy(image);
            canvas.renderMode = mode; canvas.worldCamera = oldCamera; canvas.planeDistance = distance;
            Canvas.ForceUpdateCanvases();
        }

        private static void Finish(bool passed, string detail)
        {
            var controller = Find<RpgEventController>();
            var goal = Find<RpgExpeditionGoal>();
            var result = new Result { stage = stage, passed = passed, detail = detail, utc = DateTime.UtcNow.ToString("o"),
                health = controller == null ? 0 : controller.Player.Health,
                completedCells = controller == null ? 0 : controller.Session.CompletedCellCount,
                expeditionComplete = goal != null && goal.IsComplete,
                acknowledged = controller != null && controller.Session.ExpeditionAcknowledged };
            File.WriteAllText(Path.Combine(directory, stage + "-result.json"), JsonUtility.ToJson(result, true));
            Application.Quit(passed ? 0 : 1);
        }
    }
}
#endif
