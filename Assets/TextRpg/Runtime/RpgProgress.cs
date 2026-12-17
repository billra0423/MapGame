using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace MapGame.TextRpg
{
    [Serializable] public sealed class RpgSavedItem { public string id; public int amount; }
    [Serializable] public sealed class RpgPlayerProgress
    {
        public int maxHealth, health, strength, agility, intelligence, luck;
        public List<RpgSavedItem> inventory = new List<RpgSavedItem>();
    }
    [Serializable] public sealed class RpgSessionProgress
    {
        public bool active;
        public int activeCell, activeInteraction = -1;
        public List<int> completedCells = new List<int>();
        public List<int> activatedInteractions = new List<int>();
        public string narrative, encounterNarrative, lastItemAttemptNarrative;
        public bool lastCheckSucceeded, lastItemAttemptAdvanced;
        public bool expeditionAcknowledged;
        public int encounterSeed, lastExperienceScore;
        public List<RpgObservedEncounter> observations;
        // Unity's inline JSON serializer can materialize a zero-valued nested object
        // for null; this explicit discriminator also defaults safely for old v1 files.
        public bool combatActive;
        public RpgCombatProgress combat;
    }
    [Serializable] public sealed class RpgProgress
    {
        public int version = 1;
        public string mapId, contentSignature;
        public int column, row;
        public RpgPlayerProgress player;
        public RpgSessionProgress session;
    }

    // IDs are authored asset GUIDs, never translated labels or runtime instance IDs.
    // The signature also detects changed cell layouts, costs and choice/reward rules.
    public sealed class RpgProgressCatalog
    {
        private readonly Dictionary<string, RpgItem> items = new Dictionary<string, RpgItem>(StringComparer.Ordinal);
        private readonly RpgEncounterDirector director;
        public RpgEventMap Map { get; }
        public string Signature { get; }
        public RpgProgressCatalog(RpgEventMap map, RpgPlayerState initialPlayer)
        {
            if (map == null) throw new ArgumentException("이벤트 맵이 없습니다.");
            if (!map.IsValid(out string error)) throw new ArgumentException(error);
            if (string.IsNullOrWhiteSpace(map.persistentId)) throw new ArgumentException("맵 저장 ID가 없습니다.");
            Map = map;
            if (map.adaptiveEncounters) director = new RpgEncounterDirector(map);
            var signature = new StringBuilder();
            Add(signature, map.persistentId);
            foreach (ItemAmount stack in initialPlayer.Inventory)
                if (stack != null && stack.item != null) Register(stack.item);
            var eventIds = new Dictionary<string, RpgEvent>(StringComparer.Ordinal);
            var eventSet = new HashSet<RpgEvent>();
            for (int row = 1; row <= RpgEventMap.Rows; row++)
                for (int column = 0; column < RpgEventMap.Columns; column++)
                {
                    RpgEvent encounter = map.GetEvent(column, row);
                    if (string.IsNullOrWhiteSpace(encounter.persistentId)) throw new ArgumentException("사건 저장 ID가 없습니다.");
                    if (eventIds.TryGetValue(encounter.persistentId, out RpgEvent duplicate) && duplicate != encounter)
                        throw new ArgumentException("사건 저장 ID가 중복됩니다.");
                    eventIds[encounter.persistentId] = encounter;
                    Add(signature, encounter.persistentId);
                    if (!eventSet.Add(encounter)) continue;
                    AddEventRules(signature, encounter);
                }
            if (director != null)
                foreach (var encounter in director.Candidates)
                {
                    if (eventIds.TryGetValue(encounter.persistentId, out var duplicate) && duplicate != encounter)
                        throw new ArgumentException("사건 저장 ID가 중복됩니다.");
                    if (!eventSet.Add(encounter)) continue;
                    Add(signature, "adaptive-candidate/1");
                    Add(signature, encounter.persistentId);
                    AddEventRules(signature, encounter);
                }
            var ids = new List<string>(items.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                Add(signature, id);
                var tags = new List<string>();
                if (items[id].tags != null)
                    foreach (ItemTagLevel tag in items[id].tags)
                        tags.Add(RpgItem.NormalizeTag(tag.tag).ToUpperInvariant() + ":" + tag.level.ToString(CultureInfo.InvariantCulture));
                tags.Sort(StringComparer.Ordinal);
                foreach (string tag in tags) Add(signature, tag);
            }
            Signature = RpgProgressStore.Hash(signature.ToString());
        }
        public RpgItem GetItem(string id) => id != null && items.TryGetValue(id, out RpgItem item) ? item : null;
        private void Register(RpgItem item)
        {
            if (string.IsNullOrWhiteSpace(item.persistentId)) throw new ArgumentException("아이템 저장 ID가 없습니다.");
            if (!item.IsValid(out string error)) throw new ArgumentException(error);
            if (items.TryGetValue(item.persistentId, out RpgItem existing) && existing != item)
                throw new ArgumentException("아이템 저장 ID가 중복됩니다.");
            items[item.persistentId] = item;
        }
        private static void Add(StringBuilder text, string value)
        { value = value ?? ""; text.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value); }
        private void AddEventRules(StringBuilder signature, RpgEvent encounter)
        {
            Add(signature, encounter.repeatable.ToString());
            AddChoices(signature, encounter.choices);
            Add(signature, encounter.itemInteractions.Count.ToString(CultureInfo.InvariantCulture));
            foreach (ItemInteraction interaction in encounter.itemInteractions)
            {
                Add(signature, RpgItem.NormalizeTag(interaction.requiredTag).ToUpperInvariant());
                Add(signature, interaction.minimumLevel.ToString(CultureInfo.InvariantCulture));
                Add(signature, interaction.amount.ToString(CultureInfo.InvariantCulture));
                Add(signature, interaction.consume.ToString());
                AddChoices(signature, interaction.choices);
            }
            if (encounter.combat == null) return;
            CombatDefinition combat = encounter.combat;
            Add(signature, "combat/1");
            Add(signature, combat.maxHealth.ToString(CultureInfo.InvariantCulture));
            Add(signature, combat.attack.ToString(CultureInfo.InvariantCulture));
            Add(signature, combat.defense.ToString(CultureInfo.InvariantCulture));
            Add(signature, combat.agility.ToString(CultureInfo.InvariantCulture));
            Add(signature, combat.focus.ToString(CultureInfo.InvariantCulture));
            AddOutcome(signature, combat.victory);
        }
        private void AddChoices(StringBuilder signature, List<EventChoice> choices)
        {
            Add(signature, choices.Count.ToString(CultureInfo.InvariantCulture));
            foreach (EventChoice choice in choices)
            {
                Add(signature, choice.useStatCheck.ToString());
                Add(signature, ((int)choice.checkStat).ToString(CultureInfo.InvariantCulture));
                Add(signature, choice.minimumStat.ToString(CultureInfo.InvariantCulture));
                foreach (EventOutcome outcome in new[] { choice.success, choice.failure }) AddOutcome(signature, outcome);
            }
        }
        private void AddOutcome(StringBuilder signature, EventOutcome outcome)
        {
            Add(signature, outcome.maxHealthChange.ToString(CultureInfo.InvariantCulture));
            Add(signature, outcome.healthChange.ToString(CultureInfo.InvariantCulture));
            Add(signature, outcome.stats.Count.ToString(CultureInfo.InvariantCulture));
            foreach (StatChange stat in outcome.stats)
            { Add(signature, ((int)stat.stat).ToString(CultureInfo.InvariantCulture)); Add(signature, stat.amount.ToString(CultureInfo.InvariantCulture)); }
            Add(signature, outcome.rewards.Count.ToString(CultureInfo.InvariantCulture));
            foreach (ItemAmount reward in outcome.rewards)
            { Register(reward.item); Add(signature, reward.item.persistentId); Add(signature, reward.amount.ToString(CultureInfo.InvariantCulture)); }
        }

        public bool Validate(RpgProgress data, out string error)
        {
            error = "저장 파일의 버전 또는 탐험 데이터가 올바르지 않습니다.";
            if (data == null || data.version != 1 || data.mapId != Map.persistentId || data.contentSignature != Signature ||
                !RpgEventMap.InBounds(data.column, data.row) || data.player == null || data.session == null) return false;
            RpgPlayerProgress player = data.player;
            if (player.maxHealth < 1 || player.health < 0 || player.health > player.maxHealth ||
                player.strength < 0 || player.agility < 0 || player.intelligence < 0 || player.luck < 0 || player.inventory == null) return false;
            var inventory = new HashSet<string>(StringComparer.Ordinal);
            foreach (RpgSavedItem stack in player.inventory)
                if (stack == null || stack.amount <= 0 || GetItem(stack.id) == null || !inventory.Add(stack.id)) return false;
            RpgSessionProgress session = data.session;
            if (session.activeCell < 0 || session.activeCell >= RpgEventMap.Columns * RpgEventMap.Rows ||
                session.completedCells == null || session.activatedInteractions == null ||
                session.encounterSeed < 0 || session.lastExperienceScore < -60 || session.lastExperienceScore > 90) return false;
            bool adaptive = session.encounterSeed > 0 && director != null;
            var observed = new Dictionary<int, RpgEvent>();
            if (session.observations != null)
                foreach (var entry in session.observations)
                {
                    if (!adaptive || entry == null || entry.cell < 0 || entry.cell >= RpgEventMap.Columns * RpgEventMap.Rows ||
                        !Map.CanDiscover(entry.cell % RpgEventMap.Columns, entry.cell / RpgEventMap.Columns + 1) ||
                        observed.ContainsKey(entry.cell)) return false;
                    var encounter = director.Find(entry.eventId);
                    if (encounter == null) return false;
                    observed.Add(entry.cell, encounter);
                }
            var completed = new HashSet<int>();
            foreach (int cell in session.completedCells)
            {
                if (cell < 0 || cell >= RpgEventMap.Columns * RpgEventMap.Rows || !completed.Add(cell) ||
                    ResolveEncounter(cell, adaptive, observed)?.repeatable != false) return false;
            }
            if (session.expeditionAcknowledged && !RpgExpeditionGoalRules.HasRequiredCompletion(completed, Map)) return false;
            if (session.active)
            {
                if (player.health == 0 || completed.Contains(session.activeCell) ||
                    session.activeCell != RpgEventMap.CellIndex(data.column, data.row)) return false;
                RpgEvent encounter = ResolveEncounter(session.activeCell, adaptive, observed);
                if (encounter == null) return false;
                if (encounter.combat != null)
                {
                    if (!session.combatActive || !RpgCombatState.IsValid(session.combat, encounter.combat) || session.activeInteraction != -1 ||
                        session.activatedInteractions.Count != 0 || session.lastItemAttemptAdvanced) return false;
                }
                else if (session.combatActive || !RpgCombatState.IsEmpty(session.combat)) return false;
                if (session.activeInteraction < -1 || session.activeInteraction >= encounter.itemInteractions.Count) return false;
                var activated = new HashSet<int>();
                foreach (int index in session.activatedInteractions)
                    if (index < 0 || index >= encounter.itemInteractions.Count || !activated.Add(index)) return false;
                if (session.activeInteraction >= 0 && !activated.Contains(session.activeInteraction)) return false;
                if (session.activeInteraction == -1 && activated.Count != 0) return false;
                if (session.lastItemAttemptAdvanced != (session.activeInteraction >= 0)) return false;
            }
            else if (session.activeInteraction != -1 || session.activatedInteractions.Count != 0 || session.lastItemAttemptAdvanced ||
                session.combatActive || !RpgCombatState.IsEmpty(session.combat)) return false;
            error = null;
            return true;
        }

        private RpgEvent ResolveEncounter(int cell, bool adaptive, Dictionary<int, RpgEvent> observed)
        {
            int column = cell % RpgEventMap.Columns;
            int row = cell / RpgEventMap.Columns + 1;
            if (!adaptive || !Map.CanDiscover(column, row)) return Map.GetEvent(column, row);
            return observed.TryGetValue(cell, out var encounter) ? encounter : null;
        }
    }

    public static class RpgProgressStore
    {
        [Serializable] private sealed class Envelope
        { public string format = "map-game-progress"; public int version = 1; public string payload, checksum; }
        internal static string Hash(string text)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }
        public static RpgProgress Capture(RpgProgressCatalog catalog, RpgEventSession session, int column, int row)
            => new RpgProgress { mapId = catalog.Map.persistentId, contentSignature = catalog.Signature,
                column = column, row = row, player = session.Player.CaptureProgress(), session = session.CaptureProgress() };
        public static bool TrySave(string path, RpgProgress data, RpgProgressCatalog catalog, out string error)
        {
            if (!catalog.Validate(data, out error)) return false;
            string temporary = null;
            try
            {
                string fullPath = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                string payload = JsonUtility.ToJson(data);
                var envelope = new Envelope { payload = payload, checksum = Hash(payload) };
                temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(envelope, true));
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                // Never fall back to delete-then-move: a failed replacement must preserve the old save.
                if (File.Exists(fullPath)) File.Replace(temporary, fullPath, null);
                else File.Move(temporary, fullPath);
                temporary = null;
                error = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            { error = "탐험을 저장하지 못했습니다. " + ex.Message; return false; }
            finally
            {
                if (temporary != null)
                    try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        public static bool TryLoad(string path, RpgProgressCatalog catalog, out RpgProgress data, out string error)
        {
            data = null;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists) { error = "이어갈 탐험 저장 파일이 없습니다."; return false; }
                if (file.Length == 0 || file.Length > 1024 * 1024) { error = "저장 파일의 크기가 올바르지 않습니다."; return false; }
                Envelope envelope = JsonUtility.FromJson<Envelope>(File.ReadAllText(path, Encoding.UTF8));
                if (envelope == null || envelope.format != "map-game-progress" || envelope.version != 1 ||
                    string.IsNullOrEmpty(envelope.payload) || envelope.checksum != Hash(envelope.payload))
                { error = "저장 파일이 손상되었거나 지원하지 않는 형식입니다."; return false; }
                RpgProgress loaded = JsonUtility.FromJson<RpgProgress>(envelope.payload);
                if (!catalog.Validate(loaded, out error)) return false;
                data = loaded;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            { error = "탐험을 불러오지 못했습니다. " + ex.Message; return false; }
        }
    }
}
