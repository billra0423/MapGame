using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    public static class Week10SceneInstaller
    {
        [MenuItem("Tools/Text RPG/Install expedition goal")]
        public static void Install()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            Transform canvas = Find("Map UI");
            foreach (string name in new[] { "First Expedition", "Expedition Goal Status", "Expedition Complete Panel" })
            { var old = canvas.Find(name); if (old != null) Object.DestroyImmediate(old.gameObject); }
            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/MapUI/MapKorean.ttf");
            var goal = Rect("First Expedition", canvas).gameObject.AddComponent<RpgExpeditionGoal>();
            var status = Label("Expedition Goal Status", canvas, "첫 원정  0/6칸\n늑대 미완 · 약초샘 미완", font, 13);
            status.rectTransform.anchorMin = new Vector2(0, 1); status.rectTransform.anchorMax = Vector2.one;
            status.rectTransform.offsetMin = new Vector2(640, -40); status.rectTransform.offsetMax = new Vector2(-360, -4);
            var frame = Rect("Expedition Complete Panel", canvas).gameObject.AddComponent<Image>();
            frame.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/panel_navy.png"); frame.type = Image.Type.Sliced;
            frame.rectTransform.anchorMin = frame.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            frame.rectTransform.sizeDelta = new Vector2(560, 310);
            var title = Label("Expedition Complete Title", frame.transform, "첫 원정 완료", font, 30);
            Top(title.rectTransform, 28, 20, 504, 40); title.alignment = TextAnchor.MiddleCenter;
            var summary = Label("Expedition Complete Summary", frame.transform, "", font, 18);
            Top(summary.rectTransform, 32, 74, 496, 150); summary.lineSpacing = 1.15f;
            var button = Rect("Expedition Continue", frame.transform).gameObject.AddComponent<Image>();
            button.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/button_jade.png"); button.type = Image.Type.Sliced;
            Top(button.rectTransform, 80, 244, 400, 44);
            var continueButton = button.gameObject.AddComponent<Button>(); continueButton.targetGraphic = button;
            continueButton.navigation = new Navigation { mode = Navigation.Mode.None };
            UnityEventTools.AddPersistentListener(continueButton.onClick, goal.AcknowledgeCompletion);
            var label = Label("Expedition Continue Label", button.transform, "기록을 남기고 계속 탐험", font, 19);
            label.alignment = TextAnchor.MiddleCenter; label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(8, 4); label.rectTransform.offsetMax = new Vector2(-8, -4);
            var data = new SerializedObject(goal);
            data.FindProperty("controller").objectReferenceValue = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            data.FindProperty("statusLabel").objectReferenceValue = status;
            data.FindProperty("completionPanel").objectReferenceValue = frame.gameObject;
            data.FindProperty("completionSummary").objectReferenceValue = summary;
            data.FindProperty("eventPanel").objectReferenceValue = Find("Event Panel").gameObject;
            data.ApplyModifiedPropertiesWithoutUndo();
            frame.gameObject.SetActive(false);
            Find("Notebook Modal").SetAsLastSibling();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            if (!EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene())) throw new InvalidOperationException("Cannot save expedition controls.");
        }

        private static Transform Find(string name) => Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
            FindObjectsSortMode.None).First(t => t.name == name && t.gameObject.scene.IsValid());
        private static RectTransform Rect(string name, Transform parent)
        { var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer }; go.transform.SetParent(parent, false); return (RectTransform)go.transform; }
        private static Text Label(string name, Transform parent, string text, Font font, int size)
        { var label = Rect(name, parent).gameObject.AddComponent<Text>(); label.font = font; label.fontSize = size; label.text = text;
            label.color = new Color32(239, 223, 188, 255); label.raycastTarget = false; return label; }
        private static void Top(RectTransform rect, float x, float y, float width, float height)
        { rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1); rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height); }
    }
}
