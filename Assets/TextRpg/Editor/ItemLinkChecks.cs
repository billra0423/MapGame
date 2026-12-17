using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MapGame.TextRpg.Editor
{
    // Exercises the serialized scene wiring that the plain .NET domain checks cannot load.
    public static class ItemLinkChecks
    {
        public static void Run()
            => RunForScene("Assets/Scenes/Map.unity");

        public static void RunRecovery()
            => RunForScene("Assets/_Recovery/0.unity");

        private static void RunForScene(string scenePath)
        {
            ValidateFailedAttempt(scenePath);
            ValidateSuccessfulLinks(scenePath);
        }

        private static void ValidateFailedAttempt(string scenePath)
        {
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var controller = UnityEngine.Object.FindFirstObjectByType<RpgEventController>();
            var ui = UnityEngine.Object.FindFirstObjectByType<RpgEventPanel>();
            var bandage = AssetDatabase.LoadAssetAtPath<RpgItem>("Assets/TextRpg/Examples/Bandage.asset");
            Require(controller != null && ui != null && bandage != null, "Failure-check scene wiring is missing.");
            EnableSceneCallbacks(controller);
            Require(controller.EnterCell(0, 1), controller.LastError);
            Read<Button[]>(ui, "bagButtons")[0].onClick.Invoke();
            var use = Read<Button>(ui, "useItemButton");
            Require(use.interactable && controller.Player.CountItem(bandage) == 2,
                "The attempt button must not predict whether the selected item will work.");
            RequireGenericHint(ui);
            use.onClick.Invoke();
            Require(!controller.Session.LastItemAttemptAdvanced && !controller.Session.HasPendingChoice
                && controller.Player.CountItem(bandage) == 1 && !controller.Session.LastCheckSucceeded,
                "A failed attempt must consume one item and resolve the event immediately.");
            Require(Read<Text>(ui, "narrative").text.Contains(controller.Session.LastItemAttemptNarrative)
                && Read<GameObject>(ui, "continueButton").activeSelf
                && !controller.Session.CanChoose(0, out _) && !use.interactable,
                "The failed attempt must display a result instead of allowing a retry or basic choice.");
            Require(controller.MoveToCell(1, 2), controller.LastError);
        }

        private static void ValidateSuccessfulLinks(string scenePath)
        {
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var controller = UnityEngine.Object.FindFirstObjectByType<RpgEventController>();
            var ui = UnityEngine.Object.FindFirstObjectByType<RpgEventPanel>();
            Require(controller != null && ui != null, "Scene controller and UI must deserialize.");
            var bandage = AssetDatabase.LoadAssetAtPath<RpgItem>("Assets/TextRpg/Examples/Bandage.asset");
            var key = AssetDatabase.LoadAssetAtPath<RpgItem>("Assets/TextRpg/Examples/Old Key.asset");
            var herb = AssetDatabase.LoadAssetAtPath<RpgItem>("Assets/TextRpg/Examples/Healing Herb.asset");
            Require(bandage != null && key != null && herb != null, "Item assets must deserialize as RpgItem.");
            Require(controller.Player.CountItem(bandage) == 2 && controller.Player.CountItem(key) == 1,
                "Scene inventory must reference the same item assets as interactions.");

            // UnityEvents marked RuntimeOnly are deliberately promoted in memory for edit-mode checks.
            // The scene is reopened by the caller, and is never saved by these checks.
            EnableSceneCallbacks(controller);

            var bagButtons = Read<Button[]>(ui, "bagButtons");
            var useButton = Read<Button>(ui, "useItemButton");
            var label = Read<Text>(ui, "itemSlotLabel");
            var heading = Read<Text>(ui, "heading");
            Require(bagButtons != null && bagButtons.Length == 8, "Eight scene bag buttons must be connected.");
            for (int i = 0; i < bagButtons.Length; i++)
                RequireButtonCallback(bagButtons[i], ui, nameof(RpgEventPanel.SelectBagSlot), i);
            Button[] choices = Read<Button[]>(ui, "choiceButtons");
            Require(choices != null && choices.Length > 0, "Scene choice buttons must be connected.");
            for (int i = 0; i < choices.Length; i++)
                RequireButtonCallback(choices[i], ui, nameof(RpgEventPanel.ChooseSlot), i);
            RequireButtonCallback(useButton, ui, nameof(RpgEventPanel.UseSelectedItem));
            RequireButtonCallback(Read<Button>(ui, "nextPageButton"), ui, nameof(RpgEventPanel.NextPage));
            RequireButtonCallback(Read<Button>(ui, "bagPageButton"), ui, nameof(RpgEventPanel.NextBagPage));
            RequireButtonCallback(Read<GameObject>(ui, "continueButton").GetComponent<Button>(), ui, nameof(RpgEventPanel.CloseResult));

            Require(controller.EnterCell(0, 1), controller.LastError);
            Text[] initialLabels = Read<Text[]>(ui, "bagLabels");
            Require(initialLabels[0].text.Contains(bandage.displayName) && initialLabels[0].text.Contains("×2")
                && initialLabels[1].text.Contains(key.displayName) && initialLabels[1].text.Contains("×1"),
                "Initial inventory must display two bandages and one key in the scene bag.");
            Require(bagButtons[0].interactable, "Initial bandage slot must accept clicks.");
            bagButtons[0].onClick.Invoke();
            Require(label.text.Contains(bandage.displayName), "Bag click must populate the dedicated slot.");
            Require(useButton.interactable && controller.Player.CountItem(bandage) == 2,
                "An owned item must remain available for an experiment even when it will not advance this event.");
            RequireGenericHint(ui);
            CheckRaycast(bagButtons[0]);
            controller.Choose(0);
            Require(controller.Player.CountItem(herb) == 2, "A1 collection must add the linked herb to inventory.");
            Require(Array.Exists(Read<Text[]>(ui, "bagLabels"), text => text.text.Contains(herb.displayName)),
                "The herb reward must appear in a visible bag slot beside the starting tools.");
            ui.CloseResult();

            Require(controller.EnterCell(1, 2), controller.LastError);
            bagButtons[0].onClick.Invoke();
            Require(label.text.Contains(bandage.displayName) && useButton.interactable,
                "B2 must accept the selected bandage from the bag.");
            CheckRaycast(bagButtons[0]);
            CheckRaycast(useButton);
            useButton.onClick.Invoke();
            Require(controller.Session.IsSpecialInteraction && controller.Player.CountItem(bandage) == 1,
                "Use button must consume one bandage and open its branch.");
            Require(heading.text == controller.Session.CurrentTitle, "UI heading must change to the item branch title.");
            Require(bagButtons[0].interactable && useButton.interactable,
                "Further experiments must remain possible during a special interaction.");
            Read<Button[]>(ui, "choiceButtons")[1].onClick.Invoke();
            Require(!controller.Session.HasPendingChoice && controller.Player.CountItem(herb) == 4,
                "Item branch choice must apply its linked herb reward once.");
            ui.CloseResult();

            Require(controller.EnterCell(2, 3), controller.LastError);
            // Locate the live item rather than relying on inventory ordering.
            Text[] labels = Read<Text[]>(ui, "bagLabels");
            int keyIndex = Array.FindIndex(labels, text => text.text.Contains(key.displayName));
            Require(keyIndex >= 0, "The linked key must remain visible after the bag refresh.");
            bagButtons[keyIndex].onClick.Invoke();
            Require(useButton.interactable, "C3 must accept the selected key.");
            useButton.onClick.Invoke();
            Require(controller.Session.IsSpecialInteraction && controller.Player.CountItem(key) == 1,
                "Non-consumable key must open its branch and remain in inventory.");
            Read<Button[]>(ui, "choiceButtons")[0].onClick.Invoke();
            Require(!controller.Session.HasPendingChoice, "Key branch must resolve through its scene choice callback.");
            Debug.Log("PASS item asset links, initial inventory display, serialized bag callbacks, dedicated item slot, consumable and key interactions");
        }

        private static T Read<T>(object target, string field)
            => (T)target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);

        private static void RequireGenericHint(RpgEventPanel ui)
        {
            string hint = Read<Text>(ui, "itemUseHint").text;
            foreach (string hidden in new[] { "Medicine", "Aroma", "Fire", "Unlock", "minimumLevel", "필요", "레벨", "Lv" })
                Require(hint.IndexOf(hidden, StringComparison.OrdinalIgnoreCase) < 0,
                    "The item hint must not reveal hidden requirements: " + hidden);
        }

        internal static void RequireButtonCallback(Button button, UnityEngine.Object target, string method, int? argument = null)
        {
            Require(button != null, "Missing button for " + method + ".");
            var serialized = new SerializedObject(button);
            SerializedProperty calls = serialized.FindProperty("m_OnClick.m_PersistentCalls.m_Calls");
            int matches = 0;
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            {
                if (button.onClick.GetPersistentTarget(i) != target || button.onClick.GetPersistentMethodName(i) != method) continue;
                Require(button.onClick.GetPersistentListenerState(i) != UnityEventCallState.Off,
                    button.name + " has a disabled " + method + " callback.");
                SerializedProperty call = calls.GetArrayElementAtIndex(i);
                var expectedMode = argument.HasValue ? PersistentListenerMode.Int : PersistentListenerMode.Void;
                int actualMode = call.FindPropertyRelative("m_Mode").enumValueIndex;
                Require(actualMode == (int)expectedMode || !argument.HasValue && actualMode == (int)PersistentListenerMode.EventDefined,
                    button.name + " uses an incompatible callback argument mode for " + method + ".");
                if (argument.HasValue)
                    Require(call.FindPropertyRelative("m_Arguments.m_IntArgument").intValue == argument.Value,
                        button.name + " must pass slot " + argument.Value + " to " + method + ".");
                matches++;
            }
            Require(matches == 1, button.name + " must invoke " + method + " exactly once on the scene UI.");
        }

        internal static void EnableSceneCallbacks(RpgEventController controller)
        {
            foreach (FieldInfo field in typeof(RpgEventController).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                if (field.GetValue(controller) is UnityEvent unityEvent) EnableInEditor(unityEvent);
            foreach (Button button in UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                EnableInEditor(button.onClick);
        }

        private static void EnableInEditor(UnityEventBase unityEvent)
        {
            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
                if (unityEvent.GetPersistentListenerState(i) == UnityEventCallState.RuntimeOnly)
                    unityEvent.SetPersistentListenerState(i, UnityEventCallState.EditorAndRuntime);
        }

        private static void CheckRaycast(Button button)
        {
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            var canvas = button.GetComponentInParent<Canvas>();
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
            Require(button.gameObject.activeInHierarchy && button.targetGraphic != null && button.targetGraphic.raycastTarget,
                button.name + " needs an active raycast target.");
            // Batch edit-mode runs may not assign native UI render depths, even
            // with a graphics device. Callbacks and target graphics are checked;
            // a rendered editor run additionally checks actual hit ordering below.
            if (button.targetGraphic.depth < 0)
            {
                Debug.Log($"UI hit ordering requires a rendered canvas ({SystemInfo.graphicsDeviceType}, depth {button.targetGraphic.depth}): {button.name}");
                return;
            }
            var eventSystem = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            var hits = new List<RaycastResult>();
            // BaseRaycaster.OnEnable is not invoked in edit mode, so query the saved
            // canvas raycaster directly instead of EventSystem's play-mode registry.
            canvas.GetComponent<GraphicRaycaster>().Raycast(new PointerEventData(eventSystem) { position = point }, hits);
            Require(hits.Count > 0, "No UI raycast hit for " + button.name + " at " + point);
            Require(hits[0].gameObject == button.gameObject || hits[0].gameObject.transform.IsChildOf(button.transform),
                button.name + " is blocked by " + hits[0].gameObject.name + " at " + point);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
