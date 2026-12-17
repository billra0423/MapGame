using System;
using MapGame.TextRpg;

static class RecoveryChecks
{
    public static void Run(Action<string, Action> check)
    {
        check("direct recovery consumes one item, caps HP, and preserves a pending scene", () =>
        {
            var player = new RpgPlayerState();
            player.TakeCombatDamage(5);
            var bandage = new RpgItem { selfHeal = 12 };
            player.AddItem(bandage, 2);
            var encounter = new RpgEvent { narrative = "정찰 중" };
            var map = new RpgEventMap { defaultEvent = encounter };
            var session = new RpgEventSession(player);
            Require(session.TryEnter(map, 0, 1, out _), "pending event did not open");
            Require(session.CanUseRecoveryItem(bandage, out _) && player.CountItem(bandage) == 2, "item preview spent the item");
            Require(session.TryUseRecoveryItem(bandage, out string message) && message.Contains("+5"), "actual recovery amount was not reported");
            Require(player.Health == 100 && player.CountItem(bandage) == 1 && session.ActiveEvent == encounter &&
                session.LastNarrative == "정찰 중" && session.CompletedCellCount == 0, "recovery changed the pending event");
            Require(!session.TryUseRecoveryItem(bandage, out _) && player.CountItem(bandage) == 1, "full HP spent the item");
        });
        check("zero HP, non-consumables and depleted items cannot use direct recovery", () =>
        {
            var player = new RpgPlayerState();
            var session = new RpgEventSession(player);
            var stick = new RpgItem();
            var bandage = new RpgItem { selfHeal = 12 };
            player.AddItem(stick, 1);
            player.TakeCombatDamage(20);
            Require(!session.TryUseRecoveryItem(stick, out _) && player.CountItem(stick) == 1, "ordinary item was consumed");
            Require(!session.TryUseRecoveryItem(bandage, out _) && player.Health == 80, "unowned item was used");
            player.AddItem(bandage, 1);
            Require(session.TryUseRecoveryItem(bandage, out _) && player.Health == 92, "no-event recovery failed");
            Require(!session.TryUseRecoveryItem(bandage, out _), "depleted item was used again");
            player.TakeCombatDamage(92);
            player.AddItem(bandage, 1);
            Require(!session.TryUseRecoveryItem(bandage, out _) && player.Health == 0 && player.CountItem(bandage) == 1, "recovery revived a defeated player");
        });
        check("battle recovery spends a turn, triggers the regular counter, and restores from save", () =>
        {
            var initial = new RpgPlayerState();
            var herb = new RpgItem { persistentId = "herb", selfHeal = 24 };
            initial.AddItem(herb, 1);
            initial.TakeCombatDamage(40);
            var enemy = new RpgEvent
            {
                persistentId = "battle",
                combat = new CombatDefinition { maxHealth = 60, attack = 11, agility = 100 }
            };
            var map = new RpgEventMap { persistentId = "recovery-map", defaultEvent = enemy };
            var catalog = new RpgProgressCatalog(map, initial);
            var session = new RpgEventSession(initial.Copy());
            Require(session.TryEnter(map, 0, 1, out _), "battle did not open");
            Require(!session.TryUseItem(herb, out _), "ordinary event experimentation became available in battle");
            Require(session.TryUseRecoveryItem(herb, out _) && session.Player.Health == 74 &&
                session.Combat.Round == 2 && session.Combat.EnemyHealth == 60 && session.Combat.Focus == 3 &&
                session.Player.CountItem(herb) == 0 && session.LastNarrative.Contains("10 피해"), "incorrect recovery turn");
            var saved = RpgProgressStore.Capture(catalog, session, 0, 1);
            Require(catalog.Validate(saved, out _), "recovery save failed validation");
            var restored = RpgEventSession.FromProgress(RpgPlayerState.FromProgress(saved.player, catalog), map, saved.session);
            Require(restored.Player.Health == 74 && restored.Player.CountItem(herb) == 0 &&
                restored.Combat.Round == 2 && restored.Combat.RandomState == session.Combat.RandomState, "recovery save lost state");
        });
    }

    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
