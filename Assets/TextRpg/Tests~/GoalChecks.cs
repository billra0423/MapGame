using System;
using System.IO;
using System.Reflection;
using MapGame.TextRpg;

static class GoalChecks
{
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static (RpgPlayerState p, RpgEventMap m, RpgEventSession s, RpgProgressCatalog catalog) Setup(bool combat = true)
    {
        var p = new RpgPlayerState();
        var ordinary = new RpgEvent { persistentId = "goal-ordinary" };
        var wolf = new RpgEvent { persistentId = "goal-wolf", combat = combat ? new CombatDefinition { maxHealth = 1, attack = 0 } : null };
        var m = new RpgEventMap { persistentId = "goal-map", defaultEvent = ordinary };
        m.overrides.Add(new CellEvent { column = 2, row = 2, encounter = wolf });
        return (p, m, new RpgEventSession(p), new RpgProgressCatalog(m, p));
    }
    static void Resolve(RpgEventSession s, RpgEventMap m, int column, int row)
    {
        Assert(s.TryEnter(m, column, row, out string error), error);
        while (s.HasPendingChoice) Assert(s.TryChoose(0, out error), error);
    }
    static void Complete(RpgEventSession s, RpgEventMap m)
    {
        Resolve(s, m, 0, 1); Resolve(s, m, 1, 2); Resolve(s, m, 2, 2);
        Resolve(s, m, 3, 2); Resolve(s, m, 4, 3); Resolve(s, m, 5, 4);
    }
    public static void Run(Action<string, Action> check)
    {
        check("expedition counts distinct resolved cells rather than visits", () => {
            var x = Setup();
            Assert(x.s.CompletedCellCount == 0 && !RpgExpeditionGoalRules.IsComplete(x.s), "goal began complete");
            Assert(x.s.TryEnter(x.m, 0, 1, out _), "initial entry");
            Assert(x.s.CompletedCellCount == 0 && !x.s.IsCellCompleted(0, 1), "mere visit counted");
            Assert(x.s.TryChoose(1, out _), "resolve");
            Assert(x.s.CompletedCellCount == 1 && x.s.TryVisit(x.m, 0, 1, out _)
                && x.s.CompletedCellCount == 1, "revisit changed distinct count");
            Assert(!x.s.IsCellCompleted(-1, 1) && !x.s.TryAcknowledgeExpedition(out _), "invalid cell or incomplete acknowledgment");
        });
        check("six completed cells require both the actual wolf and spring", () => {
            var x = Setup();
            Resolve(x.s, x.m, 0, 1); Resolve(x.s, x.m, 1, 1); Resolve(x.s, x.m, 2, 1);
            Resolve(x.s, x.m, 3, 1); Resolve(x.s, x.m, 4, 1); Resolve(x.s, x.m, 5, 1);
            Assert(x.s.CompletedCellCount == 6 && !RpgExpeditionGoalRules.IsComplete(x.s), "count alone completed goal");
            Resolve(x.s, x.m, 2, 2);
            Assert(!RpgExpeditionGoalRules.IsComplete(x.s), "spring was optional");
            Resolve(x.s, x.m, 5, 4);
            Assert(RpgExpeditionGoalRules.IsComplete(x.s), "required route never completed");
        });
        check("ordinary content at C2 cannot count as defeating the wolf", () => {
            var x = Setup(false); Complete(x.s, x.m);
            Assert(x.s.IsCellCompleted(2, 2) && !x.s.IsCombatCellCompleted(2, 2)
                && !RpgExpeditionGoalRules.IsComplete(x.s), "ordinary C2 was a combat victory");
        });
        check("short six-cell route completes and acknowledgment grants no extra outcome", () => {
            var x = Setup(); Complete(x.s, x.m);
            Assert(x.s.CompletedCellCount == 6 && RpgExpeditionGoalRules.IsComplete(x.s), "six-cell route missing");
            string before = Json(x.s.Player.CaptureProgress());
            Assert(x.s.TryAcknowledgeExpedition(out string error) && x.s.ExpeditionAcknowledged, error);
            Assert(before == Json(x.s.Player.CaptureProgress()) && x.s.CompletedCellCount == 6, "goal acknowledgment granted an extra outcome");
            Assert(x.s.TryAcknowledgeExpedition(out _) && before == Json(x.s.Player.CaptureProgress()), "repeated acknowledgment changed player");
        });
        check("goal acknowledgment JSON survives reload and new session resets it", () => {
            var x = Setup(); Complete(x.s, x.m); Assert(x.s.TryAcknowledgeExpedition(out _), "ack");
            string folder = Path.GetFullPath(Path.Combine("Temp", "GoalChecks-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(folder); string file = Path.Combine(folder, "goal.json");
            try
            {
                var data = RpgProgressStore.Capture(x.catalog, x.s, 5, 4);
                Assert(RpgProgressStore.TrySave(file, data, x.catalog, out string error), error);
                Assert(RpgProgressStore.TryLoad(file, x.catalog, out data, out error), error);
                var p = RpgPlayerState.FromProgress(data.player, x.catalog);
                var restored = RpgEventSession.FromProgress(p, x.m, data.session);
                Assert(RpgExpeditionGoalRules.IsComplete(restored) && restored.ExpeditionAcknowledged && restored.CompletedCellCount == 6, "saved goal facts or acknowledgment lost");
                Assert(restored.TryEnter(x.m, 6, 4, out _), "completion prevented free exploration");
                Assert(x.catalog.Validate(RpgProgressStore.Capture(x.catalog, restored, 6, 4), out error), error);
                var fresh = new RpgEventSession(new RpgPlayerState());
                Assert(!fresh.ExpeditionAcknowledged && fresh.CompletedCellCount == 0, "new expedition inherited acknowledgment");
            }
            finally { if (File.Exists(file)) File.Delete(file); Directory.Delete(folder); }
        });
        check("forged goal acknowledgment without completed facts is rejected", () => {
            var x = Setup(); var data = RpgProgressStore.Capture(x.catalog, x.s, 0, 1);
            data.session.expeditionAcknowledged = true;
            Assert(!x.catalog.Validate(data, out _), "forged acknowledgment accepted");
            data.session.expeditionAcknowledged = false;
            Assert(x.catalog.Validate(data, out string error), error);
        });
        check("fleeing and dying cannot acknowledge a completed expedition", () => {
            var x = Setup();
            Assert(x.s.TryEnter(x.m, 2, 2, out _), "combat entry");
            for (int turn = 0; turn < 100 && x.s.HasPendingChoice; turn++) Assert(x.s.TryChoose(3, out _), "flee request");
            Assert(!x.s.HasPendingChoice && !x.s.IsCellCompleted(2, 2) && !x.s.IsCombatCellCompleted(2, 2), "flee completed wolf");
            x = Setup(); Complete(x.s, x.m);
            typeof(RpgPlayerState).GetField("health", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(x.p, 0);
            Assert(!x.s.TryAcknowledgeExpedition(out _), "dead player acknowledged victory");
        });
    }
    static string Json(object value) => UnityEngine.JsonUtility.ToJson(value);
}
