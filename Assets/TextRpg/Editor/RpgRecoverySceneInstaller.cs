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
    public static class RpgRecoverySceneInstaller
    {
        private const string ScenePath = "Assets/Scenes/Map.unity";
        private const string RowName = "Bag Direct Use";

        [MenuItem("Tools/Text RPG/Install direct item use")]
        public static void Install()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var panel = Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);
            var sidebar = Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .First(rect => rect.name == "Sidebar");
            var existing = sidebar.Find(RowName);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/MapUI/MapKorean.ttf");
            var root = Box(RowName, sidebar, new Rect(20, 334, 288, 66));
            var selection = Label("Direct Item Selection", root, font, 15, new Rect(2, 0, 284, 25));
            selection.text = "가방에서 회복 아이템 선택";
            var buttonBox = Box("Bag Recover Player", root, new Rect(0, 28, 119, 34));
            var buttonImage = buttonBox.gameObject.AddComponent<Image>();
            buttonImage.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/button_jade.png");
            buttonImage.type = Image.Type.Sliced;
            var button = buttonBox.gameObject.AddComponent<Button>();
            button.targetGraphic = buttonImage;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.interactable = false;
            var buttonLabel = Label("Bag Recover Player Label", buttonBox, font, 15, new Rect(6, 2, 107, 30));
            buttonLabel.text = "나에게 사용";
            buttonLabel.alignment = TextAnchor.MiddleCenter;
            UnityEventTools.AddPersistentListener(button.onClick, panel.UseSelectedRecoveryItem);
            var feedback = Label("Direct Item Feedback", root, font, 13, new Rect(129, 25, 159, 40));

            var progress = (RectTransform)sidebar.Find("Exploration Progress");
            if (progress != null) FitRows(progress);
            var binding = new SerializedObject(panel);
            binding.FindProperty("recoveryButton").objectReferenceValue = button;
            binding.FindProperty("recoverySelection").objectReferenceValue = selection;
            binding.FindProperty("recoveryFeedback").objectReferenceValue = feedback;
            binding.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save direct item use controls.");
        }

        internal static void FitRows(RectTransform progress)
        {
            progress.anchoredPosition = new Vector2(20, -406);
            progress.sizeDelta = new Vector2(288, 168);
            var status = (RectTransform)progress.Find("Progress Status");
            if (status != null) status.sizeDelta = new Vector2(288, 48);
        }

        private static RectTransform Box(string name, Transform parent, Rect geometry)
        {
            var owner = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)owner.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(geometry.x, -geometry.y);
            rect.sizeDelta = geometry.size;
            return rect;
        }

        private static Text Label(string name, Transform parent, Font font, int size, Rect geometry)
        {
            var text = Box(name, parent, geometry).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = new Color32(239, 223, 188, 255);
            text.alignment = TextAnchor.MiddleLeft;
            text.raycastTarget = false;
            return text;
        }

        public static void BuildBatch()
        {
            try
            {
                Install();
                RpgProgressChecks.Run();
                RpgIntegrationChecks.Run();
                CombatFeatureChecks.Run();
                Week10Build.BuildBatch();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
