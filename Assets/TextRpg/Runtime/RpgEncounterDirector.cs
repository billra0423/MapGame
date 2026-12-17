using System;
using System.Collections.Generic;

namespace MapGame.TextRpg
{
    [Serializable]
    public sealed class RpgObservedEncounter
    {
        public int cell;
        public string eventId;
    }

    public readonly struct RpgEncounterScore
    {
        public const int BaseWeight = 10;
        public readonly int Benefit, Risk, Drama, Variety, RawWeight, Weight, ProjectedHealth;

        internal RpgEncounterScore(int benefit, int risk, int drama, int variety, int projectedHealth, bool eligible)
        {
            Benefit = benefit;
            Risk = risk;
            Drama = drama;
            Variety = variety;
            ProjectedHealth = projectedHealth;
            RawWeight = BaseWeight + benefit + drama - risk - variety;
            Weight = eligible ? Math.Max(1, Math.Min(120, RawWeight)) : 0;
        }
    }

    // A read-only pool shared for the lifetime of an expedition. Picking never edits the map asset.
    public sealed class RpgEncounterDirector
    {
        private readonly RpgEvent[] candidates;
        private readonly int[] weights;
        private readonly Dictionary<string, RpgEvent> byId = new Dictionary<string, RpgEvent>(StringComparer.Ordinal);
        public IReadOnlyList<RpgEvent> Candidates => candidates;

        public RpgEncounterDirector(RpgEventMap map)
        {
            var pool = new List<RpgEvent>();
            if (map.defaultEvents != null)
                foreach (var encounter in map.defaultEvents) Add(encounter, pool);
            if (pool.Count == 0) Add(map.defaultEvent, pool);
            if (map.adaptiveCombat != null)
                foreach (var encounter in map.adaptiveCombat) Add(encounter, pool);
            candidates = pool.ToArray();
            weights = new int[candidates.Length];
        }

        private void Add(RpgEvent encounter, List<RpgEvent> pool)
        {
            if (encounter == null || string.IsNullOrWhiteSpace(encounter.persistentId)) return;
            if (byId.TryGetValue(encounter.persistentId, out RpgEvent existing))
            {
                if (existing != encounter) throw new ArgumentException("사건 저장 ID가 중복됩니다.");
                return;
            }
            byId.Add(encounter.persistentId, encounter);
            pool.Add(encounter);
        }

        public RpgEvent Find(string id) => id != null && byId.TryGetValue(id, out RpgEvent encounter) ? encounter : null;

        public RpgEvent Pick(RpgPlayerState player, int seed, int cell, IReadOnlyList<RpgObservedEncounter> observed, int lastScore)
        {
#if UNITY_2019_1_OR_NEWER
            using (PickMarker.Auto()) return PickWeighted(player, seed, cell, observed, lastScore);
#else
            return PickWeighted(player, seed, cell, observed, lastScore);
#endif
        }

#if UNITY_2019_1_OR_NEWER
        private static readonly Unity.Profiling.ProfilerMarker PickMarker = new Unity.Profiling.ProfilerMarker("MapGame.Encounter.WeightedPick");
#endif
        private RpgEvent PickWeighted(RpgPlayerState player, int seed, int cell, IReadOnlyList<RpgObservedEncounter> observed, int lastScore)
        {
            int total = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                weights[i] = Score(candidates[i], player, observed, lastScore, cell).Weight;
                total += weights[i];
            }
            if (total == 0) return null;
            uint roll;
            unchecked
            {
                roll = (uint)seed ^ ((uint)cell + 1) * 0x9e3779b9u;
                roll = (roll ^ (roll >> 16)) * 0x7feb352du;
                roll = (roll ^ (roll >> 15)) * 0x846ca68bu;
                roll ^= roll >> 16;
            }
            int ticket = (int)(((ulong)roll * (uint)total) >> 32);
            for (int i = 0; i < candidates.Length; i++)
            {
                if (ticket < weights[i]) return candidates[i];
                ticket -= weights[i];
            }
            return null;
        }

        public RpgEncounterScore Score(RpgEvent encounter, RpgPlayerState player,
            IReadOnlyList<RpgObservedEncounter> observed = null, int lastScore = 0, int cell = -1,
            List<string> explanation = null)
        {
            int sameEventCount = 0, otherCombatCount = 0;
            if (observed != null)
                for (int i = observed.Count - 1; i >= Math.Max(0, observed.Count - 5); i--)
                {
                    if (observed[i].eventId == encounter.persistentId) sameEventCount++;
                    else if (encounter.combat != null && Find(observed[i].eventId)?.combat != null) otherCombatCount++;
                }
            const int sameEventPenalty = 14, otherCombatPenalty = 6;
            int variety = sameEventCount * sameEventPenalty + otherCombatCount * otherCombatPenalty;

            int percent = (int)(100L * player.Health / player.MaxHealth);
            RpgEncounterScore score;
            if (encounter.combat == null)
                score = ScoreChoices(encounter, player, percent, variety, explanation);
            else
                score = ScoreCombat(encounter.combat, player, percent, variety, lastScore, cell, explanation);

            if (sameEventCount > 0)
                explanation?.Add($"반복 감점 · 최근 같은 사건 {sameEventCount}건 × {sameEventPenalty}점 = −{sameEventCount * sameEventPenalty}점");
            if (otherCombatCount > 0)
                explanation?.Add($"반복 감점 · 최근 다른 전투 {otherCombatCount}건 × {otherCombatPenalty}점 = −{otherCombatCount * otherCombatPenalty}점");
            return score;
        }

