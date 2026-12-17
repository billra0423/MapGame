using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using MapGame.Drawing;
using MapGame.MapStamps;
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
    // Two complete Play sessions, real scene buttons/pointers and isolated personal records.
    [InitializeOnLoad]
    public static class CombatStampPlayModeChecks
    {
        private const string Key = "MapGame.CombatStampPlayChecks.";
        private const string Report = "Logs/combat-stamp-playmode-result.txt";
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        static CombatStampPlayModeChecks()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += Update;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.logMessageReceived += OnLog;
        }

        [MenuItem("Tools/Text RPG/Run combat and stamp Play checks")]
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
                Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Begin combat/stamp checks in Edit mode.");
                string folder = Path.GetFullPath("Temp/CombatStampPlayChecks/" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                Directory.CreateDirectory("Logs");
                File.WriteAllText(Report, "RUNNING two actual Play sessions for combat and map stamps\n");
                SessionState.SetBool(Key + "active", true);
                SessionState.SetBool(Key + "batch", batch);
                SessionState.SetBool(Key + "resume", false);
                SessionState.SetString(Key + "error", "");
                SessionState.SetString(Key + "drawing", Path.Combine(folder, "map.png"));
                SessionState.SetString(Key + "notebook", Path.Combine(folder, "Notebook"));
                SessionState.SetString(Key + "progress", Path.Combine(folder, "progress.json"));
                SessionState.SetString(Key + "stamps", Path.Combine(folder, "stamps.json"));
                SessionState.SetInt(Key + "exitCode", 1);
                SessionState.SetString(Key + "phase", "entering");
                SetDeadline(120);
                EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(1, error.ToString()); }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            foreach (var painter in Object.FindObjectsByType<MapPainter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string path = SessionState.GetString(Key + "drawing", "");
                Set(painter, "savePath", path);
                Set(painter, "savePending", false);
                // Awake precedes sceneLoaded. On the second session use the isolated PNG
                // instead of the user's original PNG that Awake may have read.
                if (File.Exists(path))
                    Require(Get<MapDrawingCanvas>(painter, "canvas").TryLoad(path, out _, out string error), error);
            }
            foreach (var notebook in Object.FindObjectsByType<NotebookController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Set(notebook, "storageDirectory", SessionState.GetString(Key + "notebook", ""));
            foreach (var controller in Object.FindObjectsByType<RpgEventController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                controller.PersistencePath = SessionState.GetString(Key + "progress", "");
                Set(controller, "startingCells", Array.Empty<Vector2Int>());
            }
            foreach (var stamps in Object.FindObjectsByType<MapStampController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                stamps.PersistencePath = SessionState.GetString(Key + "stamps", "");
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
                SetPhase(SessionState.GetBool(Key + "resume", false) ? "resuming" : "start");
            else if (state == PlayModeStateChange.EnteredEditMode && Phase == "restarting")
            {
                SessionState.SetString(Key + "phase", "entering-resume");
                EditorApplication.delayCall += () =>
                {
                    if (SessionState.GetBool(Key + "active", false)) EditorApplication.EnterPlaymode();
                };
            }
            else if (state == PlayModeStateChange.EnteredEditMode && Phase == "exiting") Exit();
        }

        private static void OnLog(string message, string trace, LogType type)
        {
            if (SessionState.GetBool(Key + "active", false) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                && SessionState.GetString(Key + "error", "").Length == 0)
                SessionState.SetString(Key + "error", message + "\n" + trace);
        }

        private static string Phase => SessionState.GetString(Key + "phase", "");
        private static void SetPhase(string phase)
        {
            SessionState.SetString(Key + "phase", phase);
            SessionState.SetInt(Key + "firstFrame", Time.frameCount);
        }

        private static void Update()
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            if (DateTime.TryParse(SessionState.GetString(Key + "deadline", ""), null,
                System.Globalization.DateTimeStyles.RoundtripKind, out DateTime deadline) && DateTime.UtcNow >= deadline)
            {
                if (Phase == "exiting") Exit();
                else Finish(1, "Timed out waiting for combat/stamp Play checks.");
                return;
            }
            if (Phase == "exiting")
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode) Exit();
                return;
            }
            if (!EditorApplication.isPlaying || Time.frameCount - SessionState.GetInt(Key + "firstFrame", Time.frameCount) < 3) return;
            try
            {
                Require(SessionState.GetString(Key + "error", "").Length == 0, SessionState.GetString(Key + "error", ""));
                if (Phase == "start")
                {
                    CheckStartingScene();
                    SetPhase("recording");
                }
                else if (Phase == "recording")
                {
                    CheckStampAndRecords();
                    var controller = Find<RpgEventController>();
                    Require(controller.EnterCell(2, 2), controller.LastError);
                    SetPhase("battle");
                }
                else if (Phase == "battle")
                {
                    PrepareBattleRestart();
                    SessionState.SetBool(Key + "resume", true);
                    SessionState.SetString(Key + "phase", "restarting");
                    SetDeadline(120);
                    EditorApplication.ExitPlaymode();
                }
                else if (Phase == "resuming")
                {
                    CheckRestoredBattle();
                    Finish(0, "six stamp buttons and pointer placement/replacement/remove/undo, separate ink, popup/notebook input blocking, automatic combat/stamp restore across two Play sessions, victory reward once and new exploration preserving personal records");
                }
            }
            catch (Exception error) { Finish(1, error.ToString()); }
        }

        private static void CheckStartingScene()
        {
            var controller = Find<RpgEventController>();
            var painter = Find<MapPainter>();
            var stamps = Find<MapStampController>();
            var panel = Find<RpgEventPanel>();
            Require(controller.Column == 0 && controller.Row == 1 && controller.Player.Health == 80 && controller.Session.HasPendingChoice,
                "The first session must begin with the actual authored A1 player.");
            Require(controller.PersistencePath == SessionState.GetString(Key + "progress", "")
                && stamps.PersistencePath == SessionState.GetString(Key + "stamps", "")
                && Get<string>(painter, "savePath") == SessionState.GetString(Key + "drawing", ""), "A gameplay save path was not isolated.");
            Require(stamps.StampCount == 0, "The first stamp document must be empty.");
            Click(Get<Button[]>(panel, "choiceButtons")[1]);
            Require(!controller.Session.HasPendingChoice, "The A1 passage choice did not resolve.");
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());
            Require(!painter.InputBlocked, "Closing the result must release the map.");
        }

        private static void ChooseStamp(MapStampKind kind)
        {
            Click(Button("Stamp Palette Toggle"));
            Click(Button("Stamp " + kind));
            Require(Find<MapPainter>().SelectedStampMode && Find<MapStampController>().SelectedKind == kind,
                "The palette did not select the requested stamp.");
        }

        private static void CheckStampAndRecords()
        {
            var painter = Find<MapPainter>();
            var controller = Find<RpgEventController>();
            var stamps = Find<MapStampController>();
            painter.FitMap();
            Canvas.ForceUpdateCanvases();
            var ink = Get<MapDrawingCanvas>(painter, "canvas");
            Color32 unchangedPixel = ink.Texture.GetPixel(1536, 1024);
            for (int kind = 0; kind < 6; kind++)
            {
                ChooseStamp((MapStampKind)kind);
                MapClick(painter, 6 + kind, 3);
                Require(stamps.GetAt(6 + kind, 3) == (MapStampKind)kind, "A stamp pointer click did not record the selected kind.");
            }
            Require(stamps.StampCount == 6 && controller.Column == 0 && controller.Row == 1
                && ((Color32)ink.Texture.GetPixel(1536, 1024)).Equals(unchangedPixel),
                "Stamping must neither walk the player nor paint the freehand layer.");
            // A drag must not accidentally stamp its release/click cell.
            var drag = PointerAtCell(painter, 11, 6);
            ExecuteEvents.Execute(painter.gameObject, drag, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(painter.gameObject, drag, ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(painter.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(painter.gameObject, drag, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(painter.gameObject, drag, ExecuteEvents.endDragHandler);
            ExecuteEvents.Execute(painter.gameObject, drag, ExecuteEvents.pointerClickHandler);
            Require(stamps.GetAt(11, 6) == null && stamps.StampCount == 6, "Dragging incorrectly committed a stamp.");

            // Save a distinctive freehand stroke before stamp undo to verify independent histories.
            Click(Button("Draw"));
            string color = unchangedPixel.Equals(new Color32(211, 23, 111, 255)) ? "#26A85C" : "#D3176F";
            painter.SelectColor(color);
            var board = Get<RectTransform>(painter, "mapBoard");
            var drawingPointer = new PointerEventData(EventSystem.current)
            { pointerId = 914, button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(CameraFor(board), board.TransformPoint(board.rect.center)) };
            ExecuteEvents.Execute(painter.gameObject, drawingPointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(painter.gameObject, drawingPointer, ExecuteEvents.pointerUpHandler);
            ColorUtility.TryParseHtmlString(color, out Color expectedInk);
            Require(((Color32)ink.Texture.GetPixel(1536, 1024)).Equals((Color32)expectedInk), "The freehand pointer did not write its independent ink.");
            painter.SaveDrawing();
            SessionState.SetString(Key + "ink", color);

            ChooseStamp(MapStampKind.Complete);
            MapClick(painter, 6, 3);
            Require(stamps.GetAt(6, 3) == MapStampKind.Complete && stamps.StampCount == 6, "Replacement duplicated a cell instead of replacing it.");
            Click(Button("Stamp Palette Toggle"));
            Click(Button("Stamp Remove"));
            MapClick(painter, 6, 3);
            Require(stamps.GetAt(6, 3) == null && stamps.StampCount == 5, "Stamp removal did not remove only the chosen mark.");
            Click(Button("Stamp Palette Toggle"));
            Click(Button("Stamp Undo"));
            Click(Button("Stamp Palette Close"));
            Require(stamps.GetAt(6, 3) == MapStampKind.Complete, "Palette undo did not restore the removed mark.");
            Click(Button("Undo"));
            Require(stamps.GetAt(6, 3) == MapStampKind.Combat && ((Color32)ink.Texture.GetPixel(1536, 1024)).Equals((Color32)expectedInk),
                "Toolbar stamp undo changed freehand ink or failed to restore the replaced mark.");
            Require(stamps.TrySaveStamps(out string stampError), stampError);

            var notebook = Find<NotebookController>();
            Click(Get<Button>(notebook, "openButton"));
            Canvas.ForceUpdateCanvases();
            Require(notebook.IsOpen && painter.InputBlocked, "The notebook must block map stamp input.");
            MapClick(painter, 10, 6);
            Require(stamps.GetAt(10, 6) == null && stamps.StampCount == 6, "Map stamps were written behind the notebook.");
            var page = Get<RectTransform>(notebook, "writingSurface");
            var notePointer = new PointerEventData(EventSystem.current)
            { pointerId = 915, button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(CameraFor(page), page.TransformPoint(page.rect.center)) };
            ExecuteEvents.Execute(page.gameObject, notePointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(page.gameObject, notePointer, ExecuteEvents.pointerUpHandler);
            Click(Button("Notebook Close"));
            Require(!notebook.IsOpen && !painter.InputBlocked, "Closing the notebook must restore map input.");
            string notebookPath = Path.Combine(SessionState.GetString(Key + "notebook", ""), "page-0001.png");
            Require(File.Exists(notebookPath), "Notebook ink did not save to its temporary page.");
            SessionState.SetString(Key + "drawingHash", Hash(SessionState.GetString(Key + "drawing", "")));
            SessionState.SetString(Key + "notebookHash", Hash(notebookPath));
            SessionState.SetString(Key + "stampHash", Hash(stamps.PersistencePath));
            File.AppendAllText(Report, "PASS six stamps through scene buttons and real map pointers, drag rejection, replacement/remove/undo, separate ink and notebook blocking\n");
        }

        private static void PrepareBattleRestart()
        {
            var controller = Find<RpgEventController>();
            var panel = Find<RpgEventPanel>();
            var painter = Find<MapPainter>();
            var stamps = Find<MapStampController>();
            Require(controller.Session.IsInCombat && painter.InputBlocked, "C2 combat must open and shield the map.");
            Require(!Button("Stamp Palette Toggle").interactable, "The stamp palette toggle must be disabled while an event blocks the map.");
            MapClick(painter, 10, 6);
            Require(stamps.GetAt(10, 6) == null && stamps.StampCount == 6, "A pointer stamped behind the combat popup.");
            Click(Get<Button[]>(panel, "choiceButtons")[2]);
            Click(Get<Button[]>(panel, "choiceButtons")[1]);
            Require(controller.Session.IsInCombat && controller.Session.Combat.Round == 3 && controller.Session.Combat.EnemyHealth < 42,
                "The checkpoint must remain inside the wolf battle after skill and guard.");
            Click(Button("Progress Save"));
            Require(string.IsNullOrEmpty(controller.LastError), controller.LastError);
            SessionState.SetString(Key + "battleSnapshot", Snapshot(controller));
            SessionState.SetInt(Key + "enemyHealth", controller.Session.Combat.EnemyHealth);
            SessionState.SetInt(Key + "round", controller.Session.Combat.Round);
            SessionState.SetInt(Key + "focus", controller.Session.Combat.Focus);
            SessionState.SetInt(Key + "random", controller.Session.Combat.RandomState);
            SessionState.SetInt(Key + "health", controller.Player.Health);
            SessionState.SetString(Key + "narrative", controller.Narrative);
            SessionState.SetInt(Key + "meat", controller.Player.CountItem(Load<RpgItem>("Raw Meat.asset")));
        }

        private static void CheckRestoredBattle()
        {
            var controller = Find<RpgEventController>();
            var panel = Find<RpgEventPanel>();
            var painter = Find<MapPainter>();
            var stamps = Find<MapStampController>();
            Require(controller.Column == 2 && controller.Row == 2 && controller.Session.IsInCombat,
                "The second Play session did not automatically resume C2 combat.");
            Require(Snapshot(controller) == SessionState.GetString(Key + "battleSnapshot", "")
                && controller.Session.Combat.EnemyHealth == SessionState.GetInt(Key + "enemyHealth", -1)
                && controller.Session.Combat.Round == SessionState.GetInt(Key + "round", -1)
                && controller.Session.Combat.Focus == SessionState.GetInt(Key + "focus", -1)
                && controller.Session.Combat.RandomState == SessionState.GetInt(Key + "random", -1)
                && controller.Player.Health == SessionState.GetInt(Key + "health", -1)
                && controller.Narrative == SessionState.GetString(Key + "narrative", ""),
                "A full Play restart lost battle HP, round, focus, RNG, stats, inventory or narrative.");
            for (int kind = 0; kind < 6; kind++) Require(stamps.GetAt(6 + kind, 3) == (MapStampKind)kind, "A saved stamp did not restore on Start.");
            Require(stamps.StampCount == 6 && Get<Text>(panel, "narrative").text == controller.Narrative
                && Get<Text>(panel, "combatStatus").gameObject.activeInHierarchy, "Restored stamps or the live battle UI are missing.");
            ColorUtility.TryParseHtmlString(SessionState.GetString(Key + "ink", ""), out Color ink);
            Require(((Color32)Get<MapDrawingCanvas>(painter, "canvas").Texture.GetPixel(1536, 1024)).Equals((Color32)ink),
                "The isolated map ink was not restored on the second session.");
            for (int turn = 0; turn < 10 && controller.Session.IsInCombat; turn++) Click(Get<Button[]>(panel, "choiceButtons")[0]);
            var meat = Load<RpgItem>("Raw Meat.asset");
            Require(!controller.Session.HasPendingChoice && controller.Player.IsAlive && controller.Session.LastCheckSucceeded
                && controller.Player.CountItem(meat) == SessionState.GetInt(Key + "meat", 0) + 2,
                "Finishing the restored battle did not grant exactly the wolf's two meat reward.");
            string player = JsonUtility.ToJson(Capture(controller).player);
            Click(Button("Progress Continue"));
            Require(!controller.Session.HasPendingChoice && JsonUtility.ToJson(Capture(controller).player) == player,
                "Continuing a won battle repeated its reward or stat growth.");
            Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());
            Require(controller.MoveToCell(1, 1), controller.LastError);
            if (controller.Session.HasPendingChoice)
            {
                Click(Get<Button[]>(panel, "choiceButtons")[1]);
                Click(Get<GameObject>(panel, "continueButton").GetComponent<Button>());
            }
            player = JsonUtility.ToJson(Capture(controller).player);
            Require(controller.MoveToCell(2, 2) && !controller.Session.HasPendingChoice
                && JsonUtility.ToJson(Capture(controller).player) == player, "Revisiting the won wolf cell repeated the battle or reward.");
            Click(Button("Progress New Exploration"));
            Click(Button("Progress New Exploration"));
            Require(controller.Column == 0 && controller.Row == 1 && controller.Player.Health == 80 && controller.Session.HasPendingChoice,
                "Confirmed new exploration failed to restore the authored player.");
            Require(stamps.StampCount == 6 && Hash(stamps.PersistencePath) == SessionState.GetString(Key + "stampHash", "")
                && Hash(SessionState.GetString(Key + "drawing", "")) == SessionState.GetString(Key + "drawingHash", "")
                && Hash(Path.Combine(SessionState.GetString(Key + "notebook", ""), "page-0001.png")) == SessionState.GetString(Key + "notebookHash", ""),
                "New exploration changed personal stamp, map or notebook files.");
            Require(SessionState.GetString(Key + "error", "").Length == 0, SessionState.GetString(Key + "error", ""));
        }

        private static RpgProgress Capture(RpgEventController controller)
        {
            var catalog = new RpgProgressCatalog(Get<RpgEventMap>(controller, "eventMap"), Get<RpgPlayerState>(controller, "initialPlayer"));
            return RpgProgressStore.Capture(catalog, controller.Session, controller.Column, controller.Row);
        }
        private static string Snapshot(RpgEventController controller) => JsonUtility.ToJson(Capture(controller));
        private static T Find<T>() where T : Object => Object.FindFirstObjectByType<T>();
        private static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field, Fields).GetValue(owner);
        private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Fields).SetValue(owner, value);
        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>("Assets/TextRpg/Examples/" + name);
        private static Button Button(string name)
            => Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(b => b.name == name);
        private static Camera CameraFor(RectTransform rect)
        { var canvas = rect.GetComponentInParent<Canvas>(); return canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera; }
        private static PointerEventData PointerAtCell(MapPainter painter, int column, int row)
        {
            var board = Get<RectTransform>(painter, "mapBoard");
            Vector2 local = new Vector2(board.rect.xMin + (column + 0.5f) / RpgEventMap.Columns * board.rect.width,
                board.rect.yMax - (row - 0.5f) / RpgEventMap.Rows * board.rect.height);
            return new PointerEventData(EventSystem.current)
            { pointerId = 913, button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(CameraFor(board), board.TransformPoint(local)) };
        }
        private static void MapClick(MapPainter painter, int column, int row)
        {
            var pointer = PointerAtCell(painter, column, row);
            ExecuteEvents.Execute(painter.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(painter.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(painter.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        }
        private static void Click(Button button)
        {
            Require(button != null && button.gameObject.activeInHierarchy && button.IsInteractable(),
                "A scene button is missing, hidden or disabled: " + (button == null ? "null" : button.name));
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current)
                { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        }
        private static string Hash(string path)
        {
            using (SHA256 algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(File.ReadAllBytes(path))).Replace("-", "");
        }
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        private static void SetDeadline(int seconds) => SessionState.SetString(Key + "deadline", DateTime.UtcNow.AddSeconds(seconds).ToString("o"));
        private static void Finish(int code, string message)
        {
            SessionState.SetInt(Key + "exitCode", code);
            SessionState.SetString(Key + "phase", "exiting");
            SetDeadline(15);
            try { Directory.CreateDirectory("Logs"); File.AppendAllText(Report, (code == 0 ? "PASS " : "FAIL ") + message + "\n"); }
            catch (Exception error) { Debug.LogWarning("Could not write combat/stamp report: " + error.Message); }
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
            else Exit();
        }
        private static void Exit()
        {
            int code = SessionState.GetInt(Key + "exitCode", 1);
            string error = SessionState.GetString(Key + "error", "");
            if (code == 0 && error.Length > 0)
            {
                code = 1;
                File.AppendAllText(Report, "FAIL Play shutdown logged an error: " + error + "\n");
            }
            SessionState.SetBool(Key + "active", false);
            if (SessionState.GetBool(Key + "batch", true)) EditorApplication.Exit(code);
            else if (code == 0) Debug.Log("Combat/stamp Play checks passed. " + Path.GetFullPath(Report));
            else Debug.LogError("Combat/stamp Play checks failed. " + Path.GetFullPath(Report));
        }
    }
}
