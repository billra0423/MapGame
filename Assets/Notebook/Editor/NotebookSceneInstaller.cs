using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.Notebook.Editor
{
    // Authors persistent scene UI once; the game never builds notebook UI at runtime.
    public static class NotebookSceneInstaller
    {
        private const string ScenePath = "Assets/Scenes/Map.unity";
        private static readonly Color Ink = new Color32(40, 53, 61, 255);
        private static readonly Color Cream = new Color32(253, 249, 237, 255);
        private static readonly Color ButtonColor = new Color32(67, 88, 101, 255);
        private static Font font;

        [MenuItem("Tools/Notebook/Install scene UI")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode before installing notebook UI.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneSetup[] originalScenes = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Canvas canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .FirstOrDefault(value => value.name == "Map UI");
                if (canvas == null) throw new InvalidOperationException("The Map UI canvas is missing.");
                Transform sidebar = canvas.transform.Find("Sidebar");
                if (sidebar == null) throw new InvalidOperationException("The map sidebar is missing.");
                font = AssetDatabase.LoadAssetAtPath<Font>("Assets/MapUI/MapKorean.ttf");
                if (font == null) font = canvas.GetComponentsInChildren<Text>(true).Select(value => value.font).FirstOrDefault(value => value != null);
                if (font == null) throw new InvalidOperationException("A UI font is required.");

                Type controllerType = Type.GetType("MapGame.Notebook.NotebookController, Assembly-CSharp");
                Type inputType = Type.GetType("MapGame.Notebook.NotebookPageInput, Assembly-CSharp");
                if (controllerType == null || inputType == null)
                    throw new InvalidOperationException("Compile NotebookController and NotebookPageInput before installing the scene UI.");

                Remove(canvas.transform, "Notebook Controller");
                Remove(canvas.transform, "Notebook Modal");
                Remove(sidebar, "Notebook Open Button");
                RectTransform holder = CreateRect("Notebook Controller", canvas.transform);
                var controller = (MonoBehaviour)holder.gameObject.AddComponent(controllerType);
                Button open = CreateOpenButton(sidebar, controller);
                RectTransform modal = CreateRect("Notebook Modal", canvas.transform);
                Stretch(modal, Vector2.zero, Vector2.one);
                var blocker = modal.gameObject.AddComponent<Image>();
                blocker.color = new Color32(13, 23, 30, 214);
                blocker.raycastTarget = true;

                RectTransform book = CreateRect("Notebook Frame", modal);
                Stretch(book, new Vector2(0.08f, 0.05f), new Vector2(0.92f, 0.95f));
                book.gameObject.AddComponent<Image>().color = new Color32(231, 226, 211, 255);
                Text title = CreateText("Notebook Title", book, "나의 도감 · 빈 공책", 24, Ink, TextAnchor.MiddleLeft);
                FixedTop(title.rectTransform, new Vector2(26, -16), new Vector2(480, 40));
                Button close = CreateButton("Notebook Close", book, "닫기", controller, "Close");
                FixedTop(close.GetComponent<RectTransform>(), new Vector2(-18, -16), new Vector2(86, 36), true);

                RectTransform pageArea = CreateRect("Notebook Page Area", book);
                Stretch(pageArea, new Vector2(0.025f, 0.11f), new Vector2(0.735f, 0.89f));
                RectTransform paper = CreateRect("Notebook Paper", pageArea);
                Stretch(paper, Vector2.zero, Vector2.one);
                paper.gameObject.AddComponent<Image>().color = Cream;
                var aspect = paper.gameObject.AddComponent<AspectRatioFitter>();
                aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                aspect.aspectRatio = 1024f / 1408f;
                RectTransform writing = CreateRect("Notebook Page", paper);
                Stretch(writing, Vector2.zero, Vector2.one);
                RawImage pageImage = writing.gameObject.AddComponent<RawImage>();
                pageImage.color = Color.white;
                pageImage.raycastTarget = true;
                var pageInput = (MonoBehaviour)writing.gameObject.AddComponent(inputType);
                Assign(pageInput, "controller", controller);

                RectTransform tools = CreateRect("Notebook Tools", book);
                Stretch(tools, new Vector2(0.765f, 0.13f), new Vector2(0.975f, 0.88f));
                Text toolLabel = CreateText("Notebook Tool Status", tools, "펜 · 굵기 4", 17, Ink, TextAnchor.UpperLeft);
                TopRow(toolLabel.rectTransform, 0, 46);
                Button pen = CreateButton("Notebook Pen", tools, "펜", controller, "SelectPen");
                TopRow(pen.GetComponent<RectTransform>(), 58, 40, 0, 0.48f);
                Button eraser = CreateButton("Notebook Eraser", tools, "지우개", controller, "SelectEraser");
                TopRow(eraser.GetComponent<RectTransform>(), 58, 40, 0.52f, 1);
                Button undo = CreateButton("Notebook Undo", tools, "실행 취소", controller, "Undo");
                TopRow(undo.GetComponent<RectTransform>(), 108, 40);
                Button smaller = CreateButton("Notebook Smaller Brush", tools, "굵기 −", controller, "DecreasePenSize");
                TopRow(smaller.GetComponent<RectTransform>(), 158, 40, 0, 0.48f);
                Button larger = CreateButton("Notebook Larger Brush", tools, "굵기 +", controller, "IncreasePenSize");
                TopRow(larger.GetComponent<RectTransform>(), 158, 40, 0.52f, 1);
                string[] colors = { "#28353D", "#BD4343", "#386BA4", "#36835B" };
                string[] colorNames = { "검정", "빨강", "파랑", "초록" };
                for (int i = 0; i < colors.Length; i++)
                {
                    Button color = CreateButton("Notebook Color " + colorNames[i], tools, colorNames[i], controller, "SelectColor", colors[i]);
                    TopRow(color.GetComponent<RectTransform>(), 222, 36, i * 0.25f, i * 0.25f + 0.22f);
                    ColorUtility.TryParseHtmlString(colors[i], out Color swatch);
                    color.GetComponent<Image>().color = swatch;
                    color.GetComponentInChildren<Text>().fontSize = 13;
                }
                Text hint = CreateText("Notebook Hint", tools,
                    "무엇이든 자유롭게\n적거나 그려 보세요.\n\n마지막 장에서 다음을\n누르면 새 빈 페이지가\n생깁니다.", 16, Ink, TextAnchor.UpperLeft);
                TopRow(hint.rectTransform, 286, 138);
                Text status = CreateText("Notebook Save Status", tools, "자동 저장", 14, new Color32(76, 94, 83, 255), TextAnchor.UpperLeft);
                TopRow(status.rectTransform, 442, 68);

                Button previous = CreateButton("Notebook Previous Page", book, "← 이전", controller, "PreviousPage");
                BottomRow(previous.GetComponent<RectTransform>(), 0.04f, 0.215f, 16, 36);
                Text pageLabel = CreateText("Notebook Page Number", book, "1 / 1", 17, Ink, TextAnchor.MiddleCenter);
                BottomRow(pageLabel.rectTransform, 0.235f, 0.52f, 16, 36);
                Button next = CreateButton("Notebook Next Page", book, "다음 →", controller, "NextPage");
                BottomRow(next.GetComponent<RectTransform>(), 0.54f, 0.715f, 16, 36);

                Assign(controller, "root", modal.gameObject);
                Assign(controller, "writingSurface", writing);
                Assign(controller, "pageImage", pageImage);
                Assign(controller, "pageLabel", pageLabel);
                Assign(controller, "toolLabel", toolLabel);
                Assign(controller, "statusLabel", status);
                Assign(controller, "previousButton", previous);
                Assign(controller, "nextButton", next);
                Assign(controller, "openButton", open);
                Assign(controller, "mapPainter", Object.FindFirstObjectByType<MapPainter>(FindObjectsInactive.Include));
                modal.SetAsLastSibling();
                modal.gameObject.SetActive(false);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("The notebook scene could not be saved.");
                Debug.Log("Notebook scene UI installed in " + ScenePath);
            }
            finally
            {
                if (originalScenes.Any(value => value.isLoaded && value.isActive && !string.IsNullOrEmpty(value.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(originalScenes);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        public static void InstallBatch()
        {
            try { Install(); EditorApplication.Exit(0); }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        private static Button CreateOpenButton(Transform sidebar, MonoBehaviour controller)
        {
            Transform save = sidebar.Find("Save");
            if (save == null) throw new InvalidOperationException("The existing map Save button is missing.");
            FixedTop((RectTransform)save, new Vector2(16, -686), new Vector2(144, 32));
            foreach (Text label in save.GetComponentsInChildren<Text>(true))
                Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(4, 2), new Vector2(-4, -2));
            Button button = CreateButton("Notebook Open Button", sidebar, "도감 / 공책", controller, "Open");
            FixedTop(button.GetComponent<RectTransform>(), new Vector2(168, -686), new Vector2(144, 32));
            button.GetComponent<Image>().color = new Color32(154, 112, 53, 255);
            return button;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static Text CreateText(string name, Transform parent, string content, int size, Color color, TextAnchor alignment)
        {
            var text = CreateRect(name, parent).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.text = content;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        private static Button CreateButton(string name, Transform parent, string label, MonoBehaviour target, string method, string argument = null)
        {
            RectTransform rect = CreateRect(name, parent);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = ButtonColor;
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            Text text = CreateText(name + " Label", rect, label, 16, Cream, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(4, 2), new Vector2(-4, -2));
            if (argument == null)
                UnityEventTools.AddPersistentListener(button.onClick, (UnityAction)Delegate.CreateDelegate(typeof(UnityAction), target, method));
            else
                UnityEventTools.AddStringPersistentListener(button.onClick,
                    (UnityAction<string>)Delegate.CreateDelegate(typeof(UnityAction<string>), target, method), argument);
            return button;
        }

        private static void Stretch(RectTransform rect, Vector2 minimum, Vector2 maximum, Vector2? offsetMinimum = null, Vector2? offsetMaximum = null)
        {
            rect.anchorMin = minimum;
            rect.anchorMax = maximum;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = offsetMinimum ?? Vector2.zero;
            rect.offsetMax = offsetMaximum ?? Vector2.zero;
        }

        private static void FixedTop(RectTransform rect, Vector2 position, Vector2 size, bool right = false)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(right ? 1 : 0, 1);
            rect.pivot = new Vector2(right ? 1 : 0, 1);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void TopRow(RectTransform rect, float top, float height, float minimum = 0, float maximum = 1)
        {
            rect.anchorMin = new Vector2(minimum, 1);
            rect.anchorMax = new Vector2(maximum, 1);
            rect.pivot = new Vector2(0.5f, 1);
            rect.offsetMin = new Vector2(0, -top - height);
            rect.offsetMax = new Vector2(0, -top);
        }

        private static void BottomRow(RectTransform rect, float minimum, float maximum, float bottom, float height)
        {
            rect.anchorMin = new Vector2(minimum, 0);
            rect.anchorMax = new Vector2(maximum, 0);
            rect.pivot = new Vector2(0.5f, 0);
            rect.offsetMin = new Vector2(0, bottom);
            rect.offsetMax = new Vector2(0, bottom + height);
        }

        private static void Assign(Object target, string name, Object value)
        {
            if (value == null) throw new InvalidOperationException("Missing notebook binding " + name + ".");
            var serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(name);
            if (property == null) throw new InvalidOperationException("Missing serialized notebook field " + name + ".");
            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Remove(Transform parent, string name)
        {
            Transform existing = parent.Find(name);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
        }
    }
}
