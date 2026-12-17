using System;
using UnityEngine;

namespace MapGame.TextRpg
{
    [Serializable]
    public sealed class CombatDefinition
    {
        public string enemyName = "숲의 위협";
        [Min(1)] public int maxHealth = 36;
        [Min(0)] public int attack = 9;
        [Min(0)] public int defense = 2;
        [Min(0)] public int agility = 4;
        [Range(0, 9)] public int focus = 3;
        public EventOutcome victory = new EventOutcome { narrative = "위협을 물리치고 주변을 살폈다." };

        public bool IsValid(out string error)
        {
            error = "전투의 적 이름·체력·공격·방어·민첩·집중과 승리 보상을 확인하세요.";
            if (string.IsNullOrWhiteSpace(enemyName) || maxHealth < 1 || maxHealth > 1000000 ||
                attack < 0 || attack > 1000000 || defense < 0 || defense > 1000000 ||
                agility < 0 || agility > 1000000 || focus < 0 || focus > 9 || !RpgEvent.ValidOutcome(victory)) return false;
            error = null;
            return true;
        }
    }

    [Serializable]
    public sealed class RpgCombatProgress
    {
        public int enemyHealth, round, focus, randomState;
    }

    // The complete turn state is owned by a session, never by a shared event asset.
    public sealed class RpgCombatState
    {
        public int EnemyHealth { get; private set; }
        public int Round { get; private set; }
        public int Focus { get; private set; }
        public int RandomState { get; private set; }

        internal RpgCombatState(CombatDefinition definition, string eventId, int cell)
        {
            EnemyHealth = definition.maxHealth;
            Round = 1;
            Focus = definition.focus;
            long seed = cell + 1;
            foreach (char character in eventId ?? "combat") seed = (seed * 31 + character) % 2147483646;
            RandomState = (int)seed + 1;
        }

        private RpgCombatState() { }
        internal static RpgCombatState Restore(RpgCombatProgress data)
            => new RpgCombatState { EnemyHealth = data.enemyHealth, Round = data.round, Focus = data.focus, RandomState = data.randomState };
        internal RpgCombatProgress Capture()
            => new RpgCombatProgress { enemyHealth = EnemyHealth, round = Round, focus = Focus, randomState = RandomState };
        internal static bool IsValid(RpgCombatProgress data, CombatDefinition definition)
            => data != null && data.enemyHealth > 0 && data.enemyHealth <= definition.maxHealth &&
                data.round >= 1 && data.round <= 1000000 && data.focus >= 0 && data.focus <= definition.focus &&
                data.randomState > 0 && data.randomState < 2147483647;
        internal static bool IsEmpty(RpgCombatProgress data)
            => data == null || (data.enemyHealth == 0 && data.round == 0 && data.focus == 0 && data.randomState == 0);
        internal int Roll()
        {
            RandomState = (int)((long)RandomState * 48271 % 2147483647);
            return RandomState % 100;
        }
        internal void SpendFocus() { Focus--; }
        internal void RecoverFocus(int maximum) { Focus = Math.Min(maximum, Focus + 1); }
        internal void DamageEnemy(int amount) { EnemyHealth = Math.Max(0, EnemyHealth - amount); }
        internal void NextRound() { Round = Math.Min(1000000, Round + 1); }
    }
}
