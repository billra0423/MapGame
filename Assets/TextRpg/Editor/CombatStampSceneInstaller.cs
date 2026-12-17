using System;
using System.Linq;
using MapGame.MapStamps;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    public static class CombatStampSceneInstaller
    {
        private static Font font;
        private static Color Cream => new Color32(239, 223, 188, 255);
        private static Transform Find(string name) => Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
            FindObjectsSortMode.None).First(t => t.name == name && t.gameObject.scene.IsValid());

        [MenuItem("Tools/Text RPG/Install combat and map stamps")]
        public static void Install()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Sprite[] icons = MapStampIconBuilder.Build();
            CreateCombatContent();
            EditorSceneManager.OpenScene("Assets/Scenes/Map.unity", OpenSceneMode.Single);
            font = AssetDatabase.LoadAssetAtPath<Font>("Assets/MapUI/MapKorean.ttf");
            InstallCombatPanel();
            InstallStamps(icons);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            if (!EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene())) throw new InvalidOperationException("Cannot save combat/stamp controls.");
            AssetDatabase.SaveAssets();
            Debug.Log("Combat events and state stamps installed in Map scene.");
        }

        public static void InstallBatch()
        {
            try { Install(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static void CreateCombatContent()
        {
            var wolf = Combat("Forest Wolf", "숲길의 굶주린 늑대", "회색 늑대", 42, 9, 2, 3,
                "숲길을 가로막은 늑대가 몸을 낮추고 다가온다. 발자국을 살피던 사이 퇴로가 좁아졌다.\n\n정면에서 공격하거나, 방어로 자세를 가다듬고 기술을 사용할 수 있다. 무리하게 싸우기 어렵다면 도주를 시도하자.",
                "늑대를 물리치고 숲길을 확보했다. 힘이 1 올랐고 날고기 2개를 얻었다. 숨을 고르며 체력 6을 회복했다.",
                "bg_forest_clearing_day_v001.png", 6, 0, RpgStat.Strength, "Raw Meat.asset", 2);
            var bandit = Combat("Roadside Bandit", "길목을 점거한 도적", "길목의 도적", 60, 12, 4, 5,
                "길을 막은 도적이 낡은 검을 빼든다. 수풀 뒤에 숨겨 둔 보급품이 보인다.\n\n상대는 재빠르지만 방어로 공격을 흘리고 빈틈을 만들 수 있다. 체력과 집중을 살피며 다음 행동을 고르자.",
                "도적을 제압하고 보급품을 회수했다. 민첩이 1 올랐고 밧줄 1개를 얻었다. 체력 8을 회복했다.",
                "bg_river_day_v001.png", 8, 0, RpgStat.Agility, "Rope.asset", 1);
            var guardian = Combat("Stone Guardian", "유적의 돌 수호자", "돌 수호자", 90, 16, 8, 2,
                "유적 입구의 석상이 천천히 몸을 일으킨다. 돌로 된 팔이 바닥을 긁으며 통로를 막는다.\n\n두꺼운 외피에는 평범한 공격보다 기술이 유리하다. 방어로 집중을 회복하고 상대의 강한 반격에 대비하자.",
                "수호자가 멈추고 유적의 문이 열렸다. 지능이 1, 최대 체력이 10 올랐다. 낡은 열쇠 1개를 얻고 체력 15를 회복했다.",
                "bg_cave_day_v001.png", 15, 10, RpgStat.Intelligence, "Old Key.asset", 1);
            var map = AssetDatabase.LoadAssetAtPath<RpgEventMap>("Assets/TextRpg/Examples/Example Event Map.asset");
            Override(map, 2, 2, wolf); Override(map, 6, 4, bandit); Override(map, 11, 8, guardian);
            EditorUtility.SetDirty(map);
            AssetDatabase.SaveAssets();
        }

        private static RpgEvent Combat(string file, string title, string enemy, int hp, int attack, int defense, int agility,
            string narrative, string victory, string background, int heal, int maxHealth, RpgStat growth, string reward, int amount)
        {
            string path = "Assets/TextRpg/Examples/" + file + ".asset";
            var encounter = AssetDatabase.LoadAssetAtPath<RpgEvent>(path);
            if (encounter == null)
            {
                encounter = ScriptableObject.CreateInstance<RpgEvent>();
                AssetDatabase.CreateAsset(encounter, path);
            }
            encounter.persistentId = AssetDatabase.AssetPathToGUID(path);
            encounter.title = title; encounter.narrative = narrative; encounter.repeatable = false;
            encounter.illustrationBackground = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Backgrounds/" + background);
            encounter.combat = new CombatDefinition
            {
                enemyName = enemy, maxHealth = hp, attack = attack, defense = defense, agility = agility, focus = 3,
                victory = new EventOutcome
                {
                    narrative = victory, healthChange = heal, maxHealthChange = maxHealth,
                    stats = new System.Collections.Generic.List<StatChange> { new StatChange { stat = growth, amount = 1 } },
                    rewards = new System.Collections.Generic.List<ItemAmount>
                    { new ItemAmount { item = AssetDatabase.LoadAssetAtPath<RpgItem>("Assets/TextRpg/Examples/" + reward), amount = amount } }
                }
            };
            EditorUtility.SetDirty(encounter);
            return encounter;
        }

        private static void Override(RpgEventMap map, int column, int row, RpgEvent encounter)
        {
            var cell = map.overrides.FirstOrDefault(c => c.column == column && c.row == row);
            if (cell == null) { cell = new CellEvent { column = column, row = row }; map.overrides.Add(cell); }
            cell.encounter = encounter;
        }

        private static void InstallCombatPanel()
        {
            var panel = Object.FindFirstObjectByType<RpgEventPanel>(FindObjectsInactive.Include);
            Transform body = Find("Event Reading Area");
            Remove(body, "Combat Status Panel");
            var frame = Frame("Combat Status Panel", body);
            Stretch(frame.rectTransform, Vector2.zero, new Vector2(0.41f, 0), new Vector2(0, 0), new Vector2(-10, 166));
            Text status = Label("Combat Status", frame.transform, "", 16);
            Stretch(status.rectTransform, Vector2.zero, Vector2.one, new Vector2(12, 8), new Vector2(-12, -8));
            Transform popup = Find("Event Panel");
            Remove(popup, "Combat Flee");
            Button flee = Button("Combat Flee", popup, "도주", panel.FleeCombat);
            flee.gameObject.SetActive(false);
            frame.gameObject.SetActive(false);
            var serialized = new SerializedObject(panel);
            serialized.FindProperty("combatStatusPanel").objectReferenceValue = frame.gameObject;
            serialized.FindProperty("combatStatus").objectReferenceValue = status;
            serialized.FindProperty("combatFleeButton").objectReferenceValue = flee;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var summary = Find("Player Summary").GetComponent<Text>();
            summary.rectTransform.sizeDelta = new Vector2(194, 108);
            summary.fontSize = 14;
        }

        private static void InstallStamps(Sprite[] icons)
        {
            Transform canvas = Find("Map UI");
            var painter = Find("Map Viewport").GetComponent<MapPainter>();
            var board = Find("Map Board").GetComponent<RectTransform>();
            Remove(canvas, "Map Stamp Controller");
            Remove(canvas, "Stamp Palette Controller");
            Remove(canvas, "Stamp Palette");
            Remove(board, "Stamp Layer");
            var holder = Rect("Map Stamp Controller", canvas);
            var stamps = holder.gameObject.AddComponent<MapStampController>();
            var layer = Rect("Stamp Layer", board);
            Stretch(layer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var template = Rect("Stamp Marker Template", layer);
            float stampSize = Mathf.Min(board.rect.width / RpgEventMap.Columns, board.rect.height / RpgEventMap.Rows) * 0.82f;
            template.sizeDelta = new Vector2(stampSize, stampSize);
            var icon = Rect("Stamp Icon", template).gameObject.AddComponent<Image>();
            Stretch(icon.rectTransform, new Vector2(0.14f, 0.36f), new Vector2(0.86f, 0.96f), Vector2.zero, Vector2.zero);
            icon.preserveAspect = true; icon.raycastTarget = false;
            var label = Label("Stamp Label", template, "전투", Mathf.RoundToInt(stampSize * 0.18f));
            label.alignment = TextAnchor.MiddleCenter;
            Stretch(label.rectTransform, new Vector2(0.02f, 0), new Vector2(0.98f, 0.34f), Vector2.zero, Vector2.zero);
            template.gameObject.SetActive(false);
            Find("Player Marker").SetAsLastSibling();
            var paletteHolder = Rect("Stamp Palette Controller", canvas);
            var palette = paletteHolder.gameObject.AddComponent<MapStampPalette>();
            var paper = Frame("Stamp Palette", canvas);
            paper.rectTransform.anchorMin = paper.rectTransform.anchorMax = Vector2.zero;
            paper.rectTransform.pivot = Vector2.zero;
            paper.rectTransform.anchoredPosition = new Vector2(28, 124);
            paper.rectTransform.sizeDelta = new Vector2(356, 246);
            var title = Label("Stamp Palette Title", paper.transform, "상태 도장", 20);
            Top(title.rectTransform, 16, 10, 220, 28);
            Button close = Button("Stamp Palette Close", paper.transform, "닫기", palette.Close);
            Top(close.GetComponent<RectTransform>(), 282, 10, 58, 28);
            string[] names = { "전투", "위험", "보물", "자원", "휴식", "완료" };
            for (int i = 0; i < names.Length; i++)
            {
                var button = Button("Stamp " + ((MapStampKind)i), paper.transform, names[i], null);
                Top(button.GetComponent<RectTransform>(), 16 + i % 3 * 112, 48 + i / 3 * 64, 104, 56);
                var image = Rect("Icon", button.transform).gameObject.AddComponent<Image>();
                image.sprite = icons[i]; image.preserveAspect = true; image.raycastTarget = false;
                Top(image.rectTransform, 8, 10, 34, 34);
                var text = button.GetComponentInChildren<Text>();
                text.alignment = TextAnchor.MiddleRight;
                text.rectTransform.offsetMin = new Vector2(42, 4); text.rectTransform.offsetMax = new Vector2(-8, -4);
                UnityEventTools.AddIntPersistentListener(button.onClick, palette.Choose, i);
            }
            Button remove = Button("Stamp Remove", paper.transform, "도장 지우기", palette.Remove);
            Top(remove.GetComponent<RectTransform>(), 16, 184, 104, 34);
            Button undo = Button("Stamp Undo", paper.transform, "도장 되돌리기", palette.Undo);
            Top(undo.GetComponent<RectTransform>(), 128, 184, 104, 34);
            Button save = Button("Stamp Save", paper.transform, "도장 저장", palette.Save);
            Top(save.GetComponent<RectTransform>(), 240, 184, 100, 34);
            var footer = Label("Stamp Palette Hint", paper.transform, "도장을 고른 뒤 지도 칸을 누르세요.", 12);
            Top(footer.rectTransform, 16, 222, 324, 20);
            Transform toolbar = Find("Adventure Toolbar");
            Remove(toolbar, "Stamp Palette Toggle");
            Remove(toolbar, "Stamp Save Status");
            Button toggle = Button("Stamp Palette Toggle", toolbar, "상태 도장", palette.Toggle);
            Bottom(toggle.GetComponent<RectTransform>(), 12, 10, 120, 34);
            Text saveStatus = Label("Stamp Save Status", toolbar, "도장을 골라 기록하세요.", 13);
            Bottom(saveStatus.rectTransform, 1002, 8, 232, 36);
            var toolStatus = Find("Tool Status").GetComponent<RectTransform>();
            toolStatus.sizeDelta = new Vector2(340, toolStatus.sizeDelta.y);
            var binding = new SerializedObject(stamps);
            Bind(binding, "mapPainter", painter); Bind(binding, "mapBoard", board); Bind(binding, "stampLayer", layer);
            Bind(binding, "markerTemplate", template); Bind(binding, "statusLabel", saveStatus);
            var spriteList = binding.FindProperty("icons"); spriteList.arraySize = icons.Length;
            for (int i = 0; i < icons.Length; i++) spriteList.GetArrayElementAtIndex(i).objectReferenceValue = icons[i];
            binding.ApplyModifiedPropertiesWithoutUndo();
            var painterBinding = new SerializedObject(painter); Bind(painterBinding, "stampController", stamps); painterBinding.ApplyModifiedPropertiesWithoutUndo();
            var paletteBinding = new SerializedObject(palette);
            Bind(paletteBinding, "palette", paper.gameObject); Bind(paletteBinding, "stamps", stamps);
            Bind(paletteBinding, "mapPainter", painter); Bind(paletteBinding, "openButton", toggle); paletteBinding.ApplyModifiedPropertiesWithoutUndo();
            paper.gameObject.SetActive(false);
            Find("Notebook Modal").SetAsLastSibling();
        }

        private static void Bind(SerializedObject target, string name, Object value) { target.FindProperty(name).objectReferenceValue = value; }
        private static void Remove(Transform parent, string name) { var child = parent.Find(name); if (child != null) Object.DestroyImmediate(child.gameObject); }
        private static RectTransform Rect(string name, Transform parent)
        { var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer }; go.transform.SetParent(parent, false); return (RectTransform)go.transform; }
        private static Image Frame(string name, Transform parent)
        { var image = Rect(name, parent).gameObject.AddComponent<Image>(); image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/panel_navy.png"); image.type = Image.Type.Sliced; return image; }
        private static Text Label(string name, Transform parent, string text, int size)
        { var label = Rect(name, parent).gameObject.AddComponent<Text>(); label.font = font; label.fontSize = size; label.color = Cream; label.text = text; label.raycastTarget = false; label.alignment = TextAnchor.UpperLeft; return label; }
        private static Button Button(string name, Transform parent, string text, UnityAction callback)
        {
            var image = Frame(name, parent);
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/button_jade.png");
            var button = image.gameObject.AddComponent<Button>(); button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var label = Label(name + " Label", button.transform, text, 14); label.alignment = TextAnchor.MiddleCenter;
            Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(4, 2), new Vector2(-4, -2));
            if (callback != null) UnityEventTools.AddPersistentListener(button.onClick, callback);
            return button;
        }
        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        { rect.anchorMin = min; rect.anchorMax = max; rect.pivot = new Vector2(0.5f, 0.5f); rect.offsetMin = lower; rect.offsetMax = upper; }
        private static void Top(RectTransform rect, float x, float y, float width, float height)
        { rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1); rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height); }
        private static void Bottom(RectTransform rect, float x, float y, float width, float height)
        { rect.anchorMin = rect.anchorMax = Vector2.zero; rect.pivot = Vector2.zero; rect.anchoredPosition = new Vector2(x, y); rect.sizeDelta = new Vector2(width, height); }
    }
}
