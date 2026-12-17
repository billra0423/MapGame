using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using UnityEngine;

namespace MapGame.Drawing
{
    // Owns drawing data and its texture; scene input and layout stay in the caller.
    public sealed class MapDrawingCanvas : IDisposable
    {
        public const int Width = 3072;
        public const int Height = 2048;
        private const int MaxUndoSteps = 30;
        private static readonly Color32 Clear = new Color32(255, 255, 255, 0);
        private readonly Stack<Dictionary<int, Color32>> undo = new Stack<Dictionary<int, Color32>>();
        private Dictionary<int, Color32> stroke;
        private Color32[] pixels;
        private Vector2? previousPixel;
        private int minX, minY, maxX, maxY;

        public Texture2D Texture { get; private set; }
        public int PixelWidth { get; }
        public int PixelHeight { get; }

        // Rebuild the managed buffer after Unity reloads scripts. The native
        // texture can still contain ink that could not yet be saved to disk.
        public MapDrawingCanvas(Texture2D existingTexture)
        {
            if (existingTexture == null) throw new ArgumentNullException(nameof(existingTexture));
            PixelWidth = existingTexture.width;
            PixelHeight = existingTexture.height;
            pixels = existingTexture.GetPixels32();
            Texture = existingTexture;
        }

        public MapDrawingCanvas(int width = Width, int height = Height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Canvas width must be positive.");
            if (height <= 0 || height > int.MaxValue / width)
                throw new ArgumentOutOfRangeException(nameof(height), "Canvas height must be positive and the pixel count must fit in an array.");
            PixelWidth = width;
            PixelHeight = height;
            Texture = new Texture2D(PixelWidth, PixelHeight, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            pixels = new Color32[PixelWidth * PixelHeight];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Clear;
            ApplyPixels();
        }

        public void BeginStroke()
        {
            EndStroke();
            stroke = new Dictionary<int, Color32>();
            previousPixel = null;
        }

        public void BreakStroke() => previousPixel = null;

        public void PaintAt(Vector2 point, Color32 color, int penSize, bool erasing)
        {
            if (stroke == null || !IsFinite(point.x) || !IsFinite(point.y)) return;
            point.x = Mathf.Clamp(point.x, 0, PixelWidth - 1);
            point.y = Mathf.Clamp(point.y, 0, PixelHeight - 1);
            minX = PixelWidth;
            minY = PixelHeight;
            maxX = maxY = -1;
            int radius = Mathf.Clamp(penSize, 2, 40) * (erasing ? 2 : 1);
            Color32 ink = erasing ? Clear : color;
            if (previousPixel.HasValue)
            {
                Vector2 start = previousPixel.Value;
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, point) / 2f));
                for (int i = 0; i <= steps; i++) Stamp(Vector2.Lerp(start, point, i / (float)steps), radius, ink);
            }
            else Stamp(point, radius, ink);
            previousPixel = point;
            ApplyDirtyPixels();
        }

        public bool EndStroke()
        {
            bool changed = stroke != null && stroke.Count > 0;
            if (changed)
            {
                undo.Push(stroke);
                if (undo.Count > MaxUndoSteps)
                {
                    Dictionary<int, Color32>[] history = undo.ToArray();
                    undo.Clear();
                    for (int i = MaxUndoSteps - 1; i >= 0; i--) undo.Push(history[i]);
                }
            }
            stroke = null;
            previousPixel = null;
            return changed;
        }

        public bool Undo()
        {
            EndStroke();
            if (undo.Count == 0) return false;
            foreach (KeyValuePair<int, Color32> changed in undo.Pop()) pixels[changed.Key] = changed.Value;
            ApplyPixels();
            return true;
        }

        // A failed or unsupported load leaves the current canvas intact.
        public bool TryLoad(string path, out bool migrated, out string error)
        {
            migrated = false;
            error = null;
            if (!File.Exists(path)) return false;
            Texture2D loaded = null;
            try
            {
                loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(loaded, File.ReadAllBytes(path), false))
                {
                    error = "The saved drawing is not a supported image.";
                    return false;
                }
                Color32[] restored;
                if (loaded.width == PixelWidth && loaded.height == PixelHeight) restored = loaded.GetPixels32();
                else if (PixelWidth == Width && PixelHeight == Height && loaded.width == Height && loaded.height == Height)
                {
                    restored = new Color32[PixelWidth * PixelHeight];
                    for (int i = 0; i < restored.Length; i++) restored[i] = Clear;
                    Color32[] legacy = loaded.GetPixels32();
                    for (int y = 0; y < Height; y++) Array.Copy(legacy, y * Height, restored, y * PixelWidth, Height);
                    migrated = true;
                }
                else
                {
                    error = "The saved drawing has unsupported dimensions.";
                    return false;
                }
                pixels = restored;
                stroke = null;
                previousPixel = null;
                undo.Clear();
                ApplyPixels();
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { DestroyTexture(loaded); }
        }

        // Replace only after the complete PNG has been written beside the destination.
        public bool TrySave(string path, out string error)
        {
            error = null;
            string temporary = null;
            try
            {
                string destination = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllBytes(temporary, Texture.EncodeToPNG());
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally
            {
                if (temporary != null && File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public void Dispose()
        {
            DestroyTexture(Texture);
            Texture = null;
            pixels = null;
            stroke = null;
            undo.Clear();
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void Stamp(Vector2 center, int radius, Color32 ink)
        {
            int cx = Mathf.RoundToInt(center.x), cy = Mathf.RoundToInt(center.y);
            for (int y = Mathf.Max(0, cy - radius); y <= Mathf.Min(PixelHeight - 1, cy + radius); y++)
                for (int x = Mathf.Max(0, cx - radius); x <= Mathf.Min(PixelWidth - 1, cx + radius); x++)
                {
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > radius * radius) continue;
                    int index = y * PixelWidth + x;
                    Color32 previous = pixels[index];
                    if (previous.r == ink.r && previous.g == ink.g && previous.b == ink.b && previous.a == ink.a) continue;
                    if (!stroke.ContainsKey(index)) stroke.Add(index, previous);
                    pixels[index] = ink;
                    minX = Mathf.Min(minX, x);
                    minY = Mathf.Min(minY, y);
                    maxX = Mathf.Max(maxX, x);
                    maxY = Mathf.Max(maxY, y);
                }
        }

        private void ApplyPixels()
        {
            Texture.SetPixels32(pixels);
            Texture.Apply(false);
        }

        private void ApplyDirtyPixels()
        {
            if (maxX < minX) return;
            int width = maxX - minX + 1, height = maxY - minY + 1;
            if (Texture.format == TextureFormat.RGBA32)
            {
                NativeArray<Color32> texturePixels = Texture.GetPixelData<Color32>(0);
                for (int y = minY; y <= maxY; y++)
                {
                    int start = y * PixelWidth + minX;
                    NativeArray<Color32>.Copy(pixels, start, texturePixels, start, width);
                }
            }
            else
            {
                var region = new Color32[width * height];
                for (int y = 0; y < height; y++)
                    Array.Copy(pixels, (minY + y) * PixelWidth + minX, region, y * width, width);
                Texture.SetPixels32(minX, minY, width, height, region);
            }
            Texture.Apply(false);
        }

        private static void DestroyTexture(Texture2D texture)
        {
            if (texture == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
            else UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}
