using System;
using System.IO;
using System.Reflection;
using MapGame.Drawing;
using MapGame.Notebook;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    // Batch entry point: MapGame.TextRpg.Editor.RpgPlayModeChecks.RunBatch.
    // SessionState survives entering/exiting Play mode with domain reload enabled.
    [InitializeOnLoad]
    public static class RpgPlayModeChecks
    {
        private const string Key = "TextRpg.PlayModeChecks.";
        private const string Report = "Logs/text-rpg-playmode-result.txt";
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        static RpgPlayModeChecks()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += Update;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.logMessageReceived += OnLog;
        }

        [MenuItem("Tools/Text RPG/Run Play mode checks")]
        public static void Run()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Begin(false);
        }

        public static void RunBatch() { Begin(true); }

        private static void Begin(bool batch)
        {
            try
            {
                Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Begin the smoke check in Edit mode.");
                Directory.CreateDirectory("Logs");
                Directory.CreateDirectory("Temp/TextRpgPlayModeChecks");
                File.WriteAllText(Report, "RUNNING actual Play mode smoke checks" + Environment.NewLine);
                SessionState.SetBool(Key + "active", true);
                SessionState.SetBool(Key + "batch", batch);
                SessionState.SetString(Key + "error", "");
                SessionState.SetString(Key + "drawing", Path.GetFullPath("Temp/TextRpgPlayModeChecks/" + Guid.NewGuid().ToString("N") + ".png"));
                SessionState.SetString(Key + "notebook", Path.GetFullPath("Temp/TextRpgPlayModeChecks/Notebook-" + Guid.NewGuid().ToString("N")));
                SessionState.SetString(Key + "progress", Path.GetFullPath("Temp/TextRpgPlayModeChecks/Progress-" + Guid.NewGuid().ToString("N") + ".json"));
                SessionState.SetBool(Key + "resume", false);
                SessionState.SetString(Key + "phase", "entering");
                SessionState.SetInt(Key + "exitCode", 1);
                SetDeadline(120);
                EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex) { Finish(1, ex.ToString()); }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            // Awake only loads a PNG. Redirect before Start/Update can write a migrated drawing.
            foreach (var painter in Object.FindObjectsByType<MapPainter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Set(painter, "savePath", SessionState.GetString(Key + "drawing", ""));
                Set(painter, "savePending", false);
            }
            foreach (var notebook in Object.FindObjectsByType<NotebookController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Set(notebook, "storageDirectory", SessionState.GetString(Key + "notebook", ""));
            foreach (var controller in Object.FindObjectsByType<RpgEventController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                controller.PersistencePath = SessionState.GetString(Key + "progress", "");
                Set(controller, "startingCells", Array.Empty<Vector2Int>());
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                SessionState.SetInt(Key + "firstFrame", Time.frameCount);
                SessionState.SetString(Key + "phase", SessionState.GetBool(Key + "resume", false) ? "resuming" : "running");
            }
            else if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetString(Key + "phase", "") == "restarting")
            {
                SessionState.SetString(Key + "phase", "entering-resume");
                EditorApplication.delayCall += () =>
                {
                    if (SessionState.GetBool(Key + "active", false)) EditorApplication.EnterPlaymode();
                };
            }
            else if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetString(Key + "phase", "") == "exiting")
                Exit();
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (SessionState.GetBool(Key + "active", false)
                && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                && SessionState.GetString(Key + "error", "").Length == 0)
                SessionState.SetString(Key + "error", message + Environment.NewLine + stackTrace);
        }

        private static void Update()
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            string phase = SessionState.GetString(Key + "phase", "");
            if (DateTime.TryParse(SessionState.GetString(Key + "deadline", ""), null,
                System.Globalization.DateTimeStyles.RoundtripKind, out DateTime deadline) && DateTime.UtcNow >= deadline)
            {
                if (phase == "exiting") Exit();
                else Finish(1, "Timed out waiting for Play mode smoke checks.");
                return;
            }
            if (phase == "exiting")
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode) Exit();
                return;
            }
            if ((phase != "running" && phase != "resuming") || !EditorApplication.isPlaying
                || Time.frameCount - SessionState.GetInt(Key + "firstFrame", Time.frameCount) < 3) return;
            try
            {
                Require(SessionState.GetString(Key + "error", "").Length == 0, SessionState.GetString(Key + "error", ""));
                if (phase == "resuming")
                {
                    CheckResumedProgress();
                    Finish(0, "Play mode scene buttons, item experiments, drawing/notebook, new exploration confirmation, automatic save and resume across two Play sessions without duplicate costs/rewards");
                }
                else
                {
                    CheckRuntime();
                    PrepareProgressRestart();
                    SessionState.SetBool(Key + "resume", true);
                    SessionState.SetString(Key + "phase", "restarting");
                    SetDeadline(120);
                    EditorApplication.ExitPlaymode();
                }
            }
            catch (Exception ex) { Finish(1, ex.ToString()); }
        }

        private static void CheckRuntime()
        {
            var controller = Object.FindFirstObjectByType<RpgEventController>();
            var panel = Object.FindFirstObjectByType<RpgEventPanel>();
            var painter = Object.FindFirstObjectByType<MapPainter>();
            Require(controller != null && panel != null && painter != null, "The Map scene must load its controllers.");
            Require(Get<string>(painter, "savePath") == SessionState.GetString(Key + "drawing", ""), "Drawing writes must use the temporary test path.");
            var bandage = Load<RpgItem>("Bandage.asset");
            var key = Load<RpgItem>("Old Key.asset");
            var herb = Load<RpgItem>("Healing Herb.asset");
            Require(controller.Column == 0 && controller.Row == 1 && controller.Session.HasPendingChoice,
                "Start must open the A1 event.");
            Require(controller.Player.Health == 80 && controller.Player.CountItem(bandage) == 2 && controller.Player.CountItem(key) == 1,
                "Serialized initial health and inventory must survive entering Play mode.");
            Button[] choices = Get<Button[]>(panel, "choiceButtons");
            SelectBagItem(panel, bandage);
            Require(Get<Button>(panel, "useItemButton").interactable, "The scene predicted an unsuitable experiment and blocked its button.");
            Click(Get<Button>(panel, "useItemButton"));
            Require(!controller.Session.HasPendingChoice && !controller.Session.IsSpecialInteraction
                && !controller.Session.LastItemAttemptAdvanced && controller.Player.CountItem(bandage) == 1,
                "An unsuitable experiment must consume one item and finish the event.");
            Require(Get<Text>(panel, "narrative").text.Contains(controller.Session.LastItemAttemptNarrative)
                && Get<GameObject>(panel, "continueButton").activeInHierarchy
                && !controller.Session.CanChoose(0, out _),
                "The failed attempt must display its result and prevent further choices.");
            // Restart only the test's session so the independent successful route
            // still begins with the scene's original inventory and A1 content.
            controller.Player.AddItem(bandage, 1);
            Set(controller, "session", null);
            Set(controller, "travel", null);
            Require(controller.EnterCell(0, 1), controller.LastError);
            Click(choices[0]);
            Require(!controller.Session.HasPendingChoice && controller.Player.CountItem(herb) == 2, "The A1 scene choice must grant two herbs.");
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());
            Require(!Get<GameObject>(panel, "panel").activeSelf, "Continue must close the result panel.");
            Require(controller.MoveToCell(1, 2), controller.LastError);
            Click(Get<Button[]>(panel, "bagButtons")[0]);
            Require(Get<Text>(panel, "itemSlotLabel").text.Contains(bandage.displayName), "The first bag slot must select the starting bandage.");
            Click(Get<Button>(panel, "useItemButton"));
            Require(controller.Session.IsSpecialInteraction && controller.Player.CountItem(bandage) == 1,
                "The real use button must consume one bandage and open its branch.");
            SelectBagItem(panel, key);
            Require(Get<Button>(panel, "useItemButton").interactable,
                "Further experiments must remain possible before the event has been resolved.");
            Click(choices[0]);
            Require(!controller.Session.HasPendingChoice, "The special branch must resolve through its scene button.");
            int hp = controller.Player.Health, herbs = controller.Player.CountItem(herb);
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());
            Require(controller.MoveToCell(0, 1), controller.LastError);
            Require(!controller.Session.HasPendingChoice && controller.Player.Health == hp && controller.Player.CountItem(herb) == herbs,
                "Revisiting A1 must preserve health and inventory without repeating its reward.");
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());

            CheckFireExperiments(controller, panel);
            CheckNotebook(painter);
            painter.FitMap();
            painter.SelectDraw();
            Canvas.ForceUpdateCanvases();
            var board = Get<RectTransform>(painter, "mapBoard");
            var canvas = Get<MapDrawingCanvas>(painter, "canvas");
            int x = MapDrawingCanvas.Width / 2, y = MapDrawingCanvas.Height / 2;
            Color32 before = canvas.Texture.GetPixel(x, y);
            string hex = before.Equals(new Color32(211, 23, 111, 255)) ? "#26A85C" : "#D3176F";
            painter.SelectColor(hex);
            var uiCanvas = board.GetComponentInParent<Canvas>();
            Camera camera = uiCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : uiCanvas.worldCamera;
            var pointer = new PointerEventData(EventSystem.current)
            {
                pointerId = 42,
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(camera, board.TransformPoint(board.rect.center))
            };
            painter.OnPointerDown(pointer);
            painter.OnPointerUp(pointer);
            ColorUtility.TryParseHtmlString(hex, out Color ink);
            Require(((Color32)canvas.Texture.GetPixel(x, y)).Equals((Color32)ink), "A pointer stroke must paint the map center.");
            painter.Undo();
            Require(((Color32)canvas.Texture.GetPixel(x, y)).Equals(before), "Undo must restore the pixel under the pointer stroke.");
            painter.SaveDrawing();
            Require(File.Exists(SessionState.GetString(Key + "drawing", "")), "The drawing must save to the temporary PNG.");
            Require(SessionState.GetString(Key + "error", "").Length == 0, SessionState.GetString(Key + "error", ""));
        }

        private static void CheckFireExperiments(RpgEventController controller, RpgEventPanel panel)
        {
            var torch = Load<RpgItem>("Torch.asset");
            Require(torch != null && controller.Player.CountItem(torch) > 0, "The starting inventory needs a torch for experimentation.");
            var map = Get<RpgEventMap>(controller, "eventMap");
            EnterMappedEvent(controller, map, Load<RpgEvent>("Hunter Supper.asset"));
            SelectBagItem(panel, torch);
            Click(Get<Button>(panel, "useItemButton"));
            Require(controller.Session.IsSpecialInteraction && controller.Session.LastItemAttemptAdvanced,
                "The small torch could not advance the cooking encounter through the real UI.");
            Click(Get<Button[]>(panel, "choiceButtons")[0]);
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());

            EnterMappedEvent(controller, map, Load<RpgEvent>("Damp Thicket.asset"));
            SelectBagItem(panel, torch);
            Button use = Get<Button>(panel, "useItemButton");
            string hint = Get<Text>(panel, "itemUseHint").text;
            foreach (string secret in new[] { "Fire", "minimumLevel", "레벨", "필요", "Lv" })
                Require(hint.IndexOf(secret, StringComparison.OrdinalIgnoreCase) < 0, "The UI exposed a hidden requirement: " + secret);
            Require(use.interactable, "The insufficient fire level disabled the attempt button.");
            Click(use);
            Require(!controller.Session.LastItemAttemptAdvanced && !controller.Session.IsSpecialInteraction
                && !controller.Session.HasPendingChoice && controller.Player.CountItem(torch) == 0,
                "Insufficient heat should produce a result, spend the torch, and finish the encounter.");
            Require(Get<Text>(panel, "narrative").text.Contains(controller.Session.LastItemAttemptNarrative),
                "The weak-fire response was not visible in the real scene UI.");
            Require(!use.interactable && !controller.Session.CanChoose(0, out _),
                "A failed experiment left another attempt or normal choice available.");
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());
        }

        private static Button ProgressButton(string name)
        {
            foreach (var button in Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (button.name == name) return button;
            throw new InvalidOperationException("Missing progress button " + name);
        }

        private static void PrepareProgressRestart()
        {
            var controller = Object.FindFirstObjectByType<RpgEventController>();
            var panel = Object.FindFirstObjectByType<RpgEventPanel>();
            string drawing = Convert.ToBase64String(File.ReadAllBytes(SessionState.GetString(Key + "drawing", "")));
            string notebook = Path.Combine(SessionState.GetString(Key + "notebook", ""), "page-0001.png");
            string notebookInk = Convert.ToBase64String(File.ReadAllBytes(notebook));
            int hp = controller.Player.Health;
            string previous = File.ReadAllText(controller.PersistencePath);
            Click(ProgressButton("Progress New Exploration"));
            Require(controller.Player.Health == hp && File.ReadAllText(controller.PersistencePath) == previous,
                "Requesting a new exploration must wait for a second confirmation.");
            Click(ProgressButton("Progress Cancel"));
            Click(ProgressButton("Progress New Exploration"));
            Click(ProgressButton("Progress New Exploration"));
            var bandage = Load<RpgItem>("Bandage.asset");
            Require(controller.Column == 0 && controller.Row == 1 && controller.Player.Health == 80
                && controller.Player.CountItem(bandage) == 2 && controller.Session.HasPendingChoice,
                "Confirmed new exploration must restore the scene-authored starting state.");
            Require(Convert.ToBase64String(File.ReadAllBytes(SessionState.GetString(Key + "drawing", ""))) == drawing
                && Convert.ToBase64String(File.ReadAllBytes(notebook)) == notebookInk,
                "New exploration must preserve the player's map and notebook records.");
            Click(Get<Button[]>(panel, "choiceButtons")[0]);
            Require(controller.MoveToCell(1, 2), controller.LastError);
            SelectBagItem(panel, bandage);
            Click(Get<Button>(panel, "useItemButton"));
            Require(controller.Session.IsSpecialInteraction && controller.Player.CountItem(bandage) == 1,
                "The restart checkpoint must be inside the consumed bandage interaction.");
            Click(ProgressButton("Progress Save"));
            Require(File.Exists(controller.PersistencePath), "Progress save button did not create the isolated file.");
            SessionState.SetInt(Key + "savedHealth", controller.Player.Health);
            SessionState.SetString(Key + "savedNarrative", controller.Narrative);
        }

        private static void CheckResumedProgress()
        {
            var controller = Object.FindFirstObjectByType<RpgEventController>();
            var panel = Object.FindFirstObjectByType<RpgEventPanel>();
            var bandage = Load<RpgItem>("Bandage.asset");
            var herb = Load<RpgItem>("Healing Herb.asset");
            Require(controller.PersistencePath == SessionState.GetString(Key + "progress", ""), "Resume used a real player save path.");
            Require(controller.Column == 1 && controller.Row == 2 && controller.Session.IsSpecialInteraction
                && controller.Player.Health == SessionState.GetInt(Key + "savedHealth", -1)
                && controller.Player.CountItem(bandage) == 1 && controller.Player.CountItem(herb) == 2
                && controller.Narrative == SessionState.GetString(Key + "savedNarrative", ""),
                "Start must restore location, inventory, health, narrative and active special branch after a full Play restart.");
            Require(Get<GameObject>(panel, "panel").activeInHierarchy
                && Get<Text>(panel, "narrative").text == controller.Narrative,
                "Resuming must reopen the restored encounter in the scene UI.");
            Click(Get<Button[]>(panel, "choiceButtons")[0]);
            int health = controller.Player.Health, herbs = controller.Player.CountItem(herb);
            Click(ProgressButton("Progress Continue"));
            Require(!controller.Session.HasPendingChoice && controller.Player.Health == health
                && controller.Player.CountItem(herb) == herbs && controller.Player.CountItem(bandage) == 1,
                "Reloading a resolved event repeated its reward or its item cost.");
            Require(controller.MoveToCell(0, 1) && !controller.Session.HasPendingChoice
                && controller.Player.CountItem(herb) == herbs, "Reload lost the A1 completed-cell history.");
            Require(controller.MoveToCell(1, 2) && !controller.Session.HasPendingChoice
                && controller.Player.Health == health, "Reload lost the B2 completed-cell history.");
            Require(SessionState.GetString(Key + "error", "").Length == 0, SessionState.GetString(Key + "error", ""));
        }

        private static void EnterMappedEvent(RpgEventController controller, RpgEventMap map, RpgEvent encounter)
        {
            Require(encounter != null, "The serialized example event is missing.");
            for (int row = 1; row <= RpgEventMap.Rows; row++)
                for (int column = 0; column < RpgEventMap.Columns; column++)
                    if (map.GetEvent(column, row) == encounter)
                    {
                        Require(controller.EnterCell(column, row), controller.LastError);
                        return;
                    }
            throw new InvalidOperationException("The example map never uses " + encounter.name);
        }

        private static void SelectBagItem(RpgEventPanel panel, RpgItem item)
        {
            Button pageButton = Get<Button>(panel, "bagPageButton");
            for (int page = 0; page < 32; page++)
            {
                Text[] labels = Get<Text[]>(panel, "bagLabels");
                Button[] buttons = Get<Button[]>(panel, "bagButtons");
                for (int slot = 0; slot < labels.Length; slot++)
                    if (labels[slot].text.StartsWith(item.displayName + "\n", StringComparison.Ordinal))
                    {
                        Click(buttons[slot]);
                        return;
                    }
                if (!pageButton.gameObject.activeInHierarchy) break;
                Click(pageButton);
            }
            throw new InvalidOperationException("No scene bag slot displays " + item.displayName);
        }

        private static void CheckNotebook(MapPainter painter)
        {
            var notebook = Object.FindFirstObjectByType<NotebookController>();
            Require(notebook != null && !notebook.IsOpen, "The scene notebook must start closed.");
            Click(Get<Button>(notebook, "openButton"));
            Require(notebook.IsOpen && painter.InputBlocked && notebook.PageIndex == 0 && notebook.PageCount == 1,
                "The notebook open button must show a new blank page and block map input.");
            Canvas.ForceUpdateCanvases();
            RectTransform surface = Get<RectTransform>(notebook, "writingSurface");
            var pointer = new PointerEventData(EventSystem.current)
            {
                pointerId = 84,
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, surface.TransformPoint(surface.rect.center))
            };
            ExecuteEvents.Execute(surface.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(surface.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            Require(Get<MapDrawingCanvas>(notebook, "canvas").Texture.GetPixel(512, 704).a == 1, "Notebook pointer input did not write ink.");
            Click(Get<Button>(notebook, "nextButton"));
            Require(notebook.PageIndex == 1 && notebook.PageCount == 2
                && Get<MapDrawingCanvas>(notebook, "canvas").Texture.GetPixel(512, 704).a == 0, "The new notebook page must be blank.");
            Click(Get<Button>(notebook, "previousButton"));
            Require(notebook.PageIndex == 0 && Get<MapDrawingCanvas>(notebook, "canvas").Texture.GetPixel(512, 704).a == 1,
                "Turning back lost the first page's handwriting.");
            notebook.Close();
            Require(!notebook.IsOpen && !painter.InputBlocked, "Closing the notebook did not restore map input.");
            var restored = new NotebookDocument(SessionState.GetString(Key + "notebook", ""));
            Require(restored.TryOpen(out string error) && restored.PageCount == 2 && restored.PageIndex == 0, "Notebook page metadata was not saved: " + error);
        }

        private static void Click(Button button)
        {
            Require(button != null && button.gameObject.activeInHierarchy && button.IsInteractable(), "The scene button must be visible and interactable.");
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current)
                { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        }

        private static void Finish(int code, string message)
        {
            SessionState.SetInt(Key + "exitCode", code);
            SessionState.SetString(Key + "phase", "exiting");
            SetDeadline(15);
            try { Directory.CreateDirectory("Logs"); File.AppendAllText(Report, (code == 0 ? "PASS " : "FAIL ") + message + Environment.NewLine); }
            catch (Exception ex) { Debug.LogWarning("Could not write Play mode report: " + ex.Message); }
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
            else Exit();
        }

        private static void Exit()
        {
            SessionState.SetBool(Key + "active", false);
            int code = SessionState.GetInt(Key + "exitCode", 1);
            if (SessionState.GetBool(Key + "batch", true)) EditorApplication.Exit(code);
            else if (code == 0) Debug.Log("Play mode checks passed. Report: " + Path.GetFullPath(Report));
            else Debug.LogError("Play mode checks failed. Report: " + Path.GetFullPath(Report));
        }

        private static void SetDeadline(int seconds) => SessionState.SetString(Key + "deadline", DateTime.UtcNow.AddSeconds(seconds).ToString("o"));
        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>("Assets/TextRpg/Examples/" + name);
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Fields).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);
        private static void Require(bool condition, string error) { if (!condition) throw new InvalidOperationException(error); }
    }
}
