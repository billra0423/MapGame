using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace MapGame.MapStamps
{
    public sealed class MapStampController : MonoBehaviour
    {
        [SerializeField] private MapPainter mapPainter;
        [SerializeField] private RectTransform mapBoard;
        [SerializeField] private RectTransform markerTemplate;
        [SerializeField] private RectTransform stampLayer;
        [SerializeField] private Text statusLabel;
        [SerializeField] private Sprite[] icons;
        // Keep unsaved annotations across a script reload, including failed writes.
        [SerializeField, HideInInspector] private List<MapStampRecord> retainedStamps = new List<MapStampRecord>();
        [SerializeField, HideInInspector] private bool retainedDirty;
        [SerializeField, HideInInspector] private bool saveBlocked;
        private MapStampDocument document;
        private string storagePath;
        private float retryAt;
        private readonly Dictionary<int, RectTransform> markers = new Dictionary<int, RectTransform>();
        public string PersistencePath
        {
            get => string.IsNullOrEmpty(storagePath) ? Path.Combine(Application.persistentDataPath, "map-stamps.json") : storagePath;
            set => storagePath = value;
        }
        public MapStampKind SelectedKind { get; private set; }
        public bool RemoveMode { get; private set; }
        public string Status { get; private set; } = "도장을 골라 지도에 표시하세요.";
        public int StampCount => Document.Count;
        public bool IsDirty => retainedDirty;
        public bool IsSaveBlocked => saveBlocked;
        public bool CanUndo => Document.CanUndo;
        private MapStampDocument Document { get { EnsureDocument(); return document; } }

        private void Start()
        {
            if (retainedDirty) { EnsureDocument(); RenderStamps(); }
            else LoadStamps();
        }

        private void Update()
        {
            if (retainedDirty && !saveBlocked && Time.unscaledTime >= retryAt) TrySaveStamps(out _);
        }
        private void OnApplicationPause(bool paused) { if (paused) Flush(); }
        private void OnApplicationFocus(bool focused) { if (!focused) Flush(); }
        private void OnDisable() { Flush(); }
        private void Flush()
        { if (Application.isPlaying && retainedDirty && !saveBlocked) TrySaveStamps(out _); }

        private void EnsureDocument()
        {
            if (document != null) return;
            // Hot reload also discards a successfully saved managed document. Keep
            // every serialized annotation, not just edits waiting for a retry.
            if (MapStampDocument.TryRestore(retainedStamps, out MapStampDocument restored, out _)) document = restored;
            else document = new MapStampDocument();
        }

        public MapStampKind? GetAt(int column, int row) => Document.GetAt(column, row);

        public void SelectStamp(int kind)
        {
            if (!Enum.IsDefined(typeof(MapStampKind), kind)) return;
            SelectedKind = (MapStampKind)kind;
            RemoveMode = false;
            if (mapPainter != null) mapPainter.SelectStampMode();
            SetStatus(Label(SelectedKind) + " 도장 · 지도 칸을 눌러 표시하세요.");
        }

        public void SelectRemove()
        {
            RemoveMode = true;
            if (mapPainter != null) mapPainter.SelectStampMode();
            SetStatus("도장 지우기 · 지울 칸을 눌러 주세요.");
        }

        public bool TryPlaceAtCell(int column, int row)
        {
            if (!Document.TryPlace(column, row, SelectedKind)) return false;
            Changed();
            return true;
        }

        public bool TryRemoveAtCell(int column, int row)
        {
            if (!Document.TryRemove(column, row)) return false;
            Changed();
            return true;
        }

        public bool TryUndo()
        {
            if (!Document.TryUndo()) return false;
            Changed();
            return true;
        }

        public void UndoStamp() { TryUndo(); }
        public void SaveStamps() { TrySaveStamps(out _); }
        public void LoadStamps() { TryLoadStamps(out _); }

        private void Changed()
        {
            retainedDirty = true;
            retainedStamps = Document.Snapshot();
            RenderStamps();
            if (Application.isPlaying || !string.IsNullOrEmpty(storagePath)) TrySaveStamps(out _);
            else SetStatus("도장 기록이 변경되었습니다.");
        }

        public bool TrySaveStamps(out string error)
        {
            EnsureDocument();
            if (saveBlocked)
            {
                error = "기존 도장 파일을 보호하고 있습니다. 올바른 파일로 다시 불러와 주세요.";
                SetStatus(error);
                return false;
            }
            if (!MapStampStore.TrySave(PersistencePath, document, out error))
            {
                retainedDirty = true;
                retainedStamps = document.Snapshot();
                retryAt = Time.unscaledTime + 5f;
                SetStatus(error);
                return false;
            }
            retainedDirty = false;
            retainedStamps = document.Snapshot();
            SetStatus("도장 " + document.Count + "개 저장됨 · " + (RemoveMode ? "지우기" : Label(SelectedKind)));
            return true;
        }

        public bool TryLoadStamps(out string error)
        {
            if (!MapStampStore.TryLoad(PersistencePath, out MapStampDocument restored, out error))
            {
                saveBlocked = true;
                EnsureDocument();
                SetStatus(error);
                RenderStamps();
                return false;
            }
            document = restored;
            saveBlocked = false;
            retainedDirty = false;
            retainedStamps = document.Snapshot();
            SetStatus("도장 " + document.Count + "개 · 종류를 고른 뒤 지도에 찍으세요.");
            RenderStamps();
            return true;
        }

        private void SetStatus(string value)
        {
            Status = value;
            if (statusLabel != null) statusLabel.text = value;
        }

        public static string Label(MapStampKind kind)
        {
            switch (kind)
            {
                case MapStampKind.Combat: return "전투";
                case MapStampKind.Danger: return "위험";
                case MapStampKind.Treasure: return "보물";
                case MapStampKind.Resource: return "자원";
                case MapStampKind.Rest: return "휴식";
                case MapStampKind.Complete: return "완료";
                default: return "도장";
            }
        }

        private static string Symbol(MapStampKind kind)
        {
            switch (kind)
            {
                case MapStampKind.Combat: return "X";
                case MapStampKind.Danger: return "!";
                case MapStampKind.Treasure: return "+";
                case MapStampKind.Resource: return "*";
                case MapStampKind.Rest: return "Z";
                default: return "OK";
            }
        }

        public static Color StampColor(MapStampKind kind)
        {
            switch (kind)
            {
                case MapStampKind.Combat: return new Color32(191, 94, 86, 240);
                case MapStampKind.Danger: return new Color32(208, 155, 73, 240);
                case MapStampKind.Treasure: return new Color32(215, 183, 100, 240);
                case MapStampKind.Resource: return new Color32(85, 151, 120, 240);
                case MapStampKind.Rest: return new Color32(100, 138, 177, 240);
                default: return new Color32(77, 133, 117, 240);
            }
        }

        private void RenderStamps()
        {
            if (stampLayer == null || markerTemplate == null || mapBoard == null) return;
            var active = new HashSet<int>();
            foreach (MapStampRecord record in Document.Snapshot())
            {
                int key = (record.row - 1) * MapStampDocument.Columns + record.column;
                active.Add(key);
                if (!markers.TryGetValue(key, out RectTransform marker) || marker == null)
                {
                    string markerName = "Stamp Cell " + key;
                    Transform surviving = stampLayer.Find(markerName);
                    marker = surviving == null ? Instantiate(markerTemplate, stampLayer) : (RectTransform)surviving;
                    marker.name = markerName;
                    markers[key] = marker;
                }
                marker.anchorMin = marker.anchorMax = new Vector2((record.column + 0.5f) / MapStampDocument.Columns,
                    1f - (record.row - 0.5f) / MapStampDocument.Rows);
                marker.anchoredPosition = Vector2.zero;
                marker.gameObject.SetActive(true);
                Image backing = marker.GetComponent<Image>();
                if (backing != null) backing.color = StampColor(record.kind);
                Image icon = null;
                foreach (Image image in marker.GetComponentsInChildren<Image>(true))
                    if (image.name == "Stamp Icon") icon = image;
                Sprite sprite = icons != null && (int)record.kind < icons.Length ? icons[(int)record.kind] : null;
                Color ink = StampColor(record.kind) * 0.65f;
                ink.a = 1f;
                if (icon != null) { icon.sprite = sprite; icon.enabled = sprite != null; icon.color = ink; }
                foreach (Text label in marker.GetComponentsInChildren<Text>(true))
                {
                    label.text = sprite == null ? Symbol(record.kind) + " " + Label(record.kind) : Label(record.kind);
                    if (backing == null) label.color = ink;
                }
                foreach (Graphic graphic in marker.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            }
            // Reconcile surviving native clones after a script reload as well as this owner's cache.
            for (int index = stampLayer.childCount - 1; index >= 0; index--)
            {
                Transform child = stampLayer.GetChild(index);
                if (child == markerTemplate || !child.name.StartsWith("Stamp Cell ", StringComparison.Ordinal)) continue;
                if (!int.TryParse(child.name.Substring(11), out int key) || active.Contains(key)) continue;
                // At most 150 grid clones exist. Reuse hidden cells so remove + undo
                // in the same frame cannot revive an object already queued for Destroy.
                child.gameObject.SetActive(false);
            }
        }
    }
}
