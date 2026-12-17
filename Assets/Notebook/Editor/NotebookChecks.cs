using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MapGame.Drawing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.Notebook.Editor
{
    // Tests saved scene wiring and real drawing sources without saving scene changes.
    public static class NotebookChecks
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();

        [MenuItem("Tools/Notebook/Run integration checks")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play mode before running notebook checks.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] original = EditorSceneManager.GetSceneManagerSetup();
            passed.Clear();
            failed.Clear();
            try
            {
                Check("portrait canvas corners undo PNG and map-only migration", CheckCanvas);
                Check("page metadata navigation restore corruption and failed writes", CheckDocument);
                Check("saved notebook UI references and persistent callbacks", CheckSceneBindings);
                Check("pointer handwriting independent pages reopen and map blocking", CheckNotebook);
                Check("unsaved handwriting survives failed save and managed owner reload", CheckUnsavedReload);
                string report = Path.GetFullPath("Logs/notebook-integration-result.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(report));
                File.WriteAllLines(report, passed.Select(value => "PASS " + value).Concat(failed.Select(value => "FAIL " + value)));
                if (failed.Count > 0) throw new InvalidOperationException(failed.Count + " notebook checks failed. " + report);
                Debug.Log(passed.Count + " notebook checks passed. Report: " + report);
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

        private static string NewFolder(string name)
        {
            string path = Path.GetFullPath("Temp/NotebookChecks/" + name + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void CheckCanvas()
        {
            bool invalid = false;
            try { using (new MapDrawingCanvas(0, 1408)) { } }
            catch (ArgumentOutOfRangeException) { invalid = true; }
            Require(invalid, "Zero-width canvas was accepted.");
            invalid = false;
            try { using (new MapDrawingCanvas(int.MaxValue, 2)) { } }
            catch (ArgumentOutOfRangeException) { invalid = true; }
            Require(invalid, "Overflowing canvas dimensions were accepted.");

            string folder = NewFolder("canvas");
            string file = Path.Combine(folder, "portrait.png");
            Color32 ink = new Color32(44, 77, 125, 255);
            Vector2[] corners = { Vector2.zero, new Vector2(1023, 0), new Vector2(0, 1407), new Vector2(1023, 1407) };
            using (var canvas = new MapDrawingCanvas(1024, 1408))
            using (var restored = new MapDrawingCanvas(1024, 1408))
            {
                Require(canvas.PixelWidth == 1024 && canvas.PixelHeight == 1408, "Portrait canvas dimensions changed.");
                foreach (Vector2 point in corners) Stroke(canvas, point, ink);
                Require(canvas.Undo() && canvas.Texture.GetPixel(1023, 1407).a == 0, "Portrait edge stroke could not be undone.");
                Stroke(canvas, corners[3], ink);
                Require(canvas.TrySave(file, out string error), error);
                Require(restored.TryLoad(file, out bool migrated, out error) && !migrated, "Portrait PNG did not reload: " + error);
                foreach (Vector2 point in corners)
                    Require(((Color32)restored.Texture.GetPixel((int)point.x, (int)point.y)).Equals(ink), "Portrait edge ink was lost at " + point);

                Texture2D square = new Texture2D(2048, 2048, TextureFormat.RGBA32, false);
                try
                {
                    square.SetPixels32(new Color32[2048 * 2048]);
                    square.SetPixel(2047, 2047, ink);
                    square.Apply(false);
                    string legacy = Path.Combine(folder, "legacy.png");
                    File.WriteAllBytes(legacy, square.EncodeToPNG());
                    Require(!restored.TryLoad(legacy, out migrated, out _) && !migrated, "A notebook accepted legacy map dimensions.");
                    Require(((Color32)restored.Texture.GetPixel(1023, 1407)).Equals(ink), "Rejected map load changed notebook ink.");
                    using (var map = new MapDrawingCanvas())
                    {
                        Require(map.PixelWidth == MapDrawingCanvas.Width && map.PixelHeight == MapDrawingCanvas.Height, "Default map dimensions changed.");
                        Require(map.TryLoad(legacy, out migrated, out error) && migrated, "Default map no longer migrates square drawings: " + error);
                        Require(((Color32)map.Texture.GetPixel(2047, 2047)).Equals(ink) && map.Texture.GetPixel(2048, 2047).a == 0,
                            "Legacy map migration lost ink or filled the new area.");
                    }
                }
                finally { Object.DestroyImmediate(square); }
            }
        }

        private static void Stroke(MapDrawingCanvas canvas, Vector2 point, Color32 ink)
        {
            canvas.BeginStroke();
            canvas.PaintAt(point, ink, 4, false);
            Require(canvas.EndStroke(), "The test stroke did not change any pixels.");
        }

        private static void CheckDocument()
        {
            string folder = NewFolder("document");
            var document = new NotebookDocument(folder);
            Require(document.TryOpen(out string error), error);
            Require(document.PageIndex == 0 && document.PageCount == 1, "A new notebook must start with one blank page.");
            Require(!document.TryPrevious(out _) && document.PageIndex == 0 && document.PageCount == 1, "Previous escaped the first page.");
            Require(document.TryNext(out error), error);
            Require(document.PageIndex == 1 && document.PageCount == 2, "Next did not append exactly one page.");
            Require(document.TryPrevious(out error) && document.TryNext(out error) && document.PageCount == 2, "Revisiting a page added another page.");
            var reopened = new NotebookDocument(folder);
            Require(reopened.TryOpen(out error) && reopened.PageIndex == 1 && reopened.PageCount == 2, "Notebook page position was not restored.");

            string state = Path.Combine(folder, "notebook-state.txt");
            byte[] before = File.ReadAllBytes(state);
            using (FileStream locked = File.Open(state, FileMode.Open, FileAccess.Read, FileShare.Read))
                Require(!reopened.TryNext(out _), "A locked metadata file was replaced.");
            Require(reopened.PageIndex == 1 && reopened.PageCount == 2 && File.ReadAllBytes(state).SequenceEqual(before),
                "A failed page turn changed document state.");
            Require(!Directory.GetFiles(folder, "*.tmp-*").Any(), "A failed metadata write left a temporary file.");

            string corruptFolder = NewFolder("corrupt");
            string corruptState = Path.Combine(corruptFolder, "notebook-state.txt");
            File.WriteAllText(corruptState, "MapGame.Notebook/1\npages=2\ncurrent=99\n");
            before = File.ReadAllBytes(corruptState);
            var corrupt = new NotebookDocument(corruptFolder);
            Require(!corrupt.TryOpen(out error) && !string.IsNullOrWhiteSpace(error), "Malformed notebook metadata was accepted.");
            Require(File.ReadAllBytes(corruptState).SequenceEqual(before), "Malformed metadata was overwritten.");
            Require(!corrupt.TryNext(out _), "An unopened corrupt notebook changed pages.");
        }

        private static MonoBehaviour OpenScene()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            MonoBehaviour controller = Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(value => value != null && value.GetType().FullName == "MapGame.Notebook.NotebookController");
            Require(controller != null, "The saved Map scene is missing NotebookController.");
            return controller;
        }

        private static void CheckSceneBindings()
        {
            MonoBehaviour controller = OpenScene();
            foreach (string name in new[] { "root", "writingSurface", "pageImage", "pageLabel", "toolLabel", "statusLabel", "previousButton", "nextButton", "openButton", "mapPainter" })
                Require(Get<Object>(controller, name) != null, "Missing notebook scene binding: " + name);
            GameObject root = Get<GameObject>(controller, "root");
            Require(!root.activeSelf, "The notebook must begin closed in the saved scene.");
            RawImage image = Get<RawImage>(controller, "pageImage");
            RectTransform surface = Get<RectTransform>(controller, "writingSurface");
            Require(image.rectTransform == surface && image.raycastTarget, "Handwriting surface and visible page must share a raycast target.");
            MonoBehaviour input = surface.GetComponents<MonoBehaviour>().FirstOrDefault(value => value.GetType().FullName == "MapGame.Notebook.NotebookPageInput");
            Require(input != null && Get<Object>(input, "controller") == controller, "The notebook page input is not connected to its controller.");
            RequireCallback(Get<Button>(controller, "openButton"), controller, "Open");
            RequireCallback(Get<Button>(controller, "previousButton"), controller, "PreviousPage");
            RequireCallback(Get<Button>(controller, "nextButton"), controller, "NextPage");
            foreach (string method in new[] { "Close", "SelectPen", "SelectEraser", "Undo", "IncreasePenSize", "DecreasePenSize" })
                RequireCallback(FindButton(root, controller, method), controller, method);
            Button[] colors = root.GetComponentsInChildren<Button>(true).Where(button => HasCallback(button, controller, "SelectColor")).ToArray();
            Require(colors.Length > 0, "Notebook ink colors have no scene callbacks.");
            foreach (Button color in colors) RequireCallback(color, controller, "SelectColor", true);
        }

        private static void CheckNotebook()
        {
            MonoBehaviour controller = OpenScene();
            string folder = NewFolder("scene");
            Set(controller, "storageDirectory", folder);
            GameObject root = Get<GameObject>(controller, "root");
            MapPainter painter = Get<MapPainter>(controller, "mapPainter");
            foreach (Button button in root.GetComponentsInChildren<Button>(true)) EnableInEditor(button.onClick);
            Button open = Get<Button>(controller, "openButton");
            EnableInEditor(open.onClick);
            open.onClick.Invoke();
            try
            {
                Require(Property<bool>(controller, "IsOpen") && root.activeSelf && Property<bool>(painter, "InputBlocked"), "Opening the notebook did not block map input.");
                Require(Property<int>(controller, "PageIndex") == 0 && Property<int>(controller, "PageCount") == 1, "Notebook did not open its first page.");
                Require(!Get<Button>(controller, "previousButton").interactable, "Previous must be disabled on the first page.");
                Canvas.ForceUpdateCanvases();
                RectTransform surface = Get<RectTransform>(controller, "writingSurface");
                PointerEventData first = Pointer(surface, 0.25f, 0.25f);
                PointerEventData second = Pointer(surface, 0.75f, 0.75f);
                Color32 red = new Color32(211, 58, 56, 255), blue = new Color32(48, 97, 190, 255);
                Invoke(controller, "SelectColor", "#D33A38");
                Write(controller, first);
                Require(Pixel(controller, 256, 352).Equals(red), "Pointer input did not write on page one.");
                FindButton(root, controller, "Undo").onClick.Invoke();
                Require(Pixel(controller, 256, 352).a == 0, "Undo did not clear the notebook stroke.");
                Invoke(controller, "BeginStroke", first);
                Set(controller, "saveAt", -1f);
                Invoke(controller, "Update");
                Require(Get<bool>(controller, "savePending"), "Notebook autosave encoded a PNG during active writing.");
                Invoke(controller, "EndStroke", first);
                Get<Button>(controller, "nextButton").onClick.Invoke();
                Require(Property<int>(controller, "PageIndex") == 1 && Property<int>(controller, "PageCount") == 2, "Next did not open a new page.");
                Require(Pixel(controller, 256, 352).a == 0 && Pixel(controller, 768, 1056).a == 0, "New notebook page was not blank.");
                Invoke(controller, "SelectColor", "#3061BE");
                Write(controller, second);
                Get<Button>(controller, "previousButton").onClick.Invoke();
                Require(Pixel(controller, 256, 352).Equals(red) && Pixel(controller, 768, 1056).a == 0, "Second-page handwriting leaked onto the first page.");
                Get<Button>(controller, "nextButton").onClick.Invoke();
                Require(Pixel(controller, 768, 1056).Equals(blue) && Pixel(controller, 256, 352).a == 0, "First-page handwriting leaked onto the second page.");
                FindButton(root, controller, "Close").onClick.Invoke();
                Require(!Property<bool>(controller, "IsOpen") && !root.activeSelf && !Property<bool>(painter, "InputBlocked"), "Closing the notebook did not restore map input.");

                var document = new NotebookDocument(folder);
                Require(document.TryOpen(out string error) && document.PageIndex == 1 && document.PageCount == 2, "Close did not persist the current page: " + error);
                Get<MapDrawingCanvas>(controller, "canvas")?.Dispose();
                Set(controller, "canvas", null);
                Set(controller, "document", null);
                open.onClick.Invoke();
                Require(Property<int>(controller, "PageIndex") == 1 && Pixel(controller, 768, 1056).Equals(blue), "A fresh notebook owner did not restore saved handwriting.");

                Texture2D invalid = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try { File.WriteAllBytes(document.GetPagePath(2), invalid.EncodeToPNG()); }
                finally { Object.DestroyImmediate(invalid); }
                Get<Button>(controller, "nextButton").onClick.Invoke();
                Require(Property<int>(controller, "PageIndex") == 1 && Property<int>(controller, "PageCount") == 2
                    && Pixel(controller, 768, 1056).Equals(blue), "Rejected page dimensions changed the current page or ink.");
            }
            finally { Invoke(controller, "Close"); }
        }

        private static void CheckUnsavedReload()
        {
            MonoBehaviour controller = OpenScene();
            string folder = NewFolder("unsaved-reload");
            Set(controller, "storageDirectory", folder);
            Color32 red = new Color32(211, 58, 56, 255), blue = new Color32(48, 97, 190, 255);
            try
            {
                Invoke(controller, "Open");
                Canvas.ForceUpdateCanvases();
                RectTransform surface = Get<RectTransform>(controller, "writingSurface");
                PointerEventData first = Pointer(surface, 0.25f, 0.25f);
                PointerEventData second = Pointer(surface, 0.75f, 0.75f);
                Invoke(controller, "SelectColor", "#D33A38");
                Write(controller, first);
                Invoke(controller, "Close");
                Require(!Property<bool>(controller, "IsOpen") && !Get<bool>(controller, "savePending"), "The initial notebook stroke did not save.");
                var document = new NotebookDocument(folder);
                Require(document.TryOpen(out string error), error);
                string page = document.CurrentPagePath;
                Require(File.Exists(page), "The first notebook PNG is missing.");
                Invoke(controller, "Open");

                using (FileStream locked = File.Open(page, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Invoke(controller, "SelectColor", "#3061BE");
                    Write(controller, second);
                    Invoke(controller, "Close");
                    Require(Property<bool>(controller, "IsOpen") && Get<bool>(controller, "savePending"), "A failed save closed the notebook or cleared its dirty state.");
                    Texture2D survivingTexture = Get<Texture2D>(controller, "ownedTexture");
                    Require(survivingTexture != null && Pixel(controller, 768, 1056).Equals(blue), "The unsaved stroke was lost before reload.");

                    // Unity retains native Texture2D references while non-serializable
                    // managed owners disappear. Do not dispose the surviving texture.
                    Set(controller, "canvas", null);
                    Set(controller, "document", null);
                    Invoke(controller, "Open");
                    Require(Get<MapDrawingCanvas>(controller, "canvas") != null
                        && Get<Texture2D>(controller, "ownedTexture") == survivingTexture,
                        "Reload replaced or destroyed the native texture containing unsaved ink.");
                    Require(Pixel(controller, 256, 352).Equals(red) && Pixel(controller, 768, 1056).Equals(blue)
                        && Get<bool>(controller, "savePending"), "Reload restored the older PNG instead of the unsaved drawing.");
                    Require(Property<bool>(Get<MapPainter>(controller, "mapPainter"), "InputBlocked"), "A failed close released map input.");
                    Invoke(controller, "OnDisable");
                    Set(controller, "canvas", null);
                    Set(controller, "document", null);
                    Require(!Property<bool>(controller, "IsOpen") && Get<bool>(controller, "savePending"),
                        "Disable did not retain unsaved ink for a closed-book retry.");
                }

                Require((bool)Invoke(controller, "SavePage"), "The closed notebook did not retry after its PNG was unlocked.");
                Require(!Property<bool>(controller, "IsOpen"), "Retrying save unexpectedly opened the notebook.");
                Invoke(controller, "Close");
                Require(!Property<bool>(controller, "IsOpen") && !Get<bool>(controller, "savePending"), "The notebook could not save after its PNG was unlocked.");
                using (var restored = new MapDrawingCanvas(1024, 1408))
                {
                    Require(restored.TryLoad(page, out bool migrated, out error) && !migrated, "Recovered ink could not be saved: " + error);
                    Require(((Color32)restored.Texture.GetPixel(256, 352)).Equals(red)
                        && ((Color32)restored.Texture.GetPixel(768, 1056)).Equals(blue), "Retrying save did not persist the recovered stroke.");
                }
            }
            finally { Invoke(controller, "Close"); }
        }

        private static void Write(object controller, PointerEventData pointer)
        {
            Invoke(controller, "BeginStroke", pointer);
            Invoke(controller, "ContinueStroke", pointer);
            Invoke(controller, "EndStroke", pointer);
        }

        private static Color32 Pixel(object controller, int x, int y) => Get<MapDrawingCanvas>(controller, "canvas").Texture.GetPixel(x, y);

        private static PointerEventData Pointer(RectTransform rect, float u, float v)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 local = new Vector2(rect.rect.xMin + rect.rect.width * u, rect.rect.yMin + rect.rect.height * v);
            return new PointerEventData(Object.FindFirstObjectByType<EventSystem>())
            {
                pointerId = 73,
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(local))
            };
        }

        private static Button FindButton(GameObject root, Object target, string method)
        {
            Button button = root.GetComponentsInChildren<Button>(true).FirstOrDefault(value => HasCallback(value, target, method));
            Require(button != null, "Missing notebook button for " + method);
            return button;
        }

        private static bool HasCallback(Button button, Object target, string method)
        {
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                if (button.onClick.GetPersistentTarget(i) == target && button.onClick.GetPersistentMethodName(i) == method) return true;
            return false;
        }

        private static void RequireCallback(Button button, Object target, string method, bool stringArgument = false)
        {
            Require(button != null, "Missing notebook button for " + method);
            Type[] parameters = stringArgument ? new[] { typeof(string) } : Type.EmptyTypes;
            MethodInfo callback = target.GetType().GetMethod(method, Members, null, parameters, null);
            Require(callback != null && callback.ReturnType == typeof(void), method + " has an incompatible callback signature.");
            SerializedProperty calls = new SerializedObject(button).FindProperty("m_OnClick.m_PersistentCalls.m_Calls");
            int matches = 0;
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                if (button.onClick.GetPersistentTarget(i) == target && button.onClick.GetPersistentMethodName(i) == method)
                {
                    Require(button.onClick.GetPersistentListenerState(i) != UnityEventCallState.Off, button.name + " has a disabled callback.");
                    SerializedProperty call = calls.GetArrayElementAtIndex(i);
                    var mode = (PersistentListenerMode)call.FindPropertyRelative("m_Mode").enumValueIndex;
                    // ButtonClickedEvent has no dynamic arguments, so EventDefined
                    // and the explicit Void mode both invoke parameterless methods.
                    Require(stringArgument ? mode == PersistentListenerMode.String
                        : mode == PersistentListenerMode.Void || mode == PersistentListenerMode.EventDefined,
                        button.name + " has an incorrect callback argument mode.");
                    if (stringArgument)
                        Require(ColorUtility.TryParseHtmlString(call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue, out _),
                            button.name + " must pass a valid ink color.");
                    matches++;
                }
            Require(matches == 1, button.name + " must call " + method + " exactly once.");
        }

        private static void EnableInEditor(UnityEventBase callback)
        {
            for (int i = 0; i < callback.GetPersistentEventCount(); i++)
                if (callback.GetPersistentListenerState(i) == UnityEventCallState.RuntimeOnly)
                    callback.SetPersistentListenerState(i, UnityEventCallState.EditorAndRuntime);
        }

        private static T Get<T>(object target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, Members);
            Require(field != null, "Missing field " + target.GetType().Name + "." + name);
            return (T)field.GetValue(target);
        }

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Members).SetValue(target, value);
        private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name, Members).GetValue(target);
        private static object Invoke(object target, string method, params object[] args) => target.GetType().GetMethod(method, Members).Invoke(target, args);
        private static void Require(bool condition, string error) { if (!condition) throw new InvalidOperationException(error); }
    }
}
