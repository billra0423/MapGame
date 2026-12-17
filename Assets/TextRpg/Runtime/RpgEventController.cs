using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Events;

namespace MapGame.TextRpg
{
    // Attach to a scene object; bind your existing scene UI to these methods/events.
    public sealed class RpgEventController : MonoBehaviour
    {
        [SerializeField] private RpgEventMap eventMap;
        [SerializeField] private RpgPlayerState player = new RpgPlayerState();
        [SerializeField, Range(0, 14)] private int column;
        [SerializeField, Range(1, 10)] private int row = 1;
        [SerializeField, Tooltip("새 탐험의 시작 후보 칸입니다. X는 열(A=0), Y는 행(1~10)입니다. 비어 있으면 기본 좌표를 사용합니다.")]
        private Vector2Int[] startingCells;
        [SerializeField] private bool allowDiagonal = true;
        [SerializeField] private bool openStartingEvent = true;
        [SerializeField] private UnityEvent onEventOpened = new UnityEvent();
        [SerializeField] private UnityEvent onEventResolved = new UnityEvent();
        [SerializeField] private UnityEvent onRejected = new UnityEvent();
        [SerializeField] private UnityEvent onPositionChanged = new UnityEvent();
        private RpgEventSession session;
        private RpgMapTravel travel;
        private RpgEventMap travelMap;
        private RpgPlayerState initialPlayer;
        private int initialColumn, initialRow;
        private string storagePath;
        private bool saveBlocked;
        private RpgProgressCatalog cachedCatalog;
        private RpgEventMap cachedCatalogMap;
        private static readonly Unity.Profiling.ProfilerMarker SaveMarker = new Unity.Profiling.ProfilerMarker("MapGame.Exploration.Save");

        public string PersistencePath
        {
            get => string.IsNullOrEmpty(storagePath) ? Path.Combine(Application.persistentDataPath, "exploration-progress.json") : storagePath;
            set => storagePath = value;
        }
        public string SaveStatus { get; private set; } = "탐험 진행은 자동으로 저장됩니다.";
        public bool HasSavedProgress => File.Exists(PersistencePath);

        public RpgPlayerState Player => player ?? (player = new RpgPlayerState());
        public RpgEvent CurrentEvent => Session.ActiveEvent;
        public string Narrative => Session.LastNarrative;
        public string LastError { get; private set; }
        public int Column => travel == null ? column : travel.Column;
        public int Row => travel == null ? row : travel.Row;
        public bool AllowDiagonal => allowDiagonal;
        public RpgEventSession Session => session ?? (session = new RpgEventSession(Player, NewEncounterSeed()));

        private int NewEncounterSeed() => Application.isPlaying && eventMap != null && eventMap.adaptiveEncounters
            ? Math.Max(1, Guid.NewGuid().GetHashCode() & int.MaxValue) : 0;

        private RpgProgressCatalog GetCatalog()
        {
            if (!Application.isPlaying) return new RpgProgressCatalog(eventMap, initialPlayer);
            if (cachedCatalog == null || cachedCatalogMap != eventMap)
            {
                cachedCatalog = new RpgProgressCatalog(eventMap, initialPlayer);
                cachedCatalogMap = eventMap;
            }
            return cachedCatalog;
        }

        private void Start()
        {
            CaptureInitialState();
            if (HasSavedProgress)
            {
                if (TryLoadProgress(out string error)) return;
                // Keep a damaged/incompatible file intact until the player explicitly
                // starts a new exploration. Even manual Save cannot overwrite it.
                saveBlocked = true;
                SaveStatus = "저장 보호 중 · 새 탐험으로 다시 시작할 수 있습니다.\n" + error;
            }
            bool randomized = TryChooseStartingCell(out Vector2Int start);
            if (randomized)
            {
                column = start.x;
                row = start.y;
                travel = null;
            }
            if (openStartingEvent && EnterCell(Column, Row)) return;
            if (randomized && !openStartingEvent) AutoSave();
            onPositionChanged.Invoke();
        }

        private void CaptureInitialState()
        {
            if (initialPlayer != null) return;
            initialPlayer = Player.Copy();
            initialColumn = Column;
            initialRow = Row;
        }

        private bool TryChooseStartingCell(out Vector2Int start)
        {
            start = new Vector2Int(initialColumn, initialRow);
            if (!Application.isPlaying || eventMap == null || startingCells == null || startingCells.Length == 0)
                return false;

            var candidates = new List<Vector2Int>(startingCells.Length);
            foreach (Vector2Int cell in startingCells)
            {
                RpgEvent encounter = eventMap.GetEvent(cell.x, cell.y);
                if (encounter != null && encounter.combat == null) candidates.Add(cell);
            }
            if (candidates.Count == 0) return false;
            start = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            return true;
        }

        public void SaveProgress() { if (!TrySaveProgress(out string error)) Reject(error); }
        public void ContinueExploration() { if (!TryLoadProgress(out string error)) Reject(error); }

        public bool TryAcknowledgeExpedition(out string error)
        {
            bool previous = Session.ExpeditionAcknowledged;
            if (!Session.TryAcknowledgeExpedition(out error)) { Reject(error); return false; }
            if (!TrySaveProgress(out error))
            {
                Session.RestoreExpeditionAcknowledgement(previous);
                Reject(error);
                return false;
            }
            LastError = null;
            return true;
        }

        public bool TrySaveProgress(out string error)
        {
            using (SaveMarker.Auto()) return SaveProgressCore(out error);
        }

