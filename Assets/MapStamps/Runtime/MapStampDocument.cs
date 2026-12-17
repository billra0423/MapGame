using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace MapGame.MapStamps
{
    public enum MapStampKind { Combat, Danger, Treasure, Resource, Rest, Complete }

    [Serializable]
    public sealed class MapStampRecord
    {
        public int column;
        public int row;
        public MapStampKind kind;
    }

    // Personal map annotations are independent of the RPG save and the painted PNG.
    public sealed class MapStampDocument
    {
        public const int Columns = 15, Rows = 10;
        private const int MaximumUndoSteps = 30;
        private readonly Dictionary<int, MapStampKind> stamps = new Dictionary<int, MapStampKind>();
        private readonly Stack<Change> undo = new Stack<Change>();
        private struct Change { public int cell; public MapStampKind? previous; }
        public int Count => stamps.Count;
        public bool CanUndo => undo.Count > 0;
        public static bool InBounds(int column, int row) => column >= 0 && column < Columns && row >= 1 && row <= Rows;
        private static int Cell(int column, int row) => (row - 1) * Columns + column;

        public MapStampKind? GetAt(int column, int row)
            => InBounds(column, row) && stamps.TryGetValue(Cell(column, row), out MapStampKind kind) ? kind : (MapStampKind?)null;

        public bool TryPlace(int column, int row, MapStampKind kind)
        {
            if (!InBounds(column, row) || !Enum.IsDefined(typeof(MapStampKind), kind) || GetAt(column, row) == kind) return false;
            int cell = Cell(column, row);
            Remember(cell, GetAt(column, row));
            stamps[cell] = kind;
            return true;
        }

        public bool TryRemove(int column, int row)
        {
            MapStampKind? previous = GetAt(column, row);
            if (!previous.HasValue) return false;
            int cell = Cell(column, row);
            Remember(cell, previous);
            stamps.Remove(cell);
            return true;
        }

        private void Remember(int cell, MapStampKind? previous)
        {
            undo.Push(new Change { cell = cell, previous = previous });
            if (undo.Count <= MaximumUndoSteps) return;
            Change[] history = undo.ToArray();
            undo.Clear();
            for (int i = MaximumUndoSteps - 1; i >= 0; i--) undo.Push(history[i]);
        }

        public bool TryUndo()
        {
            if (undo.Count == 0) return false;
            Change change = undo.Pop();
            if (change.previous.HasValue) stamps[change.cell] = change.previous.Value;
            else stamps.Remove(change.cell);
            return true;
        }

        public List<MapStampRecord> Snapshot()
        {
            var cells = new List<int>(stamps.Keys);
            cells.Sort();
            var result = new List<MapStampRecord>(cells.Count);
            foreach (int cell in cells) result.Add(new MapStampRecord { column = cell % Columns, row = cell / Columns + 1, kind = stamps[cell] });
            return result;
        }

        public static bool TryRestore(IReadOnlyList<MapStampRecord> records, out MapStampDocument document, out string error)
        {
            document = null;
            error = "도장 기록의 좌표·종류 또는 중복 지정을 확인하세요.";
            if (records == null || records.Count > Columns * Rows) return false;
            var restored = new MapStampDocument();
            foreach (MapStampRecord record in records)
            {
                if (record == null || !InBounds(record.column, record.row) || !Enum.IsDefined(typeof(MapStampKind), record.kind)) return false;
                int cell = Cell(record.column, record.row);
                if (restored.stamps.ContainsKey(cell)) return false;
                restored.stamps.Add(cell, record.kind);
            }
            document = restored;
            error = null;
            return true;
        }
    }

    public static class MapStampStore
    {
        [Serializable]
        private sealed class FileData
        {
            public string format;
            public int version;
            public List<MapStampRecord> stamps;
        }

        public static bool TryLoad(string path, out MapStampDocument document, out string error)
        {
            document = null;
            try
            {
                string fullPath = Path.GetFullPath(path);
                if (!File.Exists(fullPath)) { document = new MapStampDocument(); error = null; return true; }
                var file = new FileInfo(fullPath);
                if (file.Length == 0 || file.Length > 64 * 1024) { error = "도장 파일의 크기가 올바르지 않습니다. 원본을 유지합니다."; return false; }
                FileData data = JsonUtility.FromJson<FileData>(File.ReadAllText(fullPath, Encoding.UTF8));
                if (data == null || data.format != "map-game-stamps" || data.version != 1)
                { error = "지원하지 않거나 손상된 도장 파일입니다. 원본을 유지합니다."; return false; }
                return MapStampDocument.TryRestore(data.stamps, out document, out error);
            }
            catch (Exception ex) when (IsStorageError(ex))
            { error = "도장 기록을 읽지 못했습니다. " + ex.Message; return false; }
        }

        public static bool TrySave(string path, MapStampDocument document, out string error)
        {
            error = null;
            if (document == null) { error = "저장할 도장 기록이 없습니다."; return false; }
            string temporary = null;
            try
            {
                string fullPath = Path.GetFullPath(path);
                // A corrupt file that appeared after loading is protected too.
                if (File.Exists(fullPath) && !TryLoad(fullPath, out _, out string existingError))
                { error = "기존 도장 파일을 보호하고 있습니다. " + existingError; return false; }
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                var data = new FileData { format = "map-game-stamps", version = 1, stamps = document.Snapshot() };
                byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(data, true));
                temporary = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(fullPath)) File.Replace(temporary, fullPath, null);
                else File.Move(temporary, fullPath);
                temporary = null;
                return true;
            }
            catch (Exception ex) when (IsStorageError(ex))
            { error = "도장 저장에 실패했습니다. 기록을 유지하며 다시 시도합니다. " + ex.Message; return false; }
            finally
            {
                if (temporary != null)
                    try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static bool IsStorageError(Exception error)
            => error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException || error is System.Security.SecurityException;
    }
}
