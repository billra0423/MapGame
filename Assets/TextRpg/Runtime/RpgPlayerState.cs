using System;
using System.Collections.Generic;
using UnityEngine;

namespace MapGame.TextRpg
{
    [Serializable]
    public sealed class RpgPlayerState
    {
        [SerializeField, Min(1)] private int maxHealth = 100;
        [SerializeField, Min(0)] private int health = 100;
        [SerializeField, Min(0)] private int strength = 5, agility = 5, intelligence = 5, luck = 5;
        [SerializeField] private List<ItemAmount> inventory = new List<ItemAmount>();

        public int MaxHealth => Math.Max(1, maxHealth);
        public int Health => Math.Max(0, Math.Min(MaxHealth, health));
        public bool IsAlive => Health > 0;
        // Derived combat values keep the four authored stats meaningful without a second stat sheet.
        public int PhysicalAttack => CombatValue(4L + 2L * GetStat(RpgStat.Strength));
        public int SkillPower => CombatValue(6L + 3L * GetStat(RpgStat.Intelligence));
        public int Armor => Math.Min(1000000, GetStat(RpgStat.Agility) / 3);
        public int CriticalChance => (int)Math.Min(40L, 5L + 2L * GetStat(RpgStat.Luck));

        public static string StatName(RpgStat stat) => stat switch
        {
            RpgStat.Strength => "힘",
            RpgStat.Agility => "민첩",
            RpgStat.Intelligence => "지능",
            RpgStat.Luck => "행운",
            _ => stat.ToString()
        };

        internal static int CombatValue(long value) => (int)Math.Max(1, Math.Min(1000000L, value));
        internal void TakeCombatDamage(int amount) { health = Math.Max(0, Health - Math.Max(0, amount)); }

        internal int RecoverHealth(int amount)
        {
            int before = Health;
            int restored = Math.Min(Math.Max(0, amount), MaxHealth - before);
            health = before + restored;
            return restored;
        }
        // A missing serialized list is an empty bag, including older scene/prefab data.
        private List<ItemAmount> Items => inventory ?? (inventory = new List<ItemAmount>());
        public IReadOnlyList<ItemAmount> Inventory => Items;

        internal RpgPlayerProgress CaptureProgress()
        {
            var result = new RpgPlayerProgress { maxHealth = MaxHealth, health = Health,
                strength = GetStat(RpgStat.Strength), agility = GetStat(RpgStat.Agility),
                intelligence = GetStat(RpgStat.Intelligence), luck = GetStat(RpgStat.Luck) };
            var seen = new HashSet<RpgItem>();
            foreach (ItemAmount stack in Items)
                if (stack != null && stack.item != null && CountItem(stack.item) > 0 && seen.Add(stack.item))
                    result.inventory.Add(new RpgSavedItem { id = stack.item.persistentId, amount = CountItem(stack.item) });
            return result;
        }

        internal static RpgPlayerState FromProgress(RpgPlayerProgress data, RpgProgressCatalog catalog)
        {
            var result = new RpgPlayerState { maxHealth = data.maxHealth, health = data.health,
                strength = data.strength, agility = data.agility, intelligence = data.intelligence, luck = data.luck };
            foreach (RpgSavedItem stack in data.inventory)
                result.AddItem(catalog.GetItem(stack.id), stack.amount);
            return result;
        }

        internal RpgPlayerState Copy()
        {
            var result = new RpgPlayerState { maxHealth = MaxHealth, health = Health,
                strength = GetStat(RpgStat.Strength), agility = GetStat(RpgStat.Agility),
                intelligence = GetStat(RpgStat.Intelligence), luck = GetStat(RpgStat.Luck) };
            var seen = new HashSet<RpgItem>();
            foreach (ItemAmount stack in Items)
                if (stack != null && stack.item != null && CountItem(stack.item) > 0 && seen.Add(stack.item))
                    result.AddItem(stack.item, CountItem(stack.item));
            return result;
        }

        public int GetStat(RpgStat stat)
        {
            switch (stat)
            {
                case RpgStat.Strength: return Math.Max(0, strength);
                case RpgStat.Agility: return Math.Max(0, agility);
                case RpgStat.Intelligence: return Math.Max(0, intelligence);
                case RpgStat.Luck: return Math.Max(0, luck);
                default: throw new ArgumentOutOfRangeException(nameof(stat));
            }
        }

        internal static int AddClamped(int value, long change, int minimum)
            => (int)Math.Max(minimum, Math.Min(int.MaxValue, (long)value + change));

        public int CountItem(RpgItem item)
        {
            if (item == null) return 0;
            long total = 0;
            foreach (ItemAmount stack in Items)
                if (stack != null && stack.item == item) total += Math.Max(0, stack.amount);
            return (int)Math.Min(int.MaxValue, total);
        }

        public void AddItem(RpgItem item, int amount)
        {
            if (item == null || amount <= 0) throw new ArgumentException("아이템과 양수 수량이 필요합니다.");
            SetItemCount(item, AddClamped(CountItem(item), amount, 0));
        }

        internal void SetItemCount(RpgItem item, int count)
        {
            // Keep the first stack in its existing bag slot. Rewards and partial costs
            // must not reshuffle the visible bag or move an item to another page.
            List<ItemAmount> items = Items;
            ItemAmount existing = null;
            int write = 0;
            for (int read = 0; read < items.Count; read++)
            {
                ItemAmount stack = items[read];
                if (stack == null) continue;
                if (stack.item == item)
                {
                    if (existing != null || count <= 0) continue;
                    stack.amount = count;
                    existing = stack;
                }
                items[write++] = stack;
            }
            items.RemoveRange(write, items.Count - write);
            if (existing == null && count > 0) items.Add(new ItemAmount { item = item, amount = count });
        }

        internal void Apply(EventOutcome result)
        {
            int oldHealth = Health;
            maxHealth = AddClamped(MaxHealth, result.maxHealthChange, 1);
            health = Math.Min(maxHealth, AddClamped(oldHealth, result.healthChange, 0));
            foreach (StatChange change in result.stats)
            {
                int next = AddClamped(GetStat(change.stat), change.amount, 0);
                switch (change.stat)
                {
                    case RpgStat.Strength: strength = next; break;
                    case RpgStat.Agility: agility = next; break;
                    case RpgStat.Intelligence: intelligence = next; break;
                    case RpgStat.Luck: luck = next; break;
                }
            }
            foreach (ItemAmount reward in result.rewards) AddItem(reward.item, reward.amount);
        }
    }
}
