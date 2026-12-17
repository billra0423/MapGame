using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using MapGame.MapStamps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    public static class CombatStampPreviewChecks
    {
        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        public static void Run()
        {
            string directory = "Docs/Development/CombatStamps-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            Directory.CreateDirectory(directory);
            foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1280, 800), new Vector2Int(1920, 1080) })
                CaptureAndCheck(size, directory);
            File.WriteAllText("Logs/combat-stamp-ui-result.txt", "PASS four combat actions, combat status and stamp palette click targets at 1280x720, 1280x800, 1920x1080\nPreviews: " + directory + "\n");
        }

        private static void CaptureAndCheck(Vector2Int size, string directory)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var canvas = Find("Map UI").GetComponent<Canvas>();
            var camera = Object.FindFirstObjectByType<Camera>();
            var target = new RenderTexture(size.x, size.y, 24);
            target.Create();
            camera.orthographic = true;
            camera.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            controller.PersistencePath = Path.GetFullPath("Temp/CombatStampPreview/" + Guid.NewGuid().ToString("N") + ".json");
            var panel = Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);
            Require(controller.EnterCell(2, 2), controller.LastError);
            panel.ShowEvent();
            controller.Choose(2); panel.ShowEvent();
            Capture(camera, target, Path.Combine(directory, $"combat-{size.x}x{size.y}.png"));
            foreach (string button in new[] { "Event Choice 1", "Event Choice 2", "Event Choice 3", "Combat Flee" })
                CheckButton(canvas, camera, Find(button).GetComponent<Button>(), size);
            var status = Find("Combat Status").GetComponent<Text>();
            Require(status.gameObject.activeInHierarchy && status.text.Contains("HP") && status.text.Contains("집중"),
                "Combat state is missing from the fixed display.");
            Require(status.preferredHeight <= status.rectTransform.rect.height + 1, "Combat status text overflows its panel.");
            var summary = Find("Player Summary").GetComponent<Text>();
            Require(summary.preferredHeight <= summary.rectTransform.rect.height + 1, "Derived stat sidebar clips its final line.");
            for (int turn = 0; turn < 30 && controller.Session.IsInCombat; turn++)
                controller.Choose(controller.Session.Combat.Focus > 0 ? 2 : 0);
            Require(controller.Player.IsAlive && !controller.Session.HasPendingChoice, "Preview route did not win its encounter.");
            panel.ShowResult(); panel.CloseResult();
            Find("Drawing Surface").GetComponent<RawImage>().enabled = false;
            var painter = Find("Map Viewport").GetComponent<MapPainter>(); painter.FitMap();
            var stamps = Object.FindFirstObjectByType<MapStampController>(FindObjectsInactive.Include);
            stamps.PersistencePath = Path.GetFullPath("Temp/CombatStampPreview/Stamps-" + Guid.NewGuid().ToString("N") + ".json");
            stamps.LoadStamps();
            for (int kind = 0; kind < 6; kind++) { stamps.SelectStamp(kind); Require(stamps.TryPlaceAtCell(2 + kind, 5), "Cannot preview stamp kind " + kind); }
            stamps.SelectStamp((int)MapStampKind.Complete); stamps.TryPlaceAtCell(2, 2);
            var palette = Object.FindFirstObjectByType<MapStampPalette>(FindObjectsInactive.Include);
            palette.Toggle();
            Capture(camera, target, Path.Combine(directory, $"stamps-{size.x}x{size.y}.png"));
            foreach (string name in new[] { "Stamp Combat", "Stamp Danger", "Stamp Treasure", "Stamp Resource", "Stamp Rest", "Stamp Complete", "Stamp Remove", "Stamp Undo", "Stamp Save", "Stamp Palette Close" })
                CheckButton(canvas, camera, Find(name).GetComponent<Button>(), size);
            Require(stamps.StampCount == 7, "Stamp preview lost one of its independent records.");
            var layer = Find("Stamp Layer");
            foreach (RectTransform marker in layer.GetComponentsInChildren<RectTransform>())
                if (marker.name.StartsWith("Stamp Cell ", StringComparison.Ordinal))
                {
                    Require(marker.rect.width <= ((RectTransform)Find("Map Board")).rect.width / RpgEventMap.Columns,
                        "A stamp overlaps its neighboring map cell.");
                    foreach (Text label in marker.GetComponentsInChildren<Text>())
                        Require(label.preferredHeight <= label.rectTransform.rect.height + 1, "Stamp name is clipped: " + label.text);
                }
            camera.targetTexture = null;
            target.Release(); Object.DestroyImmediate(target);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static Transform Find(string name) => Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
            FindObjectsSortMode.None).First(t => t.name == name && t.gameObject.scene.IsValid());

        private static void CheckButton(Canvas canvas, Camera camera, Button button, Vector2Int size)
        {
            Require(button.gameObject.activeInHierarchy, "Hidden action " + button.name);
            var rect = (RectTransform)button.transform;
            var corners = new Vector3[4]; rect.GetWorldCorners(corners);
            foreach (Vector3 corner in corners)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                Require(point.x >= 0 && point.x <= size.x && point.y >= 0 && point.y <= size.y, "Off-screen action " + button.name);
            }
            var data = new PointerEventData(EventSystem.current)
            { position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)) };
            var hits = new List<RaycastResult>(); canvas.GetComponent<GraphicRaycaster>().Raycast(data, hits);
            Require(hits.Count > 0 && ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) == button.gameObject,
                "Covered action " + button.name + ": " + string.Join(",", hits.Select(hit => hit.gameObject.name)));
        }

        private static void Capture(Camera camera, RenderTexture target, string path)
        {
            Canvas.ForceUpdateCanvases(); camera.Render();
            var previous = RenderTexture.active; RenderTexture.active = target;
            var texture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            RenderTexture.active = previous; Object.DestroyImmediate(texture);
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
