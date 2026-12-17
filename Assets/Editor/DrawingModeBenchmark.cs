using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using MapGame.Art.Editor;
using MapGame.Drawing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using CompressionLevel = System.IO.Compression.CompressionLevel;
using Debug = UnityEngine.Debug;

namespace MapGame.Editor
{
    public static class DrawingModeBenchmark
    {
        private const int Repeats = 5;
        private const int BatchLength = 6;
        private const int StrokeCount = 30;
        private const int PointCount = 9;
        private const int FileSignature = 0x314B4E49; // INK1
        private const string Results = "Docs/Development/Week14/drawing-benchmark.csv";
        private const string StressResults = "Docs/Development/Week14/drawing-stress.csv";
        private const string ResultHeader = "size,width,height,mode,repeats,strokes,bytes,draw_ms,switch_ms,save_ms,load_ms,roundtrip";

        private enum Mode { Pixel, Vector, Hybrid }

        private sealed class Stroke
        {
            public Color32 Ink;
            public int Radius;
            public bool Erase;
            public Vector2[] Points;

            public void Render(MapDrawingCanvas canvas)
            {
                canvas.BeginStroke();
                foreach (Vector2 point in Points) canvas.PaintAt(point, Ink, Radius, Erase);
                canvas.EndStroke();
            }

            public Stroke Copy() => new Stroke { Ink = Ink, Radius = Radius, Erase = Erase, Points = (Vector2[])Points.Clone() };
        }

        private sealed class Sample
        {
            public long Bytes;
            public double DrawMs, SwitchMs, SaveMs, LoadMs;
        }

        [MenuItem("Tools/Map Drawing/Run drawing mode benchmark")]
        public static void Run() => Run(extraLargeOnly: false);

        [MenuItem("Tools/Map Drawing/Run extra-large benchmark")]
        public static void RunExtraLarge() => Run(extraLargeOnly: true);

