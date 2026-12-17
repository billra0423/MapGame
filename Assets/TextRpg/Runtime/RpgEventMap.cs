using System;
using System.Collections.Generic;
using UnityEngine;

namespace MapGame.TextRpg
{
    [Serializable]
    public sealed class CellEvent
    {
        [Range(0, 14), Tooltip("A=0, B=1, ... O=14")] public int column;
        [Range(1, 10)] public int row = 1;
        public RpgEvent encounter;
    }

    [CreateAssetMenu(menuName = "Text RPG/Event Map", fileName = "New Event Map")]
    public sealed class RpgEventMap : ScriptableObject
    {
        [Tooltip("저장 파일의 탐험 지도를 식별하는 고유 ID입니다.")]
        public string persistentId;
        public const int Columns = 15, Rows = 10;
        [Tooltip("개별 지정하지 않은 모든 칸의 이벤트입니다.")] public RpgEvent defaultEvent;
        [Tooltip("기본 사건 후보입니다. 좌표에 따라 고정 분배되며 개별 지정 칸이 우선합니다.")]
        public List<RpgEvent> defaultEvents = new List<RpgEvent>();
        public List<CellEvent> overrides = new List<CellEvent>();
        public bool adaptiveEncounters;
        public List<RpgEvent> adaptiveCombat = new List<RpgEvent>();

        public static bool InBounds(int column, int row)
            => column >= 0 && column < Columns && row >= 1 && row <= Rows;

        internal static int CellIndex(int column, int row) => (row - 1) * Columns + column;

        public RpgEvent GetEvent(int column, int row)
        {
            if (!InBounds(column, row)) return null;
            var fixedCell = FindOverride(column, row);
            if (fixedCell != null) return fixedCell.encounter;
            return GetDefaultEvent(column, row);
        }

        private CellEvent FindOverride(int column, int row)
        {
            if (overrides != null)
                foreach (CellEvent cell in overrides)
                    if (cell != null && cell.column == column && cell.row == row) return cell;
            return null;
        }

        public bool CanDiscover(int column, int row) => adaptiveEncounters && InBounds(column, row) &&
            (column != 0 || row != 1) && FindOverride(column, row) == null;

        private RpgEvent GetDefaultEvent(int column, int row)
        {
            if (defaultEvents == null || defaultEvents.Count == 0) return defaultEvent;
            // A1 keeps the first authored event. Other cells are stable across visits.
            int index = (column * 3 + (row - 1) * 7) % defaultEvents.Count;
            return defaultEvents[index];
        }

        public bool IsValid(out string error)
        {
            // Build the effective board once, then validate each shared event once.
            // Most maps share one default event across nearly all 150 cells.
            var cells = new RpgEvent[Columns * Rows];
            var assigned = new HashSet<int>();
            if (overrides != null)
                foreach (CellEvent cell in overrides)
                {
                    if (cell == null || !InBounds(cell.column, cell.row) ||
                        !assigned.Add(CellIndex(cell.column, cell.row)))
                    { error = "맵에 잘못된 좌표 또는 중복 지정된 칸이 있습니다."; return false; }
                    cells[CellIndex(cell.column, cell.row)] = cell.encounter;
                }
            var validated = new HashSet<RpgEvent>();
            if (defaultEvents != null)
                for (int i = 0; i < defaultEvents.Count; i++)
                {
                    RpgEvent encounter = defaultEvents[i];
                    if (encounter == null) { error = $"기본 사건 목록 {i + 1}번째가 비어 있습니다."; return false; }
                    if (validated.Add(encounter) && !encounter.IsValid(out error))
                    { error = $"기본 사건 목록 {i + 1}번째: {error}"; return false; }
                }
            for (int row = 1; row <= Rows; row++)
                for (int column = 0; column < Columns; column++)
                {
                    int key = CellIndex(column, row);
                    RpgEvent encounter = assigned.Contains(key) ? cells[key] : GetDefaultEvent(column, row);
                    if (encounter == null) { error = $"{(char)('A' + column)}{row}에 이벤트가 없습니다."; return false; }
                    if (validated.Add(encounter) && !encounter.IsValid(out error))
                    { error = $"{(char)('A' + column)}{row}: {error}"; return false; }
                }
            if (adaptiveEncounters)
            {
                RpgEncounterDirector director;
                try { director = new RpgEncounterDirector(this); }
                catch (ArgumentException exception) { error = exception.Message; return false; }
                bool safeCandidate = false;
                foreach (var encounter in director.Candidates)
                {
                    if (!encounter.IsValid(out error)) return false;
                    if (encounter.combat == null) safeCandidate = true;
                }
                if (!safeCandidate) { error = "무작위 배치 목록에 일반 사건이 필요합니다."; return false; }
            }
            error = null;
            return true;
        }
    }
}
