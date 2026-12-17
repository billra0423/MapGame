using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using MapGame.TextRpg;
using Object = UnityEngine.Object;

namespace MapGame.Art.Editor
{
    // Authors real scene objects; no runtime UI generation or callback replacement.
    public static class AdventureUiBuilder
    {
        const string Root = "Assets/Art/UI/";
        static Color Ink => Hex("382E2C");
        static Color Cream => Hex("EFDFBC");
        static Font font;
        static Transform canvas;
        static GameObject Find(string name) => Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
            FindObjectsSortMode.None).First(t => t.name == name && t.gameObject.scene.IsValid()).gameObject;
        static RectTransform R(string name) => Find(name).GetComponent<RectTransform>();
        static Color Hex(string value) { ColorUtility.TryParseHtmlString("#" + value, out Color c); return c; }

        [MenuItem("Tools/Art/Apply balanced adventure UI")]
        public static void Apply()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            MakeFrame("panel_navy", Hex("292D43"));
            MakeFrame("panel_paper", Hex("D4BE98"));
            MakeFrame("button_paper", Hex("D6BF96"));
            MakeFrame("button_jade", Hex("326E60"));
            MakeFrame("slot_navy", Hex("202534"));
            AssetDatabase.Refresh();
            foreach (string path in Directory.GetFiles("Assets/Art", "*.png", SearchOption.AllDirectories))
                Import(path.Replace('\\', '/'));
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            canvas = Find("Map UI").transform;
            font = AssetDatabase.LoadAssetAtPath<Font>("Assets/MapUI/MapKorean.ttf");

            // Theme all existing buttons first. Keep their persistent callbacks intact.
            foreach (Text text in canvas.GetComponentsInChildren<Text>(true))
            { text.font = font; text.color = Cream; text.raycastTarget = false; }
            foreach (Button button in canvas.GetComponentsInChildren<Button>(true))
                ThemeButton(button);
            var backdrop = Child(canvas, "Adventure Backdrop", "panel_navy");
            Stretch(backdrop.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            backdrop.transform.SetAsFirstSibling(); backdrop.raycastTarget = false;
            var title = Label(canvas, "Adventure Title", "旅  ·  모험 지도", 24, Cream);
            Box(title.rectTransform, 0, 1, 20, -4, 580, 36);
            title.text = "모험 지도  ·  여행자의 기록";

            RectTransform viewport = R("Map Viewport");
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(16, 128); viewport.offsetMax = new Vector2(-360, -48);
            var viewportImage = viewport.GetComponent<Image>();
            if (viewportImage != null) { viewportImage.sprite = Sprite("panel_paper"); viewportImage.type = Image.Type.Sliced; viewportImage.color = Color.white; }
            Image board = R("Map Board").GetComponent<Image>();
            board.sprite = Sprite("parchment"); board.type = Image.Type.Simple; board.color = Color.white;
            Find("Grid Overlay").GetComponent<RawImage>().color = new Color(0.36f, 0.28f, 0.2f, 0.3f);
            foreach (Text t in Find("Grid Overlay").GetComponentsInChildren<Text>(true)) t.color = Ink;

            RectTransform sidebar = R("Sidebar");
            sidebar.anchorMin = new Vector2(1, 0); sidebar.anchorMax = Vector2.one;
            sidebar.pivot = new Vector2(1, 0.5f); sidebar.offsetMin = new Vector2(-344, 128); sidebar.offsetMax = new Vector2(-16, -16);
            SetImage(sidebar.GetComponent<Image>(), "panel_navy");
            Find("Character Title").GetComponent<Text>().text = "モ"; // assigned below with the Korean font
            Find("Character Title").GetComponent<Text>().text = "모험가";
            Find("Bag Title").GetComponent<Text>().text = "소지품";
            Find("Character Name").GetComponent<Text>().text = "여행자";
            // The live summary already includes HP and all four stats; hide the old placeholder labels.
            Find("Character HP").SetActive(false); Find("Character Stats").SetActive(false);
            SetImage(Find("Portrait").GetComponent<Image>(), "slot_navy");
            var avatar = Child(R("Portrait"), "Adventurer Portrait", null);
            Stretch(avatar.rectTransform, Vector2.zero, Vector2.one, new Vector2(4, 4), new Vector2(-4, -4));
            avatar.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Objects/obj_adventurer_v001.png");
            avatar.preserveAspect = true; avatar.raycastTarget = false;
            for (int i = 1; i <= 8; i++)
            {
                SetImage(Find("Bag Slot " + i).GetComponent<Image>(), "slot_navy");
                Find("Bag Item " + i).GetComponent<Text>().color = Cream;
            }
            Find("Tools Title").SetActive(false);
            var sidebarHint = Label(sidebar, "Adventure Sidebar Hint", "지도에 남긴 기록이\n다음 모험의 길잡이가 됩니다.\n\n가방의 물건은 사건 창에서\n직접 골라 사용해 보세요.", 18, Hex("BFAF90"));
            Box(sidebarHint.rectTransform, 0, 1, 20, -342, 288, 154);

            BuildToolbar();
            BuildPopup(viewport);
            ThemeNotebook();
            LinkIllustrations();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            Debug.Log("Balanced adventure UI applied to Map scene.");
        }

