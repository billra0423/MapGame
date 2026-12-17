using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    public static class RpgProgressPreviewChecks
    {
        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        public static void Run()
        {
            string folder = "Docs/WeeklyReports/Validation/Progress-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            Directory.CreateDirectory(folder);
            foreach (Vector2Int size in new[] { new Vector2Int(1280, 720), new Vector2Int(1280, 800), new Vector2Int(1920, 1080) })
                CaptureAndCheck(size, folder);
            File.WriteAllText("Logs/progress-ui-result.txt", "PASS progress controls, confirmation, screen bounds and click targets at 1280x720, 1280x800 and 1920x1080\nPreviews: " + folder + "\n");
        }

        private static void CaptureAndCheck(Vector2Int size, string folder)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(c => c.name == "Map UI");
            var camera = Object.FindFirstObjectByType<Camera>();
            var target = new RenderTexture(size.x, size.y, 24);
            target.Create();
            camera.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            var controller = Object.FindFirstObjectByType<RpgEventController>(FindObjectsInactive.Include);
            controller.EnterCell(0, 1);
            Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include).ShowEvent();
            // Static overview: display blank map plus the real authored sidebar controls.
            foreach (var transform in canvas.GetComponentsInChildren<Transform>(true))
            {
                if (transform.name == "Event Panel") transform.gameObject.SetActive(false);
                if (transform.name == "Drawing Surface") transform.GetComponent<RawImage>().enabled = false;
            }
            var progress = Object.FindFirstObjectByType<RpgProgressPanel>(FindObjectsInactive.Include);
            progress.CancelNewExploration();
            Canvas.ForceUpdateCanvases();
            Capture(camera, target, Path.Combine(folder, $"progress-{size.x}x{size.y}.png"));
            foreach (string name in new[] { "Progress Save", "Progress Continue", "Progress New Exploration" })
                CheckButton(canvas, camera, name, size);
            progress.RequestNewExploration();
            Canvas.ForceUpdateCanvases();
            Capture(camera, target, Path.Combine(folder, $"progress-confirm-{size.x}x{size.y}.png"));
            CheckButton(canvas, camera, "Progress Cancel", size);
            camera.targetTexture = null;
            target.Release();
            Object.DestroyImmediate(target);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static void CheckButton(Canvas canvas, Camera camera, string name, Vector2Int size)
        {
            var button = canvas.GetComponentsInChildren<Button>(true).First(b => b.name == name);
            if (!button.gameObject.activeInHierarchy) throw new InvalidOperationException("Hidden progress control " + name);
            var rect = (RectTransform)button.transform;
            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            foreach (Vector3 corner in corners)
            {
                Vector2 pixel = RectTransformUtility.WorldToScreenPoint(camera, corner);
                if (pixel.x < 0 || pixel.x > size.x || pixel.y < 0 || pixel.y > size.y)
                    throw new InvalidOperationException("Off-screen progress control " + name + " at " + size);
            }
            var pointer = new PointerEventData(EventSystem.current)
            { position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)) };
            var hits = new List<RaycastResult>();
            canvas.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
            if (hits.Count == 0 || ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) != button.gameObject)
                throw new InvalidOperationException("Progress control click is covered: " + name + " at " + size
                    + "; pointer " + pointer.position + "; screen " + Screen.width + "x" + Screen.height
                    + "; hits " + string.Join(", ", hits.Select(hit => hit.gameObject.name)));
        }

        private static void Capture(Camera camera, RenderTexture target, string path)
        {
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            RenderTexture.active = previous;
            Object.DestroyImmediate(image);
        }
    }
}
