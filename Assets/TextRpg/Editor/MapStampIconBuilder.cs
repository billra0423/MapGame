using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MapGame.TextRpg.Editor
{
    // Small code-authored pictograms share the existing UI palette and Point-filtered pixel grid.
    public static class MapStampIconBuilder
    {
        public static Sprite[] Build()
        {
            const string directory = "Assets/Art/Stamps";
            Directory.CreateDirectory(directory);
            string[] names = { "combat", "danger", "treasure", "resource", "rest", "complete" };
            var sprites = new Sprite[names.Length];
            for (int index = 0; index < names.Length; index++)
            {
                var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
                var pixels = new Color32[64 * 64];
                Color32 ink = new Color32(242, 221, 164, 255);
                void Dot(int x, int y, int radius = 1)
                {
                    for (int py = y - radius; py <= y + radius; py++)
                        for (int px = x - radius; px <= x + radius; px++)
                            if (px >= 0 && px < 64 && py >= 0 && py < 64) pixels[py * 64 + px] = ink;
                }
                void Line(int x1, int y1, int x2, int y2, int radius = 1)
                {
                    int steps = Mathf.Max(Mathf.Abs(x2 - x1), Mathf.Abs(y2 - y1));
                    for (int step = 0; step <= steps; step++)
                    {
                        float t = steps == 0 ? 0 : step / (float)steps;
                        Dot(Mathf.RoundToInt(Mathf.Lerp(x1, x2, t)), Mathf.RoundToInt(Mathf.Lerp(y1, y2, t)), radius);
                    }
                }
                void Box(int x1, int y1, int x2, int y2)
                { Line(x1, y1, x2, y1); Line(x2, y1, x2, y2); Line(x2, y2, x1, y2); Line(x1, y2, x1, y1); }
                if (index == 0)
                {
                    Line(16, 13, 47, 48, 2); Line(48, 13, 17, 48, 2);
                    Line(38, 47, 49, 50); Line(49, 50, 48, 39);
                    Line(15, 39, 15, 50); Line(15, 50, 26, 47);
                    Line(10, 20, 23, 9); Line(41, 9, 54, 20);
                }
                else if (index == 1)
                {
                    Line(9, 12, 55, 12, 2); Line(55, 12, 32, 53, 2); Line(32, 53, 9, 12, 2);
                    Line(32, 24, 32, 39, 2); Dot(32, 18, 2);
                }
                else if (index == 2)
                {
                    Box(11, 14, 53, 43); Line(11, 33, 53, 33, 2);
                    Line(18, 43, 22, 50); Line(22, 50, 43, 50); Line(43, 50, 53, 43);
                    Box(28, 25, 36, 36); Line(19, 15, 19, 30); Line(45, 15, 45, 30);
                }
                else if (index == 3)
                {
                    Line(16, 16, 13, 35, 2); Line(13, 35, 29, 50, 2); Line(29, 50, 50, 51, 2);
                    Line(50, 51, 49, 29, 2); Line(49, 29, 33, 15, 2); Line(33, 15, 16, 16, 2);
                    Line(12, 10, 44, 44, 2); Line(24, 23, 21, 37); Line(32, 31, 43, 30);
                }
                else if (index == 4)
                {
                    Line(8, 14, 55, 14, 2); Line(8, 14, 30, 49, 2); Line(30, 49, 55, 14, 2);
                    Line(30, 49, 30, 15); Line(30, 15, 44, 15); Line(30, 30, 44, 15);
                    Line(47, 49, 57, 49); Line(52, 44, 52, 54);
                }
                else
                {
                    for (int degrees = 0; degrees < 360; degrees++)
                    { float angle = degrees * Mathf.Deg2Rad; Dot(32 + Mathf.RoundToInt(Mathf.Cos(angle) * 24), 32 + Mathf.RoundToInt(Mathf.Sin(angle) * 24)); }
                    Line(18, 31, 28, 22, 2); Line(28, 22, 46, 43, 2);
                }
                texture.SetPixels32(pixels);
                texture.Apply();
                string path = directory + "/stamp_" + names[index] + ".png";
                byte[] png = texture.EncodeToPNG();
                if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(png)) File.WriteAllBytes(path, png);
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.filterMode = FilterMode.Point;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.spritePixelsPerUnit = 64;
                importer.SaveAndReimport();
                sprites[index] = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            }
            return sprites;
        }
    }
}
