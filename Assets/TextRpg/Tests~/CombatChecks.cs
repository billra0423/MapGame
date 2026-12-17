using System;
using System.IO;
using System.Reflection;
using MapGame.TextRpg;

static class CombatChecks
{
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Stat(RpgPlayerState player, string name, int value)
        => typeof(RpgPlayerState).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(player, value);
    static (RpgPlayerState p, RpgEvent e, RpgEventMap m, RpgEventSession s) Setup(int hp = 400)
    {
        var p = new RpgPlayerState();
        var e = new RpgEvent { persistentId = "combat-event", combat = new CombatDefinition { maxHealth = hp, attack = 12, defense = 2, agility = 5 } };
        var m = new RpgEventMap { persistentId = "combat-map", defaultEvent = e };
        var s = new RpgEventSession(p);
        Assert(s.TryEnter(m, 0, 1, out string error), error);
        return (p, e, m, s);
    }
    static void Act(RpgEventSession session, int action)
        => Assert(session.TryChoose(action, out string error), error);

    public static void Run(Action<string, Action> check)
    {
        check("pre-combat version-one ordinary map signature remains byte identical", () => {
            var p = new RpgPlayerState();
            var e = new RpgEvent { persistentId = "legacy-event" };
            var m = new RpgEventMap { persistentId = "legacy-map", defaultEvent = e };
            Assert(new RpgProgressCatalog(m, p).Signature == "127d1aee1e7d2229dfed5e3857e1cd073a7e51a4a78a840bcbe8b9a318e89ef9", "ordinary signatures changed");
        });
        check("combat supplies four actions and blocks movement and item experiments", () => {
            var x = Setup(); var item = new RpgItem(); x.p.AddItem(item, 1);
            Assert(x.s.IsInCombat && x.s.CurrentChoices.Count == 4 && x.s.Combat.EnemyHealth == 400, "combat did not open");
            Assert(!x.s.TryVisit(x.m, 1, 1, out _) && !x.s.TryUseItem(item, out _) && x.p.CountItem(item) == 1, "combat was bypassed");
            Assert(!x.s.TryChoose(4, out _) && x.s.Combat.Round == 1, "invalid action spent a turn");
        });
        check("strength and intelligence independently increase physical and skill damage", () => {
            var weak = Setup(); var strong = Setup();
            Stat(strong.p, "strength", 10); Act(weak.s, 0); Act(strong.s, 0);
            Assert(strong.s.Combat.EnemyHealth < weak.s.Combat.EnemyHealth, "strength had no effect");
            weak = Setup(); strong = Setup(); Stat(strong.p, "intelligence", 10);
            Act(weak.s, 2); Act(strong.s, 2);
            Assert(strong.s.Combat.EnemyHealth < weak.s.Combat.EnemyHealth && strong.s.Combat.Focus == 2, "intelligence or focus ignored");
        });
        check("guard reduces the same counterattack and recovers bounded focus", () => {
            var attack = Setup(); var guard = Setup();
            // A retained random state reproduces the same enemy-counter roll for comparison.
            var snapshot = guard.s.CaptureProgress();
            snapshot.combat.randomState = 100;
            var guardSession = RpgEventSession.FromProgress(guard.p, guard.m, snapshot);
            snapshot.combat.randomState = 100;
            var attackSession = RpgEventSession.FromProgress(attack.p, attack.m, snapshot);
            Stat(attack.p, "luck", 0);
            // Attack consumes one critical roll before the counter; guard consumes only the counter roll.
            // With equal agility, neither turn can evade, so both receive the same raw counter.
            Act(attackSession, 0); Act(guardSession, 1);
            Assert(guard.p.Health > attack.p.Health && guardSession.Combat.EnemyHealth < 400, "guard did not mitigate/chip");
            Act(guardSession, 2); Assert(guardSession.Combat.Focus == 2, "skill did not spend focus");
            Act(guardSession, 1); Assert(guardSession.Combat.Focus == 3, "guard did not recover focus");
            Act(guardSession, 1); Assert(guardSession.Combat.Focus == 3, "focus exceeded cap");
        });
        check("exhausted skill rejects without damage turn or random mutation", () => {
            var x = Setup(1000000); x.e.combat.attack = 0;
            for (int i = 0; i < 3; i++) Act(x.s, 2);
            int hp = x.p.Health, enemy = x.s.Combat.EnemyHealth, round = x.s.Combat.Round, random = x.s.Combat.RandomState;
            Assert(!x.s.CanChoose(2, out _) && !x.s.TryChoose(2, out _) && x.p.Health == hp && x.s.Combat.EnemyHealth == enemy
                && x.s.Combat.Round == round && x.s.Combat.RandomState == random, "rejected skill mutated state");
            Act(x.s, 1); Assert(x.s.CanChoose(2, out _) && x.s.Combat.Focus == 1, "guard cannot restore skill availability");
        });
        check("victory grants authored rewards and stat growth exactly once", () => {
            var x = Setup(1); var loot = new RpgItem { persistentId = "combat-loot" };
            x.e.combat.victory.rewards.Add(new ItemAmount { item = loot, amount = 2 });
            x.e.combat.victory.stats.Add(new StatChange { stat = RpgStat.Strength, amount = 1 });
            Act(x.s, 0);
            Assert(!x.s.IsInCombat && !x.s.HasPendingChoice && x.s.LastCheckSucceeded && x.p.CountItem(loot) == 2
                && x.p.GetStat(RpgStat.Strength) == 6, "victory outcome missing");
            Assert(!x.s.TryChoose(0, out _) && x.s.TryVisit(x.m, 0, 1, out _) && !x.s.HasPendingChoice
                && x.p.CountItem(loot) == 2, "victory replayed");
        });
        check("defeat persists death without leaving a pending combat", () => {
            var x = Setup(1000000); Stat(x.p, "health", 1); x.e.combat.attack = 1000000;
            Act(x.s, 0);
            Assert(!x.p.IsAlive && !x.s.HasPendingChoice && !x.s.IsInCombat && !x.s.TryVisit(x.m, 1, 1, out _), "defeat gate failed");
            var catalog = new RpgProgressCatalog(x.m, x.p);
            Assert(catalog.Validate(RpgProgressStore.Capture(catalog, x.s, 0, 1), out string error), error);
        });
        check("successful flee gives no rewards and the same cell can be retried", () => {
            var x = Setup(); Stat(x.p, "agility", 100); x.e.combat.attack = 0;
            for (int attempt = 0; attempt < 10 && x.s.HasPendingChoice; attempt++) Act(x.s, 3);
            Assert(!x.s.HasPendingChoice && !x.s.LastCheckSucceeded && x.p.Inventory.Count == 0, "flee did not finish cleanly");
            Assert(x.s.TryVisit(x.m, 0, 1, out string error) && x.s.IsInCombat && x.s.Combat.EnemyHealth == 400, error ?? "flee marked cell complete");
        });
        check("all combat stats remain safe at extreme player values", () => {
            var x = Setup(1000000);
            x.e.combat.defense = 0;
            foreach (string name in new[] { "strength", "agility", "intelligence", "luck" }) Stat(x.p, name, int.MaxValue);
            Assert(x.p.PhysicalAttack == 1000000 && x.p.SkillPower == 1000000 && x.p.Armor == 1000000 && x.p.CriticalChance == 40
                && x.s.EscapeChance == 95, "derived stat overflow");
            Act(x.s, 2); Assert(!x.s.HasPendingChoice, "extreme skill damage wrapped");
        });
        check("mid-combat JSON roundtrip preserves enemy health focus round and next random turn", () => {
            var x = Setup(); var catalog = new RpgProgressCatalog(x.m, x.p);
            Act(x.s, 2); Act(x.s, 1);
            string folder = Path.GetFullPath(Path.Combine("Temp", "CombatChecks-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(folder); string path = Path.Combine(folder, "progress.json");
            try
            {
                var data = RpgProgressStore.Capture(catalog, x.s, 0, 1);
                Assert(RpgProgressStore.TrySave(path, data, catalog, out string error), error);
                Assert(RpgProgressStore.TryLoad(path, catalog, out RpgProgress loaded, out error), error);
                var restoredPlayer = RpgPlayerState.FromProgress(loaded.player, catalog);
                var restored = RpgEventSession.FromProgress(restoredPlayer, x.m, loaded.session);
                Assert(restored.IsInCombat && restored.Combat.EnemyHealth == x.s.Combat.EnemyHealth && restored.Combat.Focus == 3
                    && restored.Combat.Round == 3 && restored.Combat.RandomState == x.s.Combat.RandomState, "battle checkpoint changed");
                Act(x.s, 0); Act(restored, 0);
                Assert(restored.Combat.EnemyHealth == x.s.Combat.EnemyHealth && restoredPlayer.Health == x.p.Health
                    && restored.Combat.RandomState == x.s.Combat.RandomState && restored.LastNarrative == x.s.LastNarrative,
                    "reload rerolled the same next turn");
            }
            finally { foreach (string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
        });
        check("invalid combat saves and modified enemy rules are rejected", () => {
            var x = Setup(); var catalog = new RpgProgressCatalog(x.m, x.p);
            Func<RpgProgress> capture = () => RpgProgressStore.Capture(catalog, x.s, 0, 1);
            var data = capture(); data.session.combat = null; Assert(!catalog.Validate(data, out _), "missing battle state accepted");
            data = capture(); data.session.combat.enemyHealth = 0; Assert(!catalog.Validate(data, out _), "resolved enemy left pending");
            data = capture(); data.session.combat.focus = 4; Assert(!catalog.Validate(data, out _), "extra focus accepted");
            data = capture(); data.session.combat.randomState = 0; Assert(!catalog.Validate(data, out _), "invalid RNG accepted");
            data = capture(); x.e.combat.attack++;
            Assert(!new RpgProgressCatalog(x.m, x.p).Validate(data, out _), "changed enemy rules accepted");
        });
        check("invalid combat content fails before any player mutation", () => {
            foreach (Action<CombatDefinition> invalidate in new Action<CombatDefinition>[] {
                c => c.maxHealth = 0, c => c.defense = -1, c => c.focus = 10, c => c.victory = null })
            {
                var x = Setup(); invalidate(x.e.combat);
                Assert(!x.s.TryChoose(0, out _) && x.p.Health == 100 && x.s.Combat.Round == 1, "invalid combat partially applied");
            }
        });
    }
}
