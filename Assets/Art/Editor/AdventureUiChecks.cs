using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using MapGame.TextRpg;
using Object = UnityEngine.Object;

namespace MapGame.Art.Editor
{
    public static class AdventureUiChecks
    {
        static GameObject Find(string name) => Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
            FindObjectsSortMode.None).First(t => t.name == name).gameObject;
        static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
        static void Require(bool valid, string reason) { if (!valid) throw new InvalidOperationException(reason); }

        public static void RunBatch()
        {
            try
            {
                Run(); File.WriteAllText("Logs/adventure-ui-result.txt", "PASS large popup, narrative wheel/drag scrolling, scrollbar, fixed choices, reset, separate illustration, input shield, portrait alpha and blank map previews");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            { File.WriteAllText("Logs/adventure-ui-result.txt", "FAIL " + ex); Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        public static void VerifyAllBatch()
        {
            try
            {
                Run();
                File.WriteAllText("Logs/adventure-ui-result.txt", "PASS narrative scrolling, fixed choices, reset, separate illustration, input shield, transparency and blank map previews");
                MapGame.TextRpg.Editor.RpgIntegrationChecks.Run();
                MapGame.TextRpg.Editor.RpgPlayModeChecks.RunBatch();
            }
            catch (Exception ex)
            { Debug.LogException(ex); File.WriteAllText("Logs/adventure-ui-result.txt", "FAIL " + ex); EditorApplication.Exit(1); }
        }

        static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var canvas = Find("Map UI").GetComponent<Canvas>();
            var camera = Find("Main Camera").GetComponent<Camera>();
            camera.orthographic = true;
            var target = new RenderTexture(1280, 800, 24);
            target.Create(); camera.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            var panel = Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);
            Require(controller.EnterCell(1, 2), "Could not enter Injured Traveler sample.");
            panel.ShowEvent(); // persistent callbacks are RuntimeOnly in Edit mode
            Canvas.ForceUpdateCanvases();
            ScrollRect scroll = Get<ScrollRect>(panel, "narrativeScroll");
            Text narrative = Get<Text>(panel, "narrative");
            Require(scroll != null && scroll.viewport != null && scroll.content == narrative.rectTransform, "Narrative scroll wiring is incomplete.");
            Require(scroll.content.rect.height > scroll.viewport.rect.height + 100, "Long event narrative must overflow and scroll.");
            float top = scroll.content.anchoredPosition.y;
            Vector3 choices = Find("Event Choice 1").transform.position;
            var eventData = new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0, -12) };
            scroll.OnScroll(eventData); Canvas.ForceUpdateCanvases();
            Require(scroll.content.anchoredPosition.y > top + 20, "Wheel must move narrative.");
            Require(Find("Event Choice 1").transform.position == choices, "Choices must stay fixed while reading.");
            scroll.verticalScrollbar.value = 0; Canvas.ForceUpdateCanvases();
            Require(scroll.verticalNormalizedPosition < 0.01f, "Scrollbar must reach the end of the text.");
            panel.ShowEvent(); Canvas.ForceUpdateCanvases();
            Require(scroll.verticalNormalizedPosition > 0.99f, "Reopened event must reset to top.");

            GameObject popup = Find("Event Panel");
            var viewport = Find("Map Viewport").GetComponent<RectTransform>();
            var popupRect = popup.GetComponent<RectTransform>();
            Require(popupRect.rect.width > viewport.rect.width * 0.95f && popupRect.rect.height > viewport.rect.height * 0.95f,
                "Popup must cover nearly all of the map.");
            var wheelReceiver = ExecuteEvents.GetEventHandler<IScrollHandler>(Find("Event Illustration"));
            Require(wheelReceiver == popup, "Wheel over the picture must stop at popup, not reach map.");
            var dragReceiver = ExecuteEvents.GetEventHandler<IDragHandler>(narrative.gameObject);
            Require(dragReceiver == scroll.gameObject, "Dragging text must reach the nested ScrollRect.");
            Image photo = Get<Image>(panel, "eventIllustration");
            Image prop = Get<Image>(panel, "eventObject");
            Require(photo.sprite != null && prop.enabled && prop.sprite != null && prop.transform.IsChildOf(photo.transform),
                "Scene picture must combine a separate background and object.");
            Require(popup.GetComponent<EventPopupInput>() != null, "Popup input shield missing.");
            var painter = Find("Map Viewport").GetComponent<MapPainter>();
            float mapZoom = Get<float>(painter, "zoom");
            painter.SetEventPopupBlocked(true);
            painter.OnScroll(eventData);
            Require(Get<float>(painter, "zoom") == mapZoom, "A modal event must block direct map wheel input too.");
            painter.SetEventPopupBlocked(false);
            foreach (string path in new[] { "Assets/Art/Objects/obj_traveler_injured_v001.png", "Assets/Art/Objects/obj_adventurer_v001.png" })
            {
                var texture = new Texture2D(2, 2); texture.LoadImage(File.ReadAllBytes(path));
                Require(texture.GetPixels32().Count(p => p.a == 0) > texture.width * texture.height / 10, "Object requires real transparency: " + path);
                Object.DestroyImmediate(texture);
            }
            Directory.CreateDirectory("Docs/ArtDirection/UI/Applied");
            Capture(camera, target, "Docs/ArtDirection/UI/Applied/event-popup.png");
            controller.Choose(1); panel.ShowResult(); Canvas.ForceUpdateCanvases();
            Require(photo.sprite != null && prop.enabled, "Outcome must retain the encounter picture.");
            panel.CloseResult(); Canvas.ForceUpdateCanvases();
            Require(!popup.activeSelf, "Continue must restore the map.");
            // In Edit mode MapPainter.Awake hasn't assigned its transparent ink texture yet.
            // Show the real paper under that empty ink layer for the static preview.
            Find("Drawing Surface").GetComponent<RawImage>().enabled = false;
            var board = Find("Map Board").GetComponent<Image>();
            Require(board.sprite != null && board.sprite.name == "parchment", "Drawing board must use blank parchment.");
            Capture(camera, target, "Docs/ArtDirection/UI/Applied/blank-map.png");
            camera.targetTexture = null; target.Release(); Object.DestroyImmediate(target);
            // Never save the simulated state or rendering camera setup.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        internal static void Capture(Camera camera, RenderTexture target, string path)
        {
            Canvas.ForceUpdateCanvases(); camera.Render();
            RenderTexture previous = RenderTexture.active; RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            RenderTexture.active = previous; Object.DestroyImmediate(image);
        }
    }
}