        private static RpgEncounterScore ScoreChoices(RpgEvent encounter, RpgPlayerState player, int percent,
            int variety, List<string> explanation)
        {
            const int branchBonus = 4;
            int best = BestChoice(encounter.choices, player, percent, out EventChoice selected);
            ItemInteraction selectedReaction = null;
            int selectedCost = 0;
            foreach (ItemInteraction reaction in encounter.itemInteractions)
            {
                bool available = false;
                foreach (ItemAmount stack in player.Inventory)
                    if (stack != null && stack.item != null &&
                        stack.item.GetTagLevel(reaction.requiredTag) >= reaction.minimumLevel &&
                        player.CountItem(stack.item) >= reaction.amount)
                    { available = true; break; }
                if (!available) continue;

                int cost = reaction.consume ? Math.Min(8, reaction.amount) * 2 : 0;
                int value = BestChoice(reaction.choices, player, percent, out EventChoice choice) + branchBonus - cost;
                if (value <= best) continue;
                best = value;
                selected = choice;
                selectedReaction = reaction;
                selectedCost = cost;
            }

            if (explanation != null && selected != null)
            {
                bool passed = ChoicePasses(selected, player);
                string source = selectedReaction == null ? "기본 선택지" : $"아이템 분기 ‘{selectedReaction.title}’";
                string check = selected.useStatCheck ? (passed ? " (성공)" : " (실패)") : "";
                explanation.Add($"반영한 선택지 · {source} · {selected.label}{check}");
                int outcome = OutcomeValue(passed ? selected.success : selected.failure, player, percent, player.Health, explanation);
                if (selectedReaction != null)
                    explanation.Add($"아이템 분기 · 결과 {outcome}점 + 분기 {branchBonus}점 − 소모 {selectedCost}점 = {best}점");
                explanation.Add(best < 0 ? $"선택지 점수 {best}점 · 위험 감점 {Math.Abs(best)}점" : $"선택지 점수 {best}점 · 이득 +{best}점");
            }
            return new RpgEncounterScore(Math.Max(0, best), Math.Max(0, -best), 0, variety, player.Health, true);
        }

        private static RpgEncounterScore ScoreCombat(CombatDefinition enemy, RpgPlayerState player, int percent, int variety,
            int lastScore, int cell, List<string> explanation)
        {
            int remaining = EstimatedHealth(enemy, player);
            int margin = (int)Math.Max(-100L, Math.Min(100L, remaining * 100L / player.MaxHealth));
            const int maximumDrama = 26, closeMargin = 18;
            int drama = Math.Max(0, maximumDrama - Math.Abs(margin - closeMargin));
            int risk = remaining <= 0 ? 40 : percent < 50 ? 16 : 4;
            int recentPenalty = lastScore >= 65 ? 12 : 0;
            // Protect a critically wounded explorer, and give beginners time to encounter the first authored battle.
            bool hasHealth = percent > 30, expectedVictory = remaining > 0;
            bool combatRow = cell < 0 || cell / RpgEventMap.Columns >= 2;
            explanation?.Add("반영한 결과 · 승리 보상");
            int victoryPoints = OutcomeValue(enemy.victory, player, percent, Math.Max(0, remaining), explanation);
            int reward = Math.Max(0, victoryPoints / 2);
            if (explanation != null)
            {
                explanation.Add($"전투 이득 · 승리 보상 {victoryPoints}점의 절반을 반영해 +{reward}점");
                explanation.Add($"긴장 · 예상 잔여 체력 {margin}% · max(0, {maximumDrama} − |{margin} − {closeMargin}|) = +{drama}점");
                string reason = !expectedVictory ? "예상 패배" : percent < 50 ? "현재 체력 50% 미만" : "기본 전투 위험";
                explanation.Add($"위험 감점 · {reason} −{risk}점");
                if (recentPenalty > 0) explanation.Add($"위험 감점 · 최근 결과 {lastScore}점으로 전투 위험 −{recentPenalty}점 추가");
                if (!hasHealth) explanation.Add($"추첨 제외 · 현재 체력 {percent}%가 30% 이하");
                if (!expectedVictory) explanation.Add($"추첨 제외 · 예상 잔여 체력 {remaining}, 생존하기 어려움");
                if (!combatRow) explanation.Add("추첨 제외 · 맵 1~2행의 무작위 전투 제한");
            }
            return new RpgEncounterScore(reward, risk + recentPenalty, drama, variety, remaining,
                hasHealth && expectedVictory && combatRow);
        }

