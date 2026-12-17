using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    public static class RpgProgressSceneInstaller
    {
        private static Font font;
        private static readonly Color Cream = new Color32(239, 223, 188, 255);

        [MenuItem("Tools/Text RPG/Install progress controls")]
        public static void Install()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            var sidebar = Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .First(t => t.name == "Sidebar");
            font = AssetDatabase.LoadAssetAtPath<Font>("Assets/MapUI/MapKorean.ttf");
            if (controller == null || font == null) throw new InvalidOperationException("Progress controls need the player and Korean UI font.");
            var hint = sidebar.Find("Adventure Sidebar Hint");
            if (hint != null) hint.gameObject.SetActive(false);
            var existing = sidebar.Find("Exploration Progress");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            RectTransform root = Rect("Exploration Progress", sidebar);
            Top(root, 20, 340, 288, 194);
            var panel = root.gameObject.AddComponent<RpgProgressPanel>();
            Text title = Label("Progress Title", root, "탐험 기록", 18, TextAnchor.MiddleLeft);
            Top(title.rectTransform, 0, 0, 288, 28);
            Button save = Button("Progress Save", root, "진행 저장", panel.SaveProgress);
            Top(save.GetComponent<RectTransform>(), 0, 34, 140, 34);
            Button resume = Button("Progress Continue", root, "이어하기", panel.ContinueExploration);
            Top(resume.GetComponent<RectTransform>(), 148, 34, 140, 34);
            Button fresh = Button("Progress New Exploration", root, "새 탐험", panel.RequestNewExploration);
            Top(fresh.GetComponent<RectTransform>(), 0, 74, 140, 34);
            Button cancel = Button("Progress Cancel", root, "취소", panel.CancelNewExploration);
            Top(cancel.GetComponent<RectTransform>(), 148, 74, 140, 34);
            Text status = Label("Progress Status", root, "탐험 진행은 자동으로 저장됩니다.", 14, TextAnchor.UpperLeft);
            Top(status.rectTransform, 0, 118, 288, 74);
            if (sidebar.Find("Bag Direct Use") != null) RpgRecoverySceneInstaller.FitRows(root);
            var serialized = new SerializedObject(panel);
            Assign(serialized, "controller", controller);
            Assign(serialized, "statusLabel", status);
            Assign(serialized, "continueButton", resume);
            Assign(serialized, "newExplorationLabel", fresh.GetComponentInChildren<Text>());
            Assign(serialized, "cancelButton", cancel.gameObject);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            cancel.gameObject.SetActive(false);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            if (!EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene())) throw new InvalidOperationException("Cannot save progress scene controls.");
            Debug.Log("Exploration progress controls saved in Map scene.");
        }

        public static void InstallBatch()
        {
            try { Install(); EditorApplication.Exit(0); }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        private static void Assign(SerializedObject owner, string field, Object value)
        { owner.FindProperty(field).objectReferenceValue = value; }

        private static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Top(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static Text Label(string name, Transform parent, string text, int size, TextAnchor alignment)
        {
            var label = Rect(name, parent).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.text = text;
            label.color = Cream;
            label.alignment = alignment;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }

        private static Button Button(string name, Transform parent, string text, UnityAction callback)
        {
            var rect = Rect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/button_paper.png");
            image.type = Image.Type.Sliced;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.highlightedColor = new Color(1.05f, 1.05f, 1.05f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f);
            button.colors = colors;
            var label = Label(name + " Label", rect, text, 16, TextAnchor.MiddleCenter);
            label.color = new Color32(56, 46, 44, 255);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(4, 2);
            label.rectTransform.offsetMax = new Vector2(-4, -2);
            UnityEventTools.AddPersistentListener(button.onClick, callback);
            return button;
        }
    }
}