        private static void Run(bool extraLargeOnly)
        {
            string temp = Path.GetFullPath(Path.Combine("Temp", "drawing-benchmark-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(temp);
            Mode[] modes = { Mode.Pixel, Mode.Vector, Mode.Hybrid };
            var lines = new List<string> { ResultHeader };
            int textureLimit = SystemInfo.maxTextureSize;
            int stressHeight = (int)(((long)MapDrawingCanvas.Height * textureLimit + MapDrawingCanvas.Width / 2) / MapDrawingCanvas.Width);
            var sizes = extraLargeOnly ? new[] { (name: "ExtraLarge", width: textureLimit, height: stressHeight) } : new[] { (name: "Small", width: 768, height: 512),
                (name: "Medium", width: 1536, height: 1024), (name: "Large", width: MapDrawingCanvas.Width, height: MapDrawingCanvas.Height) };
            foreach (var size in sizes)
            {
                if (Math.Max(size.width, size.height) > textureLimit)
                    throw new InvalidOperationException($"{size.width}×{size.height} exceeds the {textureLimit} pixel texture limit.");
                Debug.Log($"Measuring {size.name} ({size.width}×{size.height}). Texture limit: {textureLimit}.");
                Stroke[] input = CreateInput(size.width, size.height);
                Color32[] expected = RenderReference(size.width, size.height, input);

                var samples = modes.ToDictionary(mode => mode, _ => new List<Sample>(Repeats));
                foreach (Mode mode in modes)
                    Measure(mode, size.width, size.height, input, expected, Path.Combine(temp, $"{size.name}-{mode}-warmup"));
                for (int i = 0; i < Repeats; i++)
                    for (int j = 0; j < modes.Length; j++)
                    {
                        Mode mode = modes[(i + j) % modes.Length];
                        GC.Collect();
                        samples[mode].Add(Measure(mode, size.width, size.height, input, expected, Path.Combine(temp, $"{size.name}-{mode}-{i}")));
                    }

                foreach (Mode mode in modes)
                {
                    List<Sample> values = samples[mode];
                    string header = $"{size.name},{size.width},{size.height},{mode},{Repeats},{StrokeCount},{values[0].Bytes}";
                    string times = FormattableString.Invariant($"{Median(values, s => s.DrawMs):F3},{Median(values, s => s.SwitchMs):F3},{Median(values, s => s.SaveMs):F3},{Median(values, s => s.LoadMs):F3}");
                    lines.Add($"{header},{times},PASS");
                }
            }
            string output = extraLargeOnly ? StressResults : Results;
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllLines(output, lines);
            Debug.Log($"Drawing benchmark passed all pixel comparisons. Results: {Path.GetFullPath(output)}");
        }

        public static void RunBatch()
            => RunBatch(Run);

        public static void RunExtraLargeBatch()
            => RunBatch(RunExtraLarge);

        public static void CaptureScreenshotsBatch()
            => RunBatch(CaptureScreenshots);

        private static void RunBatch(Action run)
        {
            try { run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static void CaptureScreenshots()
        {
            const string destination = "Docs/Development/Week14/drawing-screenshots";
            Directory.CreateDirectory(destination);
            string temp = Path.GetFullPath(Path.Combine("Temp", "drawing-screenshots-" + Guid.NewGuid().ToString("N")));
            int width = MapDrawingCanvas.Width, height = MapDrawingCanvas.Height;
            Stroke[] input = CreateInput(width, height);
            Color32[] expected = RenderReference(width, height, input);

            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            var canvas = GameObject.Find("Map UI").GetComponent<Canvas>();
            var camera = GameObject.Find("Main Camera").GetComponent<Camera>();
            var surface = GameObject.Find("Drawing Surface").GetComponent<RawImage>();
            var status = GameObject.Find("Tool Status").GetComponent<Text>();
            var painter = UnityEngine.Object.FindFirstObjectByType<MapPainter>();
            var target = new RenderTexture(1440, 900, 24);
            try
            {
                if (!target.Create()) throw new InvalidOperationException("Could not create the screenshot render target.");
                camera.orthographic = true;
                camera.targetTexture = target;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1;
                surface.enabled = true;
                painter.SelectDraw();
                Canvas.ForceUpdateCanvases();
                painter.FitMap();
                foreach (Mode mode in new[] { Mode.Pixel, Mode.Vector, Mode.Hybrid })
                {
                    string name = mode.ToString().ToLowerInvariant();
                    string label = mode == Mode.Pixel ? "픽셀" : mode == Mode.Vector ? "벡터" : "혼합";
                    Measure(mode, width, height, input, expected, Path.Combine(temp, name), restored =>
                    {
                        surface.texture = restored;
                        status.text = $"비교 실험 · {label} 복원";
                        AdventureUiChecks.Capture(camera, target, Path.Combine(destination, name + ".png"));
                        surface.texture = null;
                    });
                }
                Debug.Log("Captured three game-map screenshots after verifying their restored pixels.");
            }
            finally
            {
                camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        private static Color32[] RenderReference(int width, int height, Stroke[] strokes)
        {
            using var canvas = new MapDrawingCanvas(width, height);
            foreach (Stroke stroke in strokes) stroke.Render(canvas);
            return canvas.Texture.GetPixels32();
        }

        private static Stroke[] CreateInput(int width, int height)
        {
            var input = new Stroke[StrokeCount];
            for (int i = 0; i < input.Length; i++)
            {
                bool erase = i % 5 == 4;
                var points = new Vector2[PointCount];
                for (int p = 0; p < points.Length; p++)
                {
                    if (erase) { points[p] = input[i - 1].Points[p] + new Vector2((p - 4) * width / 1000f, 0); continue; }
                    float x = 0.08f + i % 5 * 0.17f + p * 0.014f;
                    float y = 0.10f + i / 5 * 0.145f + 0.028f * Mathf.Sin(p * 0.73f + i);
                    points[p] = new Vector2(x * width, y * height);
                }
                var ink = new Color32((byte)(36 + i * 11 % 150), (byte)(54 + i * 7 % 140), 164, 255);
                input[i] = new Stroke { Ink = ink, Radius = Mathf.RoundToInt((4 + i % 3) * width / 768f), Erase = erase, Points = points };
            }
            return input;
        }

        private static Sample Measure(Mode mode, int width, int height, Stroke[] input, Color32[] expected, string folder,
            Action<Texture2D> capture = null)
        {
            Directory.CreateDirectory(folder);
            string png = Path.Combine(folder, "drawing.png");
            string vector = Path.Combine(folder, "drawing.ink.gz");
            var sample = new Sample();
            var recorded = new List<Stroke>();
            var clock = new Stopwatch();
            byte[] checkpoint = null;
            bool vectorActive = mode != Mode.Pixel;
            using (var canvas = new MapDrawingCanvas(width, height))
            {
                for (int i = 0; i < input.Length; i++)
                {
                    if (mode == Mode.Hybrid && i > 0 && i % BatchLength == 0)
                    {
                        clock.Restart();
                        vectorActive = !vectorActive;
                        if (vectorActive) checkpoint = canvas.Texture.EncodeToPNG();
                        else { checkpoint = null; recorded.Clear(); } // The live raster already has all preceding strokes.
                        sample.SwitchMs += clock.Elapsed.TotalMilliseconds;
                    }
                    clock.Restart();
                    input[i].Render(canvas);
                    if (vectorActive) recorded.Add(input[i].Copy());
                    sample.DrawMs += clock.Elapsed.TotalMilliseconds;
                }

                clock.Restart();
                if (mode == Mode.Pixel)
                {
                    if (!canvas.TrySave(png, out string error)) throw new IOException(error);
                }
                else
                {
                    if (checkpoint != null) File.WriteAllBytes(png, checkpoint);
                    SaveStrokes(vector, width, height, recorded);
                }
                sample.SaveMs = clock.Elapsed.TotalMilliseconds;
                if (!SamePixels(expected, canvas.Texture.GetPixels32())) throw new InvalidOperationException($"{mode} changed the input image.");
            }

            if (File.Exists(png)) sample.Bytes += new FileInfo(png).Length;
            if (File.Exists(vector)) sample.Bytes += new FileInfo(vector).Length;
            clock.Restart();
            using (var restored = new MapDrawingCanvas(width, height))
            {
                if (mode != Mode.Vector && !restored.TryLoad(png, out _, out string error)) throw new IOException(error);
                if (mode != Mode.Pixel) LoadStrokes(vector, restored);
                sample.LoadMs = clock.Elapsed.TotalMilliseconds;
                if (!SamePixels(expected, restored.Texture.GetPixels32())) throw new InvalidOperationException($"{mode} did not restore the same pixels.");
                capture?.Invoke(restored.Texture);
            }
            return sample;
        }

        private static void SaveStrokes(string path, int width, int height, List<Stroke> strokes)
        {
            using var file = File.Create(path);
            using var zip = new GZipStream(file, CompressionLevel.Optimal);
            using var writer = new BinaryWriter(zip);
            writer.Write(FileSignature);
            writer.Write(width);
            writer.Write(height);
            writer.Write(strokes.Count);
            foreach (Stroke stroke in strokes)
            {
                writer.Write(stroke.Ink.r); writer.Write(stroke.Ink.g); writer.Write(stroke.Ink.b); writer.Write(stroke.Ink.a);
                writer.Write(stroke.Radius);
                writer.Write(stroke.Erase);
                writer.Write(stroke.Points.Length);
                foreach (Vector2 point in stroke.Points) { writer.Write(point.x); writer.Write(point.y); }
            }
        }

        private static void LoadStrokes(string path, MapDrawingCanvas canvas)
        {
            using var file = File.OpenRead(path);
            using var zip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new BinaryReader(zip);
            if (reader.ReadInt32() != FileSignature || reader.ReadInt32() != canvas.PixelWidth || reader.ReadInt32() != canvas.PixelHeight)
                throw new InvalidDataException("Invalid stroke file header.");
            int count = reader.ReadInt32();
            if (count < 1 || count > StrokeCount) throw new InvalidDataException("Invalid stroke count.");
            for (int i = 0; i < count; i++)
            {
                var ink = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
                int radius = reader.ReadInt32();
                bool erase = reader.ReadBoolean();
                int points = reader.ReadInt32();
                if (points != PointCount) throw new InvalidDataException("Invalid point count.");
                canvas.BeginStroke();
                for (int p = 0; p < points; p++) canvas.PaintAt(new Vector2(reader.ReadSingle(), reader.ReadSingle()), ink, radius, erase);
                canvas.EndStroke();
            }
        }

        private static bool SamePixels(Color32[] a, Color32[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) return false;
            return true;
        }

        private static double Median(List<Sample> samples, Func<Sample, double> selector)
            => samples.Select(selector).OrderBy(value => value).ElementAt(samples.Count / 2);
    }
}