        private static int EstimatedHealth(CombatDefinition enemy, RpgPlayerState player)
        {
            int basic = Math.Max(1, player.PhysicalAttack - enemy.defense);
            int skill = Math.Max(1, player.SkillPower - enemy.defense / 2);
            int guard = Math.Max(1, player.PhysicalAttack / 3 - enemy.defense);
            int hit = Math.Max(1, enemy.attack - player.Armor);
            long best = (Math.Max(0, (enemy.maxHealth - 1) / basic)) * (long)hit;
            if (enemy.focus > 0)
            {
                long hp = (long)enemy.maxHealth - (long)skill * enemy.focus;
                long cost = Math.Min(enemy.focus, (enemy.maxHealth - 1) / skill) * (long)hit;
                if (hp > 0)
                {
                    long pairs = (hp - 1) / ((long)guard + skill);
                    cost += pairs * ((hit + 1) / 2 + (long)hit);
                    if (hp - pairs * (guard + (long)skill) > guard) cost += (hit + 1) / 2;
                }
                best = Math.Min(best, cost);
            }
            return (int)Math.Max(int.MinValue, player.Health - best);
        }

        private static bool ChoicePasses(EventChoice choice, RpgPlayerState player)
            => !choice.useStatCheck || player.GetStat(choice.checkStat) >= choice.minimumStat;

        private static int BestChoice(List<EventChoice> choices, RpgPlayerState player, int healthPercent, out EventChoice selected)
        {
            int best = -60;
            selected = null;
            foreach (var choice in choices)
            {
                var outcome = ChoicePasses(choice, player) ? choice.success : choice.failure;
                int value = OutcomeValue(outcome, player, healthPercent, player.Health);
                if (selected != null && value <= best) continue;
                best = value;
                selected = choice;
            }
            return best;
        }

        private static int OutcomeValue(EventOutcome outcome, RpgPlayerState player, int healthPercent, int currentHealth,
            List<string> explanation = null)
        {
            int score = 0;
            foreach (var change in outcome.stats)
            {
                int steps = Math.Max(-3, Math.Min(3, change.amount));
                int points = steps * 12;
                score += points;
                if (points != 0) explanation?.Add($"{RpgPlayerState.StatName(change.stat)} {change.amount:+0;-0} · 반영 {steps:+0;-0} × 12점 = {points:+0;-0}점");
            }
            int gain = Math.Min(Math.Max(0, outcome.healthChange), player.MaxHealth - currentHealth);
            int healUnits = Math.Min(24, gain), healMultiplier = healthPercent <= 45 ? 2 : 1;
            int healPoints = healUnits * healMultiplier;
            score += healPoints;
            if (outcome.healthChange > 0) explanation?.Add($"체력 회복 {outcome.healthChange} · 반영 {healUnits} × {healMultiplier}점 = +{healPoints}점");
            int damage = (int)Math.Min(30, Math.Max(0L, -(long)outcome.healthChange));
            int damageMultiplier = healthPercent <= 45 ? 3 : 1, damagePoints = damage * damageMultiplier;
            score -= damagePoints;
            if (damage > 0) explanation?.Add($"체력 피해 {-(long)outcome.healthChange} · 반영 {damage} × {damageMultiplier}점 = −{damagePoints}점");
            int maxHealthPoints = Math.Max(-10, Math.Min(10, outcome.maxHealthChange));
            score += maxHealthPoints;
            if (maxHealthPoints != 0) explanation?.Add($"최대 체력 {outcome.maxHealthChange:+0;-0} · {maxHealthPoints:+0;-0}점");
            foreach (var loot in outcome.rewards)
            {
                bool newItem = player.CountItem(loot.item) == 0;
                int units = Math.Min(4, loot.amount), unitPoints = newItem ? 5 : 2;
                int points = units * unitPoints;
                score += points;
                explanation?.Add($"{loot.item.displayName} {loot.amount}개 · {(newItem ? "미보유" : "보유 중")} · 반영 {units} × {unitPoints}점 = +{points}점");
            }
            int capped = Math.Max(-60, Math.Min(60, score));
            if (capped != score) explanation?.Add($"결과 점수 제한 · {score}점 → {capped}점 (−60~60점)");
            return capped;
        }

        internal static int OutcomeScore(EventOutcome outcome, RpgPlayerState player)
            => Math.Max(-60, OutcomeValue(outcome, player, (int)(100L * player.Health / player.MaxHealth), player.Health));

        public static int CombatResultScore(bool victory, bool fled, int playerHealth, int playerMaxHealth, int enemyHealth, int enemyMaxHealth)
        {
            if (fled) return 5;
            bool close = victory ? 5L * playerHealth <= playerMaxHealth : 5L * enemyHealth <= enemyMaxHealth;
            return close ? (victory ? 90 : 85) : (victory ? 40 : 12);
        }
    }
}
