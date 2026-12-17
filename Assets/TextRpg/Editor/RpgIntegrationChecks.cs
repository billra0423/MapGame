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
using MapGame.Drawing;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    // Run from the menu or Unity -batchmode -executeMethod
    // MapGame.TextRpg.Editor.RpgIntegrationChecks.RunBatch.
    // Opens the saved scene without saving any of the simulated game state.
    public static class RpgIntegrationChecks
    {
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();
        private const BindingFlags PrivateFields = BindingFlags.Instance | BindingFlags.NonPublic;

        [MenuItem("Tools/Text RPG/Run integration checks")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play mode before running integration checks.");
            // Avoid discarding a designer's unsaved work when using the menu.
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] originalScenes = EditorSceneManager.GetSceneManagerSetup();
            passed.Clear();
            failed.Clear();
            try
            {
                Check("item selection and use through scene buttons", ItemLinkChecks.Run);
                Check("serialized event content across all 150 cells", ValidateContent);
                Check("hidden tag experiments and weak versus strong fire", ValidateTagExperiments);
                Check("saved scene references and persistent button callbacks", ValidateScene);
                Check("choice and inventory pagination through scene buttons", ValidatePagination);
                Check("controller startup and navigation configuration", ValidateControllerLifecycle);
                Check("movement event reward and revisit integration", ValidateTravel);
                Check("drawing interpolation stroke gaps and undo limit", ValidateDrawingStrokes);
                Check("drawing strokes undo PNG roundtrip and migration", ValidateDrawingPersistence);
                Check("drawing pause disable reload and pointer safety", ValidateDrawingLifecycle);

                string report = Path.GetFullPath("Logs/text-rpg-integration-result.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(report));
                File.WriteAllLines(report, passed.Select(s => "PASS " + s).Concat(failed.Select(s => "FAIL " + s)));
                if (failed.Count > 0) throw new InvalidOperationException(failed.Count + " integration checks failed. " + report);
                Debug.Log(passed.Count + " integration checks passed. Report: " + report);
            }
            finally
            {
                // Discard simulated inventory/UI state and restore the designer's scene tabs.
                // A fresh batch process (or an untitled scene) has no restorable active scene.
                if (originalScenes.Any(scene => scene.isLoaded && scene.isActive && !string.IsNullOrEmpty(scene.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(originalScenes);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        private static void Check(string name, Action action)
        {
            try { action(); passed.Add(name); Debug.Log("PASS " + name); }
            catch (Exception ex) { failed.Add(name + ": " + ex); Debug.LogError("FAIL " + name + ": " + ex); }
        }

        private static void Require(bool value, string error)
        {
            if (!value) throw new InvalidOperationException(error);
        }

        private static T Load<T>(string name) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>("Assets/TextRpg/Examples/" + name);
            Require(asset != null, "Missing serialized asset " + name);
            return asset;
        }

        private static void ValidateContent()
        {
            RpgEventMap map = Load<RpgEventMap>("Example Event Map.asset");
            Require(map.IsValid(out string reason), reason);
            Require(map.defaultEvents != null && map.defaultEvents.Count >= 17,
                "The example map must include at least seventeen varied default events.");
            var events = new HashSet<RpgEvent>();
            for (int r = 1; r <= RpgEventMap.Rows; r++)
                for (int c = 0; c < RpgEventMap.Columns; c++)
                {
                    RpgEvent encounter = map.GetEvent(c, r);
                    Require(encounter != null, "Missing event at " + c + "," + r);
                    Require(encounter.IsValid(out reason), encounter.name + ": " + reason);
                    events.Add(encounter);
                }
            Require(events.Count >= 23, "The example map must use more than twenty-two different events.");
            var defaults = new HashSet<RpgEvent>();
            for (int r = 1; r <= RpgEventMap.Rows; r++)
                for (int c = 0; c < RpgEventMap.Columns; c++)
                    if (!map.overrides.Any(cell => cell.column == c && cell.row == r)) defaults.Add(map.GetEvent(c, r));
            Require(defaults.Count >= 16, "Default cells are still dominated by a single event.");
            foreach (string guid in AssetDatabase.FindAssets("t:RpgItem", new[] { "Assets/TextRpg/Examples" }))
            {
                var item = AssetDatabase.LoadAssetAtPath<RpgItem>(AssetDatabase.GUIDToAssetPath(guid));
                Require(item.IsValid(out reason), item.name + ": " + reason);
            }
            Debug.Log("Validated 150 mapped cells using " + events.Count + " different event assets.");
        }

        private static void ValidateTagExperiments()
        {
            var torch = Load<RpgItem>("Torch.asset");
            var cooking = Load<RpgEvent>("Hunter Supper.asset");
            var thicket = Load<RpgEvent>("Damp Thicket.asset");
            Require(torch.GetTagLevel("Fire") == 1 && torch.GetTagLevel("Light") >= 1,
                "The starting torch must have a small hidden fire and light capability.");
            foreach (RpgEvent encounter in new[] { cooking, thicket })
            {
                var map = ScriptableObject.CreateInstance<RpgEventMap>();
                try
                {
                    map.defaultEvent = encounter;
                    var player = new RpgPlayerState();
                    player.AddItem(torch, 1);
                    var session = new RpgEventSession(player);
                    Require(session.TryEnter(map, 0, 1, out string reason), reason);
                    Require(session.CanUseItem(torch, out reason), "The attempt was predicted and disabled: " + reason);
                    Require(session.TryUseItem(torch, out reason), reason);
                    if (encounter == cooking)
                        Require(session.LastItemAttemptAdvanced && session.IsSpecialInteraction, "A small flame must be enough for cooking.");
                    else
                    {
                        Require(!session.LastItemAttemptAdvanced && !session.IsSpecialInteraction && !session.HasPendingChoice,
                            "A weak flame must report failure and resolve the thicket.");
                        Require(!string.IsNullOrWhiteSpace(session.LastItemAttemptNarrative)
                            && session.LastNarrative.Contains(session.LastItemAttemptNarrative), "The failed experiment has no situational narrative.");
                        Require(!session.CanChoose(0, out reason) && !session.CanUseItem(torch, out _),
                            "A failed experiment allowed an ordinary choice or retry after completion.");
                    }
                    Require(player.CountItem(torch) == (encounter == cooking ? 1 : 0),
                        "Successful use preserves a nonconsumable tool, but a failed experiment spends it.");
                }
                finally { Object.DestroyImmediate(map); }
            }
        }

        private static void ValidateScene()
        {
            var enabledScenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            Require(enabledScenes.Length > 0, "No scene is enabled for a player build.");
            Require(enabledScenes[0].path == "Assets/Scenes/Map.unity", "The player must start in the Map scene.");
            foreach (var scene in enabledScenes)
                Require(AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path) != null, "Missing enabled build scene " + scene.path);
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            var panel = Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);
            var painter = Object.FindFirstObjectByType<MapPainter>(FindObjectsInactive.Include);
            Require(controller != null && panel != null && painter != null, "Missing game controllers in saved scene.");
            RequireObjectFields(controller, "eventMap");
            RequireObjectFields(panel, "controller", "panel", "heading", "narrative", "choiceContext", "message", "playerSummary",
                "choiceButtons", "choiceLabels", "nextPageButton", "nextPageLabel", "continueButton", "bagButtons", "bagLabels", "bagIcons",
                "bagPageButton", "bagPageLabel", "itemSlot", "itemSlotLabel", "itemUseHint", "useItemButton", "selectedItemIcon");
            RequireObjectFields(painter, "mapViewport", "mapBoard", "drawingImage", "gridOverlay", "markerTemplate", "rpgController",
                "playerMarker", "playerCoordinate", "neighbourHighlights", "toolStatus", "selectedColorPreview");
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go) == 0, "Missing script on " + go.name);

            foreach (var button in Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                {
                    Object target = button.onClick.GetPersistentTarget(i);
                    string method = button.onClick.GetPersistentMethodName(i);
                    Require(target != null && !string.IsNullOrEmpty(method), "Broken callback on " + button.name);
                    Require(target.GetType().GetMethods().Any(m => m.Name == method), "Missing method " + method + " on " + button.name);
                }
            var board = Get<RectTransform>(painter, "mapBoard");
            Require(Mathf.Approximately(board.rect.width / 15, board.rect.height / 10), "Map cells are not square.");
            Require(Get<RectTransform[]>(painter, "neighbourHighlights").Length == 8, "Eight neighbour highlights are required.");
            Require(Get<Button[]>(panel, "bagButtons").Length == 8, "Eight bag slots are required.");
        }

        private static void RequireObjectFields(Object owner, params string[] names)
        {
            var serialized = new SerializedObject(owner);
            foreach (string name in names)
            {
                SerializedProperty field = serialized.FindProperty(name);
                Require(field != null, "Missing field " + owner.name + "." + name);
                if (field.isArray)
                {
                    Require(field.arraySize > 0, "Empty array " + owner.name + "." + name);
                    for (int i = 0; i < field.arraySize; i++)
                        Require(field.GetArrayElementAtIndex(i).objectReferenceValue != null, "Missing array reference " + name + "[" + i + "]");
                }
                else Require(field.objectReferenceValue != null, "Missing scene reference " + owner.name + "." + name);
            }
        }

        private static void ValidatePagination()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var controller = Object.FindFirstObjectByType<RpgEventController>();
            var panel = Object.FindFirstObjectByType<RpgEventPanel>();
            Require(controller != null && panel != null, "Missing scene UI for pagination checks.");
            ItemLinkChecks.EnableSceneCallbacks(controller);
            var temporaryAssets = new List<Object>();
            try
            {
                var encounter = ScriptableObject.CreateInstance<RpgEvent>();
                temporaryAssets.Add(encounter);
                encounter.choices.Clear();
                for (int i = 0; i < 7; i++)
                    encounter.choices.Add(new EventChoice
                    {
                        label = "Choice " + i,
                        success = new EventOutcome { narrative = "Outcome " + i }
                    });
                var map = ScriptableObject.CreateInstance<RpgEventMap>();
                temporaryAssets.Add(map);
                map.defaultEvent = encounter;
                var player = new RpgPlayerState();
                var items = new List<RpgItem>();
                for (int i = 0; i < 9; i++)
                {
                    var item = ScriptableObject.CreateInstance<RpgItem>();
                    temporaryAssets.Add(item);
                    item.displayName = "Pagination item " + i;
                    item.tags.Add(new ItemTagLevel { tag = "Page" + i, level = 1 });
                    items.Add(item);
                    player.AddItem(item, 1);
                }
                encounter.itemInteractions.Add(new ItemInteraction { requiredTag = "Page8", item = items[8] });
                ResetController(controller, map, player);
                Require(controller.EnterCell(0, 1), controller.LastError);
                Button[] buttons = Get<Button[]>(panel, "choiceButtons");
                Text[] labels = Get<Text[]>(panel, "choiceLabels");
                Button nextChoice = Get<Button>(panel, "nextPageButton");
                nextChoice.onClick.Invoke();
                nextChoice.onClick.Invoke();
                Require(labels[0].text == "Choice 6" && buttons[0].gameObject.activeSelf
                    && !buttons[1].gameObject.activeSelf && !buttons[2].gameObject.activeSelf,
                    "The last choice page must expose only choice 6.");
                buttons[0].onClick.Invoke();
                Require(!controller.Session.HasPendingChoice && controller.Narrative == "Outcome 6",
                    "A paged choice button must submit its absolute choice index.");

                ResetController(controller, map, player);
                Require(controller.EnterCell(0, 1), controller.LastError);
                Button bagNext = Get<Button>(panel, "bagPageButton");
                Require(bagNext.gameObject.activeSelf, "Nine item types must enable a second bag page.");
                bagNext.onClick.Invoke();
                Button[] bagButtons = Get<Button[]>(panel, "bagButtons");
                Require(Get<Text[]>(panel, "bagLabels")[0].text.Contains(items[8].displayName),
                    "The second bag page must display item 8.");
                bagButtons[0].onClick.Invoke();
                Button use = Get<Button>(panel, "useItemButton");
                Require(use.interactable, "The paged item must be selected for the special interaction.");
                use.onClick.Invoke();
                Require(controller.Session.IsSpecialInteraction && player.CountItem(items[8]) == 0,
                    "Using the paged consumable must consume the selected item.");
                Require(Get<int>(panel, "bagPage") == 0 && !bagNext.gameObject.activeSelf,
                    "Removing the final second-page stack must return the bag to its first page.");
                Require(bagButtons.All(button => button.interactable),
                    "Owned bag items must remain selectable during a special interaction.");
                bagButtons[0].onClick.Invoke();
                Require(use.interactable, "A different owned item could not be tried during a special interaction.");
                use.onClick.Invoke();
                Require(!controller.Session.HasPendingChoice && !controller.Session.LastItemAttemptAdvanced
                    && player.CountItem(items[0]) == 0,
                    "An unsuitable experiment must consume the selected item and complete the special encounter.");
                panel.CloseResult();
                Require(!Get<GameObject>(panel, "panel").activeSelf, "The continue button must close a resolved result.");
            }
            finally
            {
                // Never leave a scene holding destroyed synthetic content if a check fails.
                EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
                foreach (Object asset in temporaryAssets) Object.DestroyImmediate(asset);
            }
        }

        private static void ResetController(RpgEventController controller, RpgEventMap map, RpgPlayerState player)
        {
            Set(controller, "eventMap", map);
            Set(controller, "player", player);
            Set(controller, "session", null);
            Set(controller, "travel", null);
        }

        private static void ValidateControllerLifecycle()
        {
            var holder = new GameObject("Temporary controller lifecycle check");
            holder.SetActive(false);
            var encounter = ScriptableObject.CreateInstance<RpgEvent>();
            var map = ScriptableObject.CreateInstance<RpgEventMap>();
            map.defaultEvent = encounter;
            try
            {
                var controller = holder.AddComponent<RpgEventController>();
                controller.PersistencePath = Path.GetFullPath("Temp/TextRpgControllerLifecycle/" + Guid.NewGuid().ToString("N") + ".json");
                Set(controller, "eventMap", map);
                int positionNotifications = 0;
                Get<UnityEvent>(controller, "onPositionChanged").AddListener(() => positionNotifications++);
                Invoke(controller, "Start");
                Require(controller.Session.HasPendingChoice && positionNotifications == 1,
                    "Opening the starting event must notify its initial position exactly once.");
                Require(controller.IsNeighbour(1, 2), "Diagonal movement must use its initial enabled setting.");
                Set(controller, "allowDiagonal", false);
                Require(!controller.IsNeighbour(1, 2) && controller.IsNeighbour(1, 1),
                    "Changing diagonal movement must immediately update the existing travel rules.");

                Set(controller, "column", -1);
                Set(controller, "session", null);
                Set(controller, "travel", null);
                Require(!controller.IsNeighbour(0, 1), "An invalid starting position must not expose neighbours.");
                Require(!controller.MoveToCell(0, 1) && !string.IsNullOrEmpty(controller.LastError),
                    "An invalid starting position must reject movement with an error instead of throwing.");
            }
            finally
            {
                Object.DestroyImmediate(holder);
                Object.DestroyImmediate(map);
                Object.DestroyImmediate(encounter);
            }
        }

        private static void ValidateTravel()
        {
            RpgEventMap map = Load<RpgEventMap>("Example Event Map.asset");
            RpgItem bandage = Load<RpgItem>("Bandage.asset");
            RpgItem herb = Load<RpgItem>("Healing Herb.asset");
            var player = new RpgPlayerState();
            player.AddItem(bandage, 2);
            var session = new RpgEventSession(player);
            var travel = new RpgMapTravel(session, map, 0, 1, true);
            Require(session.TryEnter(map, 0, 1, out string reason), reason);
            Require(!travel.TryMoveTo(1, 2, out _), "Movement escaped unresolved A1.");
            Require(travel.Column == 0 && travel.Row == 1, "Rejected move changed position.");
            Require(session.TryChoose(0, out reason), reason);
            Require(player.CountItem(herb) == 2, "A1 herb reward was not linked to the bag item asset.");
            Require(!session.TryChoose(0, out _), "Repeated submit granted a second result.");
            Require(player.CountItem(herb) == 2, "Repeated submit changed inventory.");
            Require(travel.TryMoveTo(1, 2, out reason), reason);
            Require(session.ActiveEvent == map.GetEvent(1, 2), "B2 did not open its override event.");
            Require(session.TryUseItem(bandage, out reason), reason);
            Require(player.CountItem(bandage) == 1 && session.IsSpecialInteraction, "Bandage cost/branch mismatch.");
            Require(!travel.TryMoveTo(2, 3, out _), "Movement escaped unresolved item interaction.");
            Require(session.TryChoose(0, out reason), reason);
            int herbAfter = player.CountItem(herb);
            int hpAfter = player.Health;
            Require(!session.TryChoose(0, out _), "Item outcome applied twice.");
            Require(travel.TryMoveTo(0, 1, out reason), reason);
            Require(!session.HasPendingChoice && player.CountItem(herb) == herbAfter && player.Health == hpAfter, "A1 revisit reapplied rewards.");
            Require(travel.TryMoveTo(1, 2, out reason), reason);
            Require(!session.HasPendingChoice && player.CountItem(bandage) == 1, "B2 revisit reopened item interaction.");
            Require(!travel.TryMoveTo(14, 10, out _), "Distant move was accepted.");
        }

        private static void ValidateDrawingStrokes()
        {
            using (var canvas = new MapDrawingCanvas())
            {
                canvas.BeginStroke();
                canvas.PaintAt(new Vector2(50, 50), Color.black, 2, false);
                canvas.PaintAt(new Vector2(90, 50), Color.black, 2, false);
                canvas.EndStroke();
                Require(canvas.Texture.GetPixel(70, 50).a == 1, "Continuous drag left a gap between pointer samples.");
                Require(canvas.Undo() && canvas.Texture.GetPixel(70, 50).a == 0, "Undo did not restore an interpolated stroke.");
                canvas.BeginStroke();
                canvas.PaintAt(new Vector2(50, 80), Color.black, 2, false);
                canvas.BreakStroke();
                canvas.PaintAt(new Vector2(90, 80), Color.black, 2, false);
                canvas.EndStroke();
                Require(canvas.Texture.GetPixel(70, 80).a == 0, "Leaving and re-entering the board drew a connecting line.");
                Require(canvas.Undo(), "Disconnected stroke could not be undone as one action.");
                for (int i = 0; i < 31; i++)
                {
                    canvas.BeginStroke();
                    canvas.PaintAt(new Vector2(200 + i * 10, 120), Color.black, 2, false);
                    canvas.EndStroke();
                }
                for (int i = 0; i < 30; i++) Require(canvas.Undo(), "Undo history was trimmed before 30 steps.");
                Require(!canvas.Undo(), "Undo history exceeded 30 steps.");
                Require(canvas.Texture.GetPixel(200, 120).a == 1 && canvas.Texture.GetPixel(210, 120).a == 0,
                    "Undo trimmed the newest stroke rather than the oldest.");
            }
        }

        private static void ValidateDrawingPersistence()
        {
            string folder = Path.GetFullPath("Temp/TextRpgDrawingChecks");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "roundtrip-" + Guid.NewGuid().ToString("N") + ".png");
            Color32 ink = new Color32(12, 92, 173, 255);
            Vector2[] samples = { Vector2.zero, new Vector2(3071, 0), new Vector2(0, 2047), new Vector2(3071, 2047), new Vector2(1536, 1024) };
            using (var canvas = new MapDrawingCanvas())
            using (var restored = new MapDrawingCanvas())
            {
                foreach (Vector2 sample in samples)
                {
                    canvas.BeginStroke();
                    canvas.PaintAt(sample, ink, 2, false);
                    Require(canvas.EndStroke(), "A new brush stroke was not recorded.");
                }
                canvas.BeginStroke();
                canvas.PaintAt(samples[4], ink, 2, false);
                Require(!canvas.EndStroke(), "Painting an unchanged pixel created undo history.");
                Require(canvas.Undo(), "Brush stroke could not be undone.");
                Require(canvas.Texture.GetPixel(1536, 1024).a == 0, "No-op stroke consumed the previous undo step.");
                canvas.BeginStroke();
                canvas.PaintAt(samples[4], ink, 2, false);
                canvas.EndStroke();
                canvas.BeginStroke();
                canvas.PaintAt(samples[4], ink, 2, true);
                canvas.EndStroke();
                Require(canvas.Texture.GetPixel(1536, 1024).a == 0, "Eraser did not clear ink.");
                Require(canvas.Undo(), "Eraser stroke could not be undone.");
                Require(canvas.TrySave(file, out string error), error);
                Require(canvas.TrySave(file, out error), "Existing PNG could not be replaced: " + error);
                Require(!Directory.GetFiles(folder, Path.GetFileName(file) + ".tmp-*").Any(), "Successful save left a temporary PNG.");
                Require(restored.TryLoad(file, out bool migrated, out error), error);
                Require(!migrated && restored.Texture.width == 3072 && restored.Texture.height == 2048, "Reload changed map dimensions.");
                foreach (Vector2 sample in samples)
                    Require(((Color32)restored.Texture.GetPixel((int)sample.x, (int)sample.y)).Equals(ink), "Saved ink missing at " + sample);
                Require(restored.Texture.GetPixel(100, 100).a == 0, "Transparent canvas did not survive PNG roundtrip.");

                string lockedFile = Path.Combine(folder, "locked-" + Guid.NewGuid().ToString("N") + ".png");
                File.Copy(file, lockedFile);
                using (FileStream locked = File.Open(lockedFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Require(!canvas.TrySave(lockedFile, out error), "Saving over a locked PNG unexpectedly succeeded.");
                Require(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(lockedFile)), "Failed save damaged the existing PNG.");
                Require(!Directory.GetFiles(folder, Path.GetFileName(lockedFile) + ".tmp-*").Any(), "Failed save left a temporary PNG.");

                Texture2D legacy = new Texture2D(2048, 2048, TextureFormat.RGBA32, false);
                try
                {
                    legacy.SetPixels32(new Color32[2048 * 2048]);
                    legacy.SetPixel(2047, 2047, ink);
                    legacy.Apply(false);
                    File.WriteAllBytes(file, legacy.EncodeToPNG());
                    Require(restored.TryLoad(file, out migrated, out error) && migrated, "Legacy square map did not migrate: " + error);
                    Require(((Color32)restored.Texture.GetPixel(2047, 2047)).Equals(ink), "Legacy map migration lost edge ink.");
                    Require(restored.Texture.GetPixel(2048, 2047).a == 0, "Legacy migration did not clear the added canvas area.");
                }
                finally { Object.DestroyImmediate(legacy); }

                Texture2D invalid = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    File.WriteAllBytes(file, invalid.EncodeToPNG());
                    Require(!restored.TryLoad(file, out _, out _), "Unsupported image dimensions were accepted.");
                    Require(((Color32)restored.Texture.GetPixel(2047, 2047)).Equals(ink), "Rejected load erased the current drawing.");
                }
                finally { Object.DestroyImmediate(invalid); }
            }
        }

        private static void ValidateDrawingLifecycle()
        {
            string file = Path.GetFullPath("Temp/TextRpgDrawingChecks/lifecycle-" + Guid.NewGuid().ToString("N") + ".png");
            var holder = new GameObject("Temporary drawing lifecycle check");
            holder.SetActive(false);
            var painter = holder.AddComponent<MapPainter>();
            var canvas = new MapDrawingCanvas();
            try
            {
                Set(painter, "savePath", file);
                Set(painter, "canvas", canvas);
                canvas.BeginStroke();
                canvas.PaintAt(new Vector2(10, 10), Color.black, 2, false);
                Set(painter, "dragging", true);
                painter.GetType().GetMethod("OnApplicationPause", PrivateFields).Invoke(painter, new object[] { true });
                Require(File.Exists(file) && !Get<bool>(painter, "savePending") && !Get<bool>(painter, "dragging"), "Pause did not finish and save the active stroke.");
                canvas.BeginStroke();
                canvas.PaintAt(new Vector2(20, 20), Color.black, 2, false);
                Set(painter, "dragging", true);
                Invoke(painter, "OnDisable");
                Require(!Get<bool>(painter, "savePending") && !Get<bool>(painter, "dragging"), "Disable did not flush the active stroke.");
                canvas.Dispose();
                Set(painter, "canvas", null);
                Invoke(painter, "OnEnable");
                canvas = Get<MapDrawingCanvas>(painter, "canvas");
                Require(canvas != null && canvas.Texture.GetPixel(20, 20).a == 1, "Reload did not restore saved ink.");
                float zoom = Get<float>(painter, "zoom");
                painter.OnScroll(new UnityEngine.EventSystems.PointerEventData(null) { scrollDelta = Vector2.zero });
                Require(Get<float>(painter, "zoom") == zoom, "Zero scroll changed map zoom.");
                canvas.BeginStroke();
                canvas.PaintAt(new Vector2(30, 30), Color.black, 2, false);
                Set(painter, "dragging", true);
                Set(painter, "strokeUsesMouse", false);
                Set(painter, "strokePointerId", 7);
                Set(painter, "savePending", true);
                Set(painter, "saveAt", -1f);
                Invoke(painter, "Update");
                Require(Get<bool>(painter, "dragging"), "An idle mouse ended a touch stroke.");
                Require(Get<bool>(painter, "savePending"), "Map autosave encoded a PNG during active drawing.");
                var pointer = new UnityEngine.EventSystems.PointerEventData(null)
                {
                    button = UnityEngine.EventSystems.PointerEventData.InputButton.Left,
                    pointerId = 8
                };
                painter.OnPointerUp(pointer);
                Require(Get<bool>(painter, "dragging"), "Another pointer ended the active stroke.");
                pointer.pointerId = 7;
                painter.OnPointerUp(pointer);
                Require(!Get<bool>(painter, "dragging"), "The active pointer did not finish its stroke.");
                Invoke(painter, "OnDisable");
            }
            finally
            {
                Set(painter, "savePending", false);
                Set(painter, "canvas", null);
                canvas?.Dispose();
                Object.DestroyImmediate(holder);
            }
        }

        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, PrivateFields).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, PrivateFields).SetValue(target, value);
        private static object Invoke(object target, string method) => target.GetType().GetMethod(method, PrivateFields).Invoke(target, null);
    }
}