        public static void ApplyBatch()
        { try { Apply(); EditorApplication.Exit(0); } catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); } }

        static void BuildToolbar()
        {
            Image toolbar = Child(canvas, "Adventure Toolbar", "panel_navy");
            Stretch(toolbar.rectTransform, Vector2.zero, new Vector2(1, 0), new Vector2(16, 12), new Vector2(-16, 112));
            Move("Notebook Open Button", toolbar.transform, 12, 54, 120, 38, "도감 / 공책");
            Move("Move Mode", toolbar.transform, 140, 54, 80, 38, "이동");
            Move("Draw", toolbar.transform, 228, 54, 80, 38, "그리기");
            Move("Erase", toolbar.transform, 316, 54, 80, 38, "지우개");
            Move("Undo", toolbar.transform, 404, 54, 100, 38, "되돌리기");
            Move("Smaller Brush", toolbar.transform, 140, 10, 80, 34, "펜 −");
            Move("Larger Brush", toolbar.transform, 228, 10, 80, 34, "펜 +");
            Move("Fit Map", toolbar.transform, 316, 10, 100, 34, "지도 전체");
            Move("Grid", toolbar.transform, 424, 10, 100, 34, "격자");
            Move("Center", toolbar.transform, 532, 10, 100, 34, "현재 위치");
            string[] colors = { "263548", "E34B4B", "ED983D", "F1D34F", "43AD69", "418DE0", "9562CE", "FFFFFF" };
            for (int i = 0; i < colors.Length; i++)
            {
                GameObject go = Find("Color #" + colors[i]);
                go.transform.SetParent(toolbar.transform, false); BoxBottom(go.GetComponent<RectTransform>(), 520 + i * 32, 58, 26, 30);
                go.GetComponent<Image>().sprite = null; // preserve exact ink colors, not paper tint
                go.GetComponent<Image>().color = Hex(colors[i]);
                ColorBlock swatch = go.GetComponent<Button>().colors;
                swatch.normalColor = swatch.selectedColor = swatch.highlightedColor = Color.white;
                go.GetComponent<Button>().colors = swatch;
            }
            Move("Zoom Out", toolbar.transform, 792, 54, 50, 38, "−");
            Move("Zoom In", toolbar.transform, 850, 54, 50, 38, "+");
            Move("Save", toolbar.transform, 908, 54, 108, 38, "지도 저장");
            R("Tool Status").SetParent(toolbar.transform, false); BoxBottom(R("Tool Status"), 650, 8, 390, 36);
            Find("Tool Status").GetComponent<Text>().fontSize = 15;
            R("Selected Color").SetParent(toolbar.transform, false); BoxBottom(R("Selected Color"), 1054, 58, 28, 30);
            R("Travel Message").SetParent(R("Sidebar"), false); BoxBottom(R("Travel Message"), 20, 18, 288, 70);
            Find("Travel Message").GetComponent<Text>().fontSize = 17;
            R("Player Position").SetParent(toolbar.transform, false); BoxBottom(R("Player Position"), 1096, 54, 140, 38);
            Find("Player Position").GetComponent<Text>().fontSize = 15;
            SetImage(Find("Move Mode").GetComponent<Image>(), "button_jade");
            Find("Move Mode").GetComponentInChildren<Text>(true).color = Cream;
        }

        static void BuildPopup(RectTransform viewport)
        {
            GameObject popup = Find("Event Panel");
            RectTransform rect = popup.GetComponent<RectTransform>();
            Stretch(rect, Vector2.zero, Vector2.one, new Vector2(8, 8), new Vector2(-8, -8));
            SetImage(popup.GetComponent<Image>(), "panel_paper");
            var popupPaper = Child(rect, "Event Paper Texture", null);
            popupPaper.sprite = Sprite("parchment"); popupPaper.raycastTarget = false;
            Stretch(popupPaper.rectTransform, Vector2.zero, Vector2.one, new Vector2(10, 10), new Vector2(-10, -10));
            popupPaper.transform.SetAsFirstSibling();
            if (popup.GetComponent<EventPopupInput>() == null) popup.AddComponent<EventPopupInput>();
            var input = new SerializedObject(popup.GetComponent<EventPopupInput>());
            input.FindProperty("mapPainter").objectReferenceValue = viewport.GetComponent<MapPainter>();
            input.ApplyModifiedPropertiesWithoutUndo();
            var header = Child(rect, "Event Header Frame", "panel_navy");
            Stretch(header.rectTransform, new Vector2(0, 1), Vector2.one, new Vector2(8, -52), new Vector2(-8, -8));
            R("Event Title").SetAsLastSibling();
            Stretch(R("Event Title"), new Vector2(0, 1), Vector2.one, new Vector2(24, -48), new Vector2(-24, -12));
            Find("Event Title").GetComponent<Text>().fontSize = 25;
            Find("Event Title").GetComponent<Text>().color = Cream;
            var body = NewRect(rect, "Event Reading Area");
            Stretch(body, Vector2.zero, Vector2.one, new Vector2(20, 192), new Vector2(-20, -64));

            var art = Child(body, "Event Illustration Frame", "slot_navy");
            Stretch(art.rectTransform, new Vector2(0, 1), new Vector2(0.41f, 1), new Vector2(0, -176), new Vector2(-10, 0));
            var photo = Child(art.transform, "Event Illustration", null);
            Stretch(photo.rectTransform, Vector2.zero, Vector2.one, new Vector2(8, 8), new Vector2(-8, -8));
            photo.preserveAspect = true; photo.raycastTarget = false;
            var aspect = (photo.GetComponent<AspectRatioFitter>() ?? photo.gameObject.AddComponent<AspectRatioFitter>());
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent; aspect.aspectRatio = 16f / 9f;
            var prop = Child(photo.transform, "Event Illustration Object", null);
            prop.preserveAspect = true; prop.raycastTarget = false;

            RectTransform item = R("Item Use Slot"); item.SetParent(body, false);
            Stretch(item, Vector2.zero, new Vector2(0.41f, 0), new Vector2(0, 0), new Vector2(-10, 166));
            SetImage(item.GetComponent<Image>(), "panel_navy");
            Box(R("Item Slot Title"), 0, 1, 12, -8, 290, 22);
            Box(R("Item Icon Frame"), 0, 1, 12, -36, 40, 40);
            SetImage(Find("Item Icon Frame").GetComponent<Image>(), "slot_navy");
            Stretch(R("Selected Item Icon"), Vector2.zero, Vector2.one, new Vector2(4, 4), new Vector2(-4, -4));
            Stretch(R("Selected Item"), new Vector2(0, 1), Vector2.one, new Vector2(62, -84), new Vector2(-10, -32));
            Find("Selected Item").GetComponent<Text>().fontSize = 14;
            Stretch(R("Use Item"), new Vector2(0, 1), Vector2.one, new Vector2(12, -118), new Vector2(-94, -86));
            Box(R("Clear Item"), 1, 1, -84, -86, 72, 32);
            Find("Clear Item").GetComponentInChildren<Text>(true).text = "해제";
            Find("Use Item").GetComponentInChildren<Text>(true).text = "사용해 보기";
            Stretch(R("Item Use Hint"), new Vector2(0, 1), Vector2.one, new Vector2(12, -164), new Vector2(-12, -124));
            Find("Item Use Hint").GetComponent<Text>().fontSize = 12;

            var scrollImage = Child(body, "Event Narrative Scroll", "panel_paper");
            Stretch(scrollImage.rectTransform, new Vector2(0.42f, 0), Vector2.one, Vector2.zero, Vector2.zero);
            var scroll = (scrollImage.GetComponent<ScrollRect>() ?? scrollImage.gameObject.AddComponent<ScrollRect>());
            var readingPaper = Child(scroll.transform, "Reading Paper Texture", null);
            readingPaper.sprite = Sprite("parchment"); readingPaper.raycastTarget = false;
            Stretch(readingPaper.rectTransform, Vector2.zero, Vector2.one, new Vector2(6, 6), new Vector2(-6, -6));
            readingPaper.transform.SetAsFirstSibling();
            scroll.horizontal = false; scroll.vertical = true; scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true; scroll.scrollSensitivity = 32;
            var clip = NewRect(scroll.transform, "Narrative Viewport");
            Stretch(clip, Vector2.zero, Vector2.one, new Vector2(14, 12), new Vector2(-26, -12));
            if (clip.GetComponent<RectMask2D>() == null) clip.gameObject.AddComponent<RectMask2D>();
            // Viewport receives drags even between glyphs.
            var hit = (clip.GetComponent<Image>() ?? clip.gameObject.AddComponent<Image>()); hit.color = Color.clear; hit.raycastTarget = true;
            Text text = Find("Event Narrative").GetComponent<Text>();
            text.transform.SetParent(clip, false);
            text.rectTransform.anchorMin = new Vector2(0, 1); text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.pivot = new Vector2(0.5f, 1);
            text.rectTransform.anchoredPosition = Vector2.zero; text.rectTransform.sizeDelta = Vector2.zero;
            text.fontSize = 21; text.lineSpacing = 1.35f; text.color = Ink;
            text.alignment = TextAnchor.UpperLeft; text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow; text.supportRichText = false; text.raycastTarget = true;
            var fitter = text.gameObject.GetComponent<ContentSizeFitter>() ?? text.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = clip; scroll.content = text.rectTransform;
            var track = Child(scroll.transform, "Narrative Scrollbar", "slot_navy");
            Stretch(track.rectTransform, new Vector2(1, 0), Vector2.one, new Vector2(-18, 12), new Vector2(-6, -12));
            var handle = Child(track.transform, "Narrative Scroll Handle", "button_jade");
            Stretch(handle.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var bar = (track.GetComponent<Scrollbar>() ?? track.gameObject.AddComponent<Scrollbar>());
            bar.handleRect = handle.rectTransform; bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = bar; scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            for (int i = 0; i < 3; i++)
            {
                var choice = R("Event Choice " + (i + 1));
                Stretch(choice, Vector2.zero, new Vector2(1, 0), new Vector2(20, 120 - i * 48), new Vector2(-20, 162 - i * 48));
                Text label = choice.GetComponentInChildren<Text>(true); label.fontSize = 18; label.color = Ink;
                Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 4), new Vector2(-14, -4));
            }
            Stretch(R("Choice Context"), Vector2.zero, new Vector2(1, 0), new Vector2(22, 166), new Vector2(-180, 188));
            var context = Find("Choice Context").GetComponent<Text>(); context.color = Ink; context.fontSize = 13;
            BoxBottom(R("More Choices"), 0, 166, 140, 24);
            R("More Choices").anchorMin = R("More Choices").anchorMax = new Vector2(1, 0);
            R("More Choices").anchoredPosition = new Vector2(-160, 166);
            Find("More Choices").GetComponentInChildren<Text>(true).fontSize = 12;
            Stretch(R("Continue Exploring"), Vector2.zero, new Vector2(1, 0), new Vector2(20, 24), new Vector2(-20, 68));
            Find("Continue Exploring").GetComponentInChildren<Text>(true).text = "기록을 마치고 계속 탐험";

            var panel = Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);
            var so = new SerializedObject(panel);
            so.FindProperty("narrativeScroll").objectReferenceValue = scroll;
            so.FindProperty("eventIllustration").objectReferenceValue = photo;
            so.FindProperty("eventObject").objectReferenceValue = prop;
            so.FindProperty("defaultIllustration").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Backgrounds/bg_forest_clearing_day_v001.png");
            so.ApplyModifiedPropertiesWithoutUndo();
            popup.SetActive(false);
        }

        static void ThemeNotebook()
        {
            SetImage(Find("Notebook Frame").GetComponent<Image>(), "panel_navy");
            SetImage(Find("Notebook Paper").GetComponent<Image>(), "panel_paper");
        }

        static void LinkIllustrations()
        {
            Sprite forest = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Backgrounds/bg_forest_clearing_day_v001.png");
            Sprite river = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Backgrounds/bg_river_day_v001.png");
            Sprite cave = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Backgrounds/bg_cave_day_v001.png");
            foreach (string guid in AssetDatabase.FindAssets("t:RpgEvent", new[] { "Assets/TextRpg/Examples" }))
            {
                var encounter = AssetDatabase.LoadAssetAtPath<RpgEvent>(AssetDatabase.GUIDToAssetPath(guid));
                if (encounter == null || encounter.illustrationBackground != null) continue;
                string name = encounter.name;
                encounter.illustrationBackground = name.Contains("Cave") ? cave
                    : name.Contains("River") || name.Contains("Bridge") || name.Contains("Waterwheel") || name.Contains("Spring") || name.Contains("Sunken") ? river : forest;
                EditorUtility.SetDirty(encounter);
            }
            var traveler = AssetDatabase.LoadAssetAtPath<RpgEvent>("Assets/TextRpg/Examples/Injured Traveler.asset");
            traveler.illustrationBackground = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Backgrounds/bg_forest_clearing_day_v001.png");
            traveler.illustrationObject = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Objects/obj_traveler_injured_v001.png");
            traveler.illustrationObjectX = 0.62f; traveler.illustrationObjectY = 0.43f; traveler.illustrationObjectSize = 0.8f;
            EditorUtility.SetDirty(traveler);
        }

        static void Move(string name, Transform parent, float x, float y, float w, float h, string label)
        {
            RectTransform rect = R(name); rect.SetParent(parent, false); BoxBottom(rect, x, y, w, h);
            Text text = rect.GetComponentInChildren<Text>(true);
            if (text != null) { text.text = label; text.fontSize = 17; Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(6, 2), new Vector2(-6, -2)); }
        }
        static void ThemeButton(Button button)
        {
            SetImage(button.GetComponent<Image>(), "button_paper");
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white; colors.highlightedColor = Hex("FFF0CE");
            colors.pressedColor = Hex("B79B75"); colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.65f, 0.65f, 0.65f, 0.65f);
            button.colors = colors;
            foreach (Text text in button.GetComponentsInChildren<Text>(true)) text.color = Ink;
        }
        static void SetImage(Image image, string sprite)
        { if (image == null) return; image.sprite = Sprite(sprite); image.type = Image.Type.Sliced; image.color = Color.white; }
        static Sprite Sprite(string name) => AssetDatabase.LoadAssetAtPath<Sprite>(Root + name + ".png");
        static RectTransform NewRect(Transform parent, string name)
        {
            Transform old = parent.Find(name);
            if (old != null) return (RectTransform)old;
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); rect.gameObject.layer = 5; return rect;
        }
        static Image Child(Transform parent, string name, string sprite)
        { var rect = NewRect(parent, name); var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
            if (sprite != null) SetImage(image, sprite); return image; }
        static Text Label(Transform parent, string name, string value, int size, Color color)
        { var rect = NewRect(parent, name); var text = rect.GetComponent<Text>() ?? rect.gameObject.AddComponent<Text>();
            text.font = font; text.text = value; text.fontSize = size; text.color = color; text.raycastTarget = false; return text; }
        static void Stretch(RectTransform rect, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        { rect.anchorMin = min; rect.anchorMax = max; rect.pivot = new Vector2(0.5f, 0.5f); rect.offsetMin = lower; rect.offsetMax = upper; }
        static void Box(RectTransform rect, float ax, float ay, float x, float y, float w, float h)
        { rect.anchorMin = rect.anchorMax = new Vector2(ax, ay); rect.pivot = new Vector2(0, 1); rect.anchoredPosition = new Vector2(x, y); rect.sizeDelta = new Vector2(w, h); }
        static void BoxBottom(RectTransform rect, float x, float y, float w, float h)
        { rect.anchorMin = rect.anchorMax = Vector2.zero; rect.pivot = Vector2.zero; rect.anchoredPosition = new Vector2(x, y); rect.sizeDelta = new Vector2(w, h); }

        static void MakeFrame(string name, Color fill)
        {
            // Native pixel assets: deterministic bevels and corners support exact 9-slicing.
            const int size = 96;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                int d = Mathf.Min(x, y, size - 1 - x, size - 1 - y);
                Color c = fill;
                if (d == 0 || d == 4) c = Hex("191C27");
                else if (d == 1) c = Hex("65503B");
                else if (d == 2) c = Hex("A88A55");
                else if (d == 3) c = Hex("BCA16C");
                else if (d == 5) c = Hex("806B49");
                if ((x < 12 || x >= size - 12) && (y < 12 || y >= size - 12)
                    && (Mathf.Abs((x % 84) - 6) + Mathf.Abs((y % 84) - 6) <= 2)) c = Hex("D5BA80");
                pixels[y * size + x] = c;
            }
            tex.SetPixels32(pixels); tex.Apply(); File.WriteAllBytes(Root + name + ".png", tex.EncodeToPNG()); Object.DestroyImmediate(tex);
        }
        static void Import(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
            importer.filterMode = FilterMode.Point; importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaIsTransparency = true; importer.maxTextureSize = 2048;
            importer.spritePixelsPerUnit = 100;
            importer.spriteBorder = path.Contains("panel_") || path.Contains("button_") || path.Contains("slot_")
                ? new Vector4(12, 12, 12, 12) : Vector4.zero;
            importer.SaveAndReimport();
        }
    }
}