        private bool SaveProgressCore(out string error)
        {
            CaptureInitialState();
            if (saveBlocked)
            { error = "기존 저장 파일을 보호하고 있습니다. 이어하기를 다시 시도하거나 새 탐험을 시작하세요."; SaveStatus = error; return false; }
            try
            {
                var catalog = GetCatalog();
                if (!RpgProgressStore.TrySave(PersistencePath, RpgProgressStore.Capture(catalog, Session, Column, Row), catalog, out error))
                { SaveStatus = error; return false; }
                SaveStatus = "탐험 저장 완료 · " + DateTime.Now.ToString("HH:mm:ss");
                return true;
            }
            catch (ArgumentException ex) { error = ex.Message; SaveStatus = error; return false; }
        }

        public bool TryLoadProgress(out string error)
        {
            CaptureInitialState();
            try
            {
                var catalog = GetCatalog();
                if (!RpgProgressStore.TryLoad(PersistencePath, catalog, out RpgProgress data, out error))
                {
                    if (HasSavedProgress) saveBlocked = true;
                    SaveStatus = error;
                    return false;
                }
                // Construct everything before publishing any loaded state or callbacks.
                RpgPlayerState restored = RpgPlayerState.FromProgress(data.player, catalog);
                RpgEventSession restoredSession = RpgEventSession.FromProgress(restored, eventMap, data.session);
                player = restored;
                session = restoredSession;
                column = data.column;
                row = data.row;
                travel = new RpgMapTravel(session, eventMap, column, row, allowDiagonal);
                travelMap = eventMap;
                saveBlocked = false;
                LastError = null;
                SaveStatus = "저장한 탐험을 이어갑니다.";
                onPositionChanged.Invoke();
                NotifyEventState();
                return true;
            }
            catch (ArgumentException ex) { error = ex.Message; SaveStatus = error; return false; }
        }

        public void NewExploration()
        {
            CaptureInitialState();
            try
            {
                var catalog = GetCatalog();
                TryChooseStartingCell(out Vector2Int start);
                RpgPlayerState freshPlayer = initialPlayer.Copy();
                var freshSession = new RpgEventSession(freshPlayer, NewEncounterSeed());
                if (openStartingEvent && !freshSession.TryEnter(eventMap, start.x, start.y, out string entryError))
                { SaveStatus = entryError; Reject(entryError); return; }
                RpgProgress data = RpgProgressStore.Capture(catalog, freshSession, start.x, start.y);
                // An explicit New Exploration is the only operation allowed to replace
                // an unreadable old save. If writing fails, the current run is retained.
                if (!RpgProgressStore.TrySave(PersistencePath, data, catalog, out string error))
                { SaveStatus = error; Reject(error); return; }
                player = freshPlayer;
                session = freshSession;
                column = start.x;
                row = start.y;
                travel = new RpgMapTravel(session, eventMap, column, row, allowDiagonal);
                travelMap = eventMap;
                saveBlocked = false;
                LastError = null;
                SaveStatus = "새 탐험을 시작했습니다.";
                onPositionChanged.Invoke();
                NotifyEventState();
            }
            catch (ArgumentException ex) { SaveStatus = ex.Message; Reject(ex.Message); }
        }

        private void AutoSave()
        {
            if (Application.isPlaying && !saveBlocked) TrySaveProgress(out _);
        }

        public bool IsNeighbour(int targetColumn, int targetRow)
        {
            return TryEnsureTravel(out _) && travel.IsNeighbour(targetColumn, targetRow);
        }

        private bool TryEnsureTravel(out string error)
        {
            if (!RpgMapTravel.InBounds(Column, Row))
            {
                error = "플레이어의 시작 좌표가 맵 범위를 벗어났습니다.";
                return false;
            }
            if (travel == null || travelMap != eventMap || travel.AllowDiagonal != allowDiagonal)
            {
                travel = new RpgMapTravel(Session, eventMap, Column, Row, allowDiagonal);
                travelMap = eventMap;
            }
            error = null;
            return true;
        }

        public bool MoveToCell(int targetColumn, int targetRow)
        {
            CaptureInitialState();
            if (!TryEnsureTravel(out string initializationError)) { Reject(initializationError); return false; }
            if (!travel.TryMoveTo(targetColumn, targetRow, out string error)) { Reject(error); return false; }
            column = travel.Column;
            row = travel.Row;
            LastError = null;
            AutoSave();
            onPositionChanged.Invoke();
            NotifyEventState();
            return true;
        }

        public void EnterCurrentCell() { EnterCell(Column, Row); }
        public bool EnterCell(int targetColumn, int targetRow)
        {
            CaptureInitialState();
            if (!Session.TryEnter(eventMap, targetColumn, targetRow, out string error))
            { Reject(error); return false; }
            column = targetColumn;
            row = targetRow;
            travel = new RpgMapTravel(Session, eventMap, column, row, allowDiagonal);
            travelMap = eventMap;
            LastError = null;
            AutoSave();
            onPositionChanged.Invoke();
            NotifyEventState();
            return true;
        }
        public void Choose(int index)
        {
            CaptureInitialState();
            if (!Session.TryChoose(index, out string error)) { Reject(error); return; }
            LastError = null;
            AutoSave();
            NotifyEventState();
        }
        public void UseItem(RpgItem item)
        {
            CaptureInitialState();
            if (!Session.TryUseItem(item, out string error)) { Reject(error); return; }
            LastError = null;
            AutoSave();
            NotifyEventState();
        }

        public bool TryUseRecoveryItem(RpgItem item, out string message)
        {
            CaptureInitialState();
            bool wasInCombat = Session.IsInCombat;
            if (!Session.TryUseRecoveryItem(item, out message)) return false;
            LastError = null;
            AutoSave();
            if (wasInCombat) NotifyEventState();
            return true;
        }
        private void NotifyEventState()
        {
            if (Session.HasPendingChoice) onEventOpened.Invoke();
            else onEventResolved.Invoke();
        }
        private void Reject(string error) { LastError = error; onRejected.Invoke(); }
    }
}
