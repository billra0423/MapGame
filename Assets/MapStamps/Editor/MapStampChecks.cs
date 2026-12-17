using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapGame.MapStamps.Editor
{
    public static class MapStampChecks
    {
        private static readonly List<string> passed = new List<string>();
        private static readonly List<string> failed = new List<string>();
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private static string directory;

        [MenuItem("Tools/Map Stamps/Run checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play mode before stamp checks.");
            directory = Path.GetFullPath("Temp/MapStampChecks/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            passed.Clear(); failed.Clear();
            Check("six kinds replacement removal and independent undo", CheckDocument);
            Check("all 150 cells validate and serialize deterministically", CheckCapacityAndValidation);
            Check("stamp JSON roundtrip and invalid files stay protected", CheckStore);
            Check("controller edits autosave and undo survive reload", CheckControllerPersistence);
            Check("failed writes retain edited state for retry", CheckFailedSave);
            Check("corrupt startup protects original and explicit valid reload recovers", CheckProtectedLoad);
            Check("markers align to cells and remain separate from drawings", CheckMarkerRendering);
            Directory.CreateDirectory("Logs");
            File.WriteAllLines("Logs/map-stamp-result.txt", passed.Select(s => "PASS " + s).Concat(failed.Select(s => "FAIL " + s)));
            if (failed.Count > 0) throw new InvalidOperationException(failed.Count + " map stamp checks failed.");
            Debug.Log(passed.Count + " map stamp checks passed.");
        }

        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
        private static void Check(string name, Action action)
        {
            try { action(); passed.Add(name); }
            catch (Exception error) { failed.Add(name + ": " + error); Debug.LogError("FAIL " + name + ": " + error); }
        }
        private static void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
        private static string PathFor(string name) => Path.Combine(directory, name + ".json");

        private static void CheckDocument()
        {
            var document = new MapStampDocument();
            foreach (MapStampKind kind in Enum.GetValues(typeof(MapStampKind)))
                Require(document.TryPlace((int)kind, 1, kind), "A stamp kind could not be placed.");
            Require(document.Count == 6 && !document.TryPlace(0, 1, MapStampKind.Combat), "Duplicate stamp created a second entry.");
            Require(document.TryPlace(0, 1, MapStampKind.Complete) && document.Count == 6, "Replacement appended instead of replacing.");
            Require(document.TryRemove(0, 1) && document.Count == 5 && document.TryUndo()
                && document.GetAt(0, 1) == MapStampKind.Complete && document.TryUndo()
                && document.GetAt(0, 1) == MapStampKind.Combat, "Remove/replace undo lost the previous stamp.");
            Require(!document.TryPlace(-1, 1, MapStampKind.Combat) && !document.TryPlace(0, 11, MapStampKind.Combat)
                && !document.TryPlace(0, 1, (MapStampKind)99), "Invalid placement mutated the document.");
        }

        private static void CheckCapacityAndValidation()
        {
            var document = new MapStampDocument();
            for (int row = 1; row <= 10; row++) for (int column = 0; column < 15; column++)
                Require(document.TryPlace(column, row, MapStampKind.Resource), "A valid map cell rejected its stamp.");
            Require(document.Count == 150 && document.Snapshot().Count == 150, "The grid did not retain exactly one mark per cell.");
            var copy = document.Snapshot(); copy[0].kind = MapStampKind.Danger;
            Require(document.GetAt(0, 1) == MapStampKind.Resource, "Snapshot leaked live model records.");
            foreach (var invalid in new[] {
                new List<MapStampRecord> { new MapStampRecord { column = 15, row = 1 } },
                new List<MapStampRecord> { new MapStampRecord { column = 0, row = 0 } },
                new List<MapStampRecord> { new MapStampRecord { column = 0, row = 1, kind = (MapStampKind)999 } },
                new List<MapStampRecord> { new MapStampRecord { row = 1 }, new MapStampRecord { row = 1 } }
            }) Require(!MapStampDocument.TryRestore(invalid, out _, out _), "Invalid serialized stamp records were accepted.");
        }

        private static void CheckStore()
        {
            string path = PathFor("store");
            var document = new MapStampDocument();
            document.TryPlace(14, 10, MapStampKind.Rest);
            Require(MapStampStore.TrySave(path, document, out string error), error);
            Require(MapStampStore.TryLoad(path, out MapStampDocument restored, out error) && restored.GetAt(14, 10) == MapStampKind.Rest, error);
            foreach (string invalid in new[] { "{}", "{", "null", "{\"format\":\"map-game-stamps\",\"version\":99,\"stamps\":[]}" })
            {
                File.WriteAllText(path, invalid);
                Require(!MapStampStore.TryLoad(path, out _, out _) && !MapStampStore.TrySave(path, document, out _)
                    && File.ReadAllText(path) == invalid, "Invalid file was loaded or overwritten.");
            }
        }

        private static MapStampController Controller(string path, out GameObject owner)
        {
            owner = new GameObject("Temporary stamp controller");
            owner.SetActive(false);
            var controller = owner.AddComponent<MapStampController>();
            controller.PersistencePath = path;
            Require(controller.TryLoadStamps(out string error), error);
            return controller;
        }

        private static void CheckControllerPersistence()
        {
            string path = PathFor("controller");
            var controller = Controller(path, out GameObject owner);
            try
            {
                controller.SelectStamp((int)MapStampKind.Treasure);
                Require(controller.TryPlaceAtCell(4, 5) && !controller.IsDirty && File.Exists(path), "A placement was not saved.");
                controller.SelectStamp((int)MapStampKind.Complete);
                Require(controller.TryPlaceAtCell(4, 5) && controller.TryUndo() && controller.GetAt(4, 5) == MapStampKind.Treasure,
                    "Controller replacement undo failed.");
                Require(controller.TryRemoveAtCell(4, 5) && controller.TryUndo() && controller.StampCount == 1, "Controller delete undo failed.");
                Require(controller.TryLoadStamps(out string error) && controller.GetAt(4, 5) == MapStampKind.Treasure && !controller.CanUndo, error);
                Set(controller, "document", null);
                Require(controller.StampCount == 1 && controller.GetAt(4, 5) == MapStampKind.Treasure,
                    "A managed owner reload forgot already-saved annotations.");
                Require(controller.TryPlaceAtCell(5, 5) && controller.StampCount == 2
                    && MapStampStore.TryLoad(path, out MapStampDocument loaded, out error) && loaded.GetAt(4, 5) == MapStampKind.Treasure,
                    "The first placement after managed reload overwrote previous saved annotations. " + error);
            }
            finally { Object.DestroyImmediate(owner); }
        }

        private static void CheckFailedSave()
        {
            string path = PathFor("locked");
            var controller = Controller(path, out GameObject owner);
            try
            {
                Require(controller.TryPlaceAtCell(0, 1), "Initial placement failed.");
                string original = File.ReadAllText(path);
                using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    controller.SelectStamp((int)MapStampKind.Danger);
                    Require(controller.TryPlaceAtCell(1, 2) && controller.IsDirty && controller.GetAt(1, 2) == MapStampKind.Danger,
                        "Failed save discarded the visible annotation.");
                }
                Require(File.ReadAllText(path) == original, "A failed replacement changed the last saved file.");
                Set(controller, "document", null);
                Require(controller.IsDirty && controller.StampCount == 2 && controller.GetAt(1, 2) == MapStampKind.Danger,
                    "A managed owner reload discarded unsaved annotations after a failed write.");
                Require(controller.TrySaveStamps(out string error) && !controller.IsDirty, error);
                Require(MapStampStore.TryLoad(path, out MapStampDocument loaded, out error) && loaded.Count == 2, error);
            }
            finally { Object.DestroyImmediate(owner); }
        }

        private static void CheckProtectedLoad()
        {
            string path = PathFor("protected");
            File.WriteAllText(path, "{ not valid JSON");
            var owner = new GameObject("Temporary protected stamp controller"); owner.SetActive(false);
            try
            {
                var controller = owner.AddComponent<MapStampController>(); controller.PersistencePath = path;
                Require(!controller.TryLoadStamps(out _) && controller.IsSaveBlocked, "Corrupt startup did not protect saving.");
                Require(controller.TryPlaceAtCell(2, 3) && controller.IsDirty && !controller.TrySaveStamps(out _)
                    && File.ReadAllText(path) == "{ not valid JSON", "A later edit overwrote the corrupt original.");
                File.WriteAllText(path, "{\"format\":\"map-game-stamps\",\"version\":1,\"stamps\":[]}");
                Require(controller.TryLoadStamps(out string error) && !controller.IsSaveBlocked && controller.StampCount == 0, error);
                Require(controller.TryPlaceAtCell(2, 3) && !controller.IsDirty, "A valid explicit reload did not restore saving.");
            }
            finally { Object.DestroyImmediate(owner); }
        }

        private static void CheckMarkerRendering()
        {
            var controller = Controller(PathFor("markers"), out GameObject owner);
            var board = new GameObject("Temporary stamp board", typeof(RectTransform)).GetComponent<RectTransform>();
            var layer = new GameObject("Stamp Layer", typeof(RectTransform)).GetComponent<RectTransform>(); layer.SetParent(board, false);
            var template = new GameObject("Stamp Template", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>(); template.SetParent(layer, false);
            var text = new GameObject("Stamp Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>(); text.transform.SetParent(template, false);
            template.gameObject.SetActive(false);
            try
            {
                Set(controller, "mapBoard", board); Set(controller, "stampLayer", layer); Set(controller, "markerTemplate", template);
                controller.SelectStamp((int)MapStampKind.Rest);
                Require(controller.TryPlaceAtCell(14, 10), "Rendering placement failed.");
                var marker = layer.Find("Stamp Cell 149").GetComponent<RectTransform>();
                Require(Vector2.Distance(marker.anchorMin, new Vector2(14.5f / 15f, 0.05f)) < 0.0001f
                    && marker.anchorMin == marker.anchorMax && marker.anchoredPosition == Vector2.zero,
                    "The marker did not use the map cell center.");
                Require(marker.GetComponentInChildren<Text>().text.Contains("휴식")
                    && marker.GetComponentsInChildren<Graphic>(true).All(graphic => !graphic.raycastTarget),
                    "The marker did not label its kind or blocked map clicks.");
                board.localScale = new Vector3(3, 3, 1);
                Require(marker.parent == layer && layer.parent == board, "Zoom detached the stamp layer from the board.");
                Require(controller.TryRemoveAtCell(14, 10) && !marker.gameObject.activeSelf && controller.TryUndo() && marker.gameObject.activeSelf,
                    "Remove/undo did not reuse its marker correctly.");
            }
            finally { Object.DestroyImmediate(owner); Object.DestroyImmediate(board.gameObject); }
        }

        private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Fields).SetValue(owner, value);
    }
}
