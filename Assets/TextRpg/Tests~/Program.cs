using System;
using System.Collections.Generic;
using System.Reflection;
using MapGame.TextRpg;

static class Program
{
    static int passed;
    static int failed;
    static void Assert(bool condition, string message)
    { if (!condition) throw new Exception(message); }
    static void Check(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception error) { failed++; Console.Error.WriteLine("FAIL " + name + ": " + error.Message); }
    }
    static void SetInventory(RpgPlayerState player, List<ItemAmount> inventory)
        => typeof(RpgPlayerState).GetField("inventory", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(player, inventory);
    static RpgItem TaggedItem(string tag = "Test", int level = 1)
    {
        var item = new RpgItem();
        item.tags.Add(new ItemTagLevel { tag = tag, level = level });
        return item;
    }
    static (RpgPlayerState p, RpgEvent e, RpgEventMap m, RpgEventSession s) Setup()
    {
        var p = new RpgPlayerState();
        var e = new RpgEvent();
        var m = new RpgEventMap { defaultEvent = e };
        return (p, e, m, new RpgEventSession(p));
    }
    static void Enter(RpgEventSession s, RpgEventMap m, int col = 0, int row = 1)
    { Assert(s.TryEnter(m, col, row, out string error), error); }
    static void Choose(RpgEventSession s, int index = 0)
    { Assert(s.TryChoose(index, out string error), error); }
    static void Main()
    {
        RecoveryChecks.Run(Check);
        AdaptiveEncounterChecks.Run(Check);
        PersistenceChecks.Run(Check);
        CombatChecks.Run(Check);
        GoalChecks.Run(Check);
        Check("all 150 cells have a default event", () => {
            var x = Setup(); Assert(x.m.IsValid(out _), "map invalid");
            for (int r = 1; r <= 10; r++) for (int c = 0; c < 15; c++)
                Assert(x.m.GetEvent(c, r) == x.e, "cell missing");
            Assert(x.m.GetEvent(-1, 1) == null && x.m.GetEvent(0, 11) == null, "bounds");
        });
        Check("at least two choices enforced", () => {
            var x = Setup(); x.e.choices.RemoveAt(1);
            Assert(!x.s.TryEnter(x.m, 0, 1, out _), "invalid event entered");
        });
        Check("stat equality succeeds and stats change", () => {
            var x = Setup(); var c = x.e.choices[0]; c.useStatCheck = true; c.minimumStat = 5;
            c.success.stats.Add(new StatChange { stat = RpgStat.Agility, amount = 2 });
            Enter(x.s, x.m); Choose(x.s);
            Assert(x.s.LastCheckSucceeded && x.p.GetStat(RpgStat.Agility) == 7, "threshold or stats");
        });
        Check("duplicate submissions cannot grant rewards twice", () => {
            var x = Setup(); var item = TaggedItem();
            x.e.choices[0].success.rewards.Add(new ItemAmount { item = item });
            Enter(x.s, x.m); Choose(x.s);
            Assert(!x.s.TryChoose(0, out _) && x.p.CountItem(item) == 1, "double reward");
        });
        Check("completion is per cell, not shared event asset", () => {
            var x = Setup(); Enter(x.s, x.m); Choose(x.s);
            Assert(!x.s.TryEnter(x.m, 0, 1, out _), "completed cell reopened");
            Enter(x.s, x.m, 1, 1); Choose(x.s);
            Assert(x.e.choices.Count == 2, "shared asset changed");
        });
        Check("pending event cannot be replaced", () => {
            var x = Setup(); Enter(x.s, x.m);
            Assert(!x.s.TryEnter(x.m, 1, 1, out _) && x.s.ActiveEvent == x.e, "pending overwritten");
        });
        Check("repeatable events can reopen", () => {
            var x = Setup(); x.e.repeatable = true;
            Enter(x.s, x.m); Choose(x.s); Enter(x.s, x.m); Choose(x.s);
        });
        Check("health/stat floors and dead-player gate", () => {
            var x = Setup(); var o = x.e.choices[0].success;
            o.healthChange = -200; o.maxHealthChange = -200;
            o.stats.Add(new StatChange { stat = RpgStat.Strength, amount = -100 });
            Enter(x.s, x.m); Choose(x.s);
            Assert(x.p.Health == 0 && x.p.MaxHealth == 1 && x.p.GetStat(RpgStat.Strength) == 0, "bounds");
            Assert(!x.s.TryEnter(x.m, 1, 1, out _), "dead player entered");
        });
        Check("maximum health applied before healing and healing capped", () => {
            var x = Setup(); var o = x.e.choices[0].success;
            o.maxHealthChange = 5; o.healthChange = 200; Enter(x.s, x.m); Choose(x.s);
            Assert(x.p.Health == 105 && x.p.MaxHealth == 105, "healing order");
        });
        Check("invalid overrides and invalid rewards rejected", () => {
            var x = Setup(); x.m.overrides.Add(new CellEvent { encounter = x.e });
            x.m.overrides.Add(new CellEvent { encounter = x.e });
            Assert(!x.m.IsValid(out _), "duplicate cell allowed");
            x.m.overrides.Clear(); x.e.choices[0].success.rewards.Add(new ItemAmount());
            Assert(!x.s.TryEnter(x.m, 0, 1, out _), "invalid reward entered");
        });

        Check("inventory overflow saturates instead of wrapping", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, int.MaxValue); x.p.AddItem(item, 1);
            Assert(x.p.CountItem(item) == int.MaxValue, "inventory overflow");
        });
        Check("all eight adjacent cells are reachable", () => {
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var x = Setup(); var travel = new RpgMapTravel(x.s, x.m, 7, 5, true);
                Assert(travel.TryMoveTo(7 + dx, 5 + dy, out _), "neighbour rejected");
                Assert(travel.Column == 7 + dx && travel.Row == 5 + dy && x.s.HasPendingChoice, "move/event mismatch");
            }
        });
        Check("distant, current and out-of-bounds cells cannot move player", () => {
            var x = Setup(); var t = new RpgMapTravel(x.s, x.m, 0, 1, true);
            Assert(!t.TryMoveTo(0, 1, out _) && !t.TryMoveTo(2, 1, out _) && !t.TryMoveTo(-1, 1, out _), "bad move accepted");
            Assert(t.Column == 0 && t.Row == 1 && !x.s.HasPendingChoice, "bad move changed state");
        });
        Check("four-way movement can disable diagonals", () => {
            var x = Setup(); var t = new RpgMapTravel(x.s, x.m, 7, 5, false);
            Assert(!t.IsNeighbour(8, 6) && t.IsNeighbour(7, 6), "four-way setting ignored");
        });
        Check("pending event prevents movement without changing coordinates", () => {
            var x = Setup(); var t = new RpgMapTravel(x.s, x.m, 0, 1, true); Enter(x.s, x.m);
            Assert(!t.TryMoveTo(1, 1, out _) && t.Column == 0, "moved during event");
            Choose(x.s); Assert(t.TryMoveTo(1, 1, out _), "did not unlock after choice");
        });
        Check("resolved cells are traversable without reopening or duplicate rewards", () => {
            var x = Setup(); var item = TaggedItem(); x.e.choices[0].success.rewards.Add(new ItemAmount { item = item });
            var t = new RpgMapTravel(x.s, x.m, 0, 1, true); Enter(x.s, x.m); Choose(x.s);
            Assert(t.TryMoveTo(1, 1, out _), "forward failed"); Choose(x.s);
            Assert(t.TryMoveTo(0, 1, out _) && !x.s.HasPendingChoice && x.p.CountItem(item) == 2, "revisit opened/rewarded");
            Assert(t.TryMoveTo(1, 1, out _) && !x.s.HasPendingChoice, "second revisit failed");
        });
        Check("invalid target event keeps player at previous position", () => {
            var x = Setup(); var t = new RpgMapTravel(x.s, x.m, 0, 1, true);
            x.m.overrides.Add(new CellEvent { column = 1, row = 1, encounter = null });
            Assert(!t.TryMoveTo(1, 1, out _) && t.Column == 0, "invalid map teleported player");
        });
        Check("dead player cannot move", () => {
            var x = Setup(); var t = new RpgMapTravel(x.s, x.m, 0, 1, true);
            x.e.choices[0].success.healthChange = -200; Enter(x.s, x.m); Choose(x.s);
            Assert(!t.TryMoveTo(1, 1, out _) && t.Column == 0, "dead player moved");
        });
        Check("normalized clicks map correctly to A1, B2 and O10", () => {
            Assert(RpgMapTravel.TryGetCell(0, 0, out int c, out int r) && c == 0 && r == 1, "A1");
            Assert(RpgMapTravel.TryGetCell(1.5f / 15, 1.5f / 10, out c, out r) && c == 1 && r == 2, "B2");
            Assert(RpgMapTravel.TryGetCell(1, 1, out c, out r) && c == 14 && r == 10, "O10");
            Assert(!RpgMapTravel.TryGetCell(float.NaN, 0, out c, out r) && !RpgMapTravel.TryGetCell(1.1f, 0, out c, out r), "outside accepted");
        });
        Check("base choices never consume inventory", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 2);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item });
            Enter(x.s, x.m); Choose(x.s);
            Assert(x.p.CountItem(item) == 2 && !x.s.HasPendingChoice, "base choice consumed item");
        });
        Check("unsupported owned item can be tried and the failed attempt consumes one and ends the event", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 2); Enter(x.s, x.m);
            Assert(x.s.CanUseItem(item, out _) && x.s.TryUseItem(item, out _) && !x.s.LastItemAttemptAdvanced
                && x.p.CountItem(item) == 1 && !x.s.IsSpecialInteraction && !x.s.HasPendingChoice && !x.s.LastCheckSucceeded
                && !string.IsNullOrWhiteSpace(x.s.LastItemAttemptNarrative), "failed attempt did not consume exactly one or end the event");
        });
        Check("insufficient quantity is learned by attempting and consumes the held item", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 1);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item, amount = 2 }); Enter(x.s, x.m);
            Assert(x.s.CanUseItem(item, out _) && x.s.TryUseItem(item, out _) && !x.s.LastItemAttemptAdvanced
                && x.p.CountItem(item) == 0 && !x.s.IsSpecialInteraction && !x.s.HasPendingChoice, "insufficient attempt was blocked or did not finish");
        });
        Check("availability check never consumes item", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 1);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item }); Enter(x.s, x.m);
            Assert(x.s.CanUseItem(item, out _) && x.s.CanUseItem(item, out _) && x.p.CountItem(item) == 1, "preview consumed");
        });
        Check("item use enters a distinct branch without granting rewards", () => {
            var x = Setup(); var item = TaggedItem(); var reward = TaggedItem(); x.p.AddItem(item, 1);
            var branch = new ItemInteraction { requiredTag = item.tags[0].tag, item = item, title = "special", narrative = "branch text" };
            branch.choices[0].success.rewards.Add(new ItemAmount { item = reward, amount = 3 });
            x.e.itemInteractions.Add(branch); Enter(x.s, x.m);
            Assert(x.s.TryUseItem(item, out _) && x.s.IsSpecialInteraction && x.s.HasPendingChoice, "branch not entered");
            Assert(x.p.CountItem(item) == 0 && x.p.CountItem(reward) == 0, "wrong cost/reward timing");
            Assert(x.s.CurrentChoices == branch.choices && x.s.CurrentTitle == "special" && x.s.LastNarrative == "branch text", "base view still active");
            Choose(x.s); Assert(x.p.CountItem(reward) == 3 && !x.s.IsSpecialInteraction, "branch result missing");
        });
        Check("repeating an activated interaction is a failed attempt with a new cost and completion", () => {
            var x = Setup(); var item = TaggedItem(); var other = TaggedItem("Other"); x.p.AddItem(item, 2); x.p.AddItem(other, 2);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item }); x.e.itemInteractions.Add(new ItemInteraction { requiredTag = other.tags[0].tag, item = other });
            Enter(x.s, x.m); Assert(x.s.TryUseItem(item, out _), "entry failed");
            Assert(x.s.CanUseItem(item, out _) && x.s.TryUseItem(item, out _), "repeat attempt was blocked");
            Assert(x.p.CountItem(item) == 0 && !x.s.HasPendingChoice && !x.s.LastItemAttemptAdvanced,
                "repeat failure did not consume one and complete the encounter");
            Assert(!x.s.TryUseItem(other, out _) && x.p.CountItem(other) == 2, "another attempt escaped the completed event");
        });
        Check("non-consumed key remains through special outcome", () => {
            var x = Setup(); var key = TaggedItem(); x.p.AddItem(key, 1);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = key.tags[0].tag, item = key, consume = false }); Enter(x.s, x.m);
            Assert(x.s.TryUseItem(key, out _), "key rejected"); Choose(x.s);
            Assert(x.p.CountItem(key) == 1, "key consumed");
        });
        Check("special failure can be worse and still costs the item", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 1);
            var branch = new ItemInteraction { requiredTag = item.tags[0].tag, item = item };
            branch.choices[0].useStatCheck = true; branch.choices[0].minimumStat = 7;
            branch.choices[0].success.healthChange = 10; branch.choices[0].failure.healthChange = -22;
            x.e.itemInteractions.Add(branch); Enter(x.s, x.m); Assert(x.s.TryUseItem(item, out _), "entry"); Choose(x.s);
            Assert(!x.s.LastCheckSucceeded && x.p.Health == 78 && x.p.CountItem(item) == 0, "failure cost/outcome");
        });
        Check("special success can improve rewards over basic choices", () => {
            var x = Setup(); var item = TaggedItem(); var reward = TaggedItem(); x.p.AddItem(item, 1);
            var branch = new ItemInteraction { requiredTag = item.tags[0].tag, item = item };
            branch.choices[0].success.rewards.Add(new ItemAmount { item = reward, amount = 5 });
            x.e.itemInteractions.Add(branch); Enter(x.s, x.m); x.s.TryUseItem(item, out _); Choose(x.s);
            Assert(x.p.CountItem(reward) == 5, "special reward missing");
        });
        Check("special outcome completes the cell exactly once", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 2);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item }); Enter(x.s, x.m); x.s.TryUseItem(item, out _); Choose(x.s);
            Assert(!x.s.TryUseItem(item, out _) && !x.s.TryChoose(0, out _) && !x.s.TryEnter(x.m, 0, 1, out _), "duplicate outcome allowed");
            Assert(x.p.CountItem(item) == 1, "post-completion consume");
        });
        Check("special branch blocks travel until its choice resolves", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 1);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item });
            var t = new RpgMapTravel(x.s, x.m, 0, 1, true); Enter(x.s, x.m); x.s.TryUseItem(item, out _);
            Assert(!t.TryMoveTo(1, 1, out _) && t.Column == 0, "escaped branch");
            Choose(x.s); Assert(t.TryMoveTo(1, 1, out _), "travel did not unlock");
        });
        Check("invalid or duplicate tag-level branches are rejected before costs", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 1);
            var branch = new ItemInteraction { requiredTag = item.tags[0].tag, item = item }; branch.choices.RemoveAt(1); x.e.itemInteractions.Add(branch);
            Assert(!x.s.TryEnter(x.m, 0, 1, out _) && x.p.CountItem(item) == 1, "one-choice branch accepted");
            branch.choices.Add(new EventChoice()); x.e.itemInteractions.Add(new ItemInteraction { requiredTag = item.tags[0].tag, item = item });
            Assert(!x.e.IsValid(out _), "duplicate tag-level branch accepted");
        });
        Check("null item cannot open special interaction", () => {
            var x = Setup(); Enter(x.s, x.m); Assert(!x.s.TryUseItem(null, out _) && x.s.HasPendingChoice, "null item accepted");
        });
        Check("herb rewards create and accumulate a bag stack", () => {
            var x = Setup(); var herb = new RpgItem { displayName = "치유 약초" };
            x.e.choices[0].success.rewards.Add(new ItemAmount { item = herb, amount = 2 });
            Enter(x.s, x.m); Choose(x.s);
            Assert(x.p.CountItem(herb) == 2 && x.p.Inventory.Count == 1, "first herb reward missing");
            Enter(x.s, x.m, 1, 1); Choose(x.s);
            Assert(x.p.CountItem(herb) == 4 && x.p.Inventory.Count == 1, "herbs did not stack");
        });
        Check("missing serialized inventory behaves as an empty bag", () => {
            var x = Setup(); var herb = TaggedItem(); SetInventory(x.p, null);
            Assert(x.p.Inventory != null && x.p.Inventory.Count == 0 && x.p.CountItem(herb) == 0, "null bag was not normalized");
            x.e.choices[0].success.rewards.Add(new ItemAmount { item = herb, amount = 2 });
            Enter(x.s, x.m); Choose(x.s);
            Assert(x.p.CountItem(herb) == 2, "reward could not populate missing bag");
        });
        Check("adding and consuming a stack preserves bag slot order", () => {
            var x = Setup(); var bandage = TaggedItem(); var key = TaggedItem();
            x.p.AddItem(bandage, 2); x.p.AddItem(key, 1); x.p.AddItem(bandage, 1);
            Assert(x.p.Inventory[0].item == bandage && x.p.Inventory[1].item == key, "reward moved an existing bag slot");
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = bandage.tags[0].tag, item = bandage }); Enter(x.s, x.m);
            Assert(x.s.TryUseItem(bandage, out _) && x.p.CountItem(bandage) == 2, "cost failed");
            Assert(x.p.Inventory[0].item == bandage && x.p.Inventory[1].item == key, "consumption moved an existing bag slot");
        });
        Check("duplicate serialized stacks coalesce without moving other items", () => {
            var x = Setup(); var bandage = TaggedItem(); var key = TaggedItem();
            SetInventory(x.p, new List<ItemAmount> {
                new ItemAmount { item = bandage, amount = 2 }, null,
                new ItemAmount { item = key, amount = 1 }, new ItemAmount { item = bandage, amount = 3 }
            });
            x.p.AddItem(bandage, 1);
            Assert(x.p.CountItem(bandage) == 6 && x.p.Inventory.Count == 2, "stacks did not coalesce");
            Assert(x.p.Inventory[0].item == bandage && x.p.Inventory[1].item == key, "coalescing reordered slots");
        });
        Check("a map can supply every cell through overrides without a default", () => {
            var x = Setup(); x.m.defaultEvent = null;
            for (int r = 1; r <= RpgEventMap.Rows; r++) for (int c = 0; c < RpgEventMap.Columns; c++)
                x.m.overrides.Add(new CellEvent { column = c, row = r, encounter = x.e });
            Assert(x.m.IsValid(out _), "complete explicit map rejected");
            Enter(x.s, x.m, 14, 10); Choose(x.s);
        });
        Check("map validation identifies the cell containing invalid content", () => {
            var x = Setup(); var invalid = new RpgEvent(); invalid.choices.Clear();
            x.m.overrides.Add(new CellEvent { column = 1, row = 2, encounter = invalid });
            Assert(!x.m.IsValid(out string error) && error.Contains("B2"), "invalid event location missing");
        });
        Check("extreme health and stat rewards saturate instead of wrapping", () => {
            var x = Setup(); var o = x.e.choices[0].success;
            o.maxHealthChange = int.MaxValue; o.healthChange = int.MaxValue;
            o.stats.Add(new StatChange { stat = RpgStat.Luck, amount = int.MaxValue });
            Enter(x.s, x.m); Choose(x.s);
            Assert(x.p.MaxHealth == int.MaxValue && x.p.Health == int.MaxValue && x.p.GetStat(RpgStat.Luck) == int.MaxValue, "outcome overflow");
        });
        Check("invalid edits to a pending outcome cannot partially apply it", () => {
            var x = Setup(); var herb = TaggedItem(); x.p.AddItem(herb, 1);
            Enter(x.s, x.m); x.e.choices[0].success.healthChange = -20;
            x.e.choices[0].success.rewards.Add(new ItemAmount { item = herb, amount = 0 });
            Assert(!x.s.TryChoose(0, out _) && x.p.Health == 100 && x.p.CountItem(herb) == 1 && x.s.HasPendingChoice, "invalid outcome partly applied");
        });
        Check("completed-cell history cannot leak to another map", () => {
            var x = Setup(); Enter(x.s, x.m); Choose(x.s);
            var other = new RpgEventMap { defaultEvent = new RpgEvent() };
            Assert(!x.s.TryVisit(other, 0, 1, out _) && !x.s.HasPendingChoice, "session accepted another map");
            Enter(x.s, x.m, 1, 1);
        });
        Check("non-finite and outside clicks are rejected on either axis", () => {
            foreach (float coordinate in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.001f, 1.001f })
                Assert(!RpgMapTravel.TryGetCell(coordinate, 0.5f, out _, out _) && !RpgMapTravel.TryGetCell(0.5f, coordinate, out _, out _), "invalid click accepted");
        });
        Check("the same weak fire cooks food but cannot ignite a damp thicket", () => {
            var torch = TaggedItem("Fire", 1);
            var cooking = Setup(); cooking.p.AddItem(torch, 1);
            cooking.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Fire", minimumLevel = 1, consume = false });
            Enter(cooking.s, cooking.m);
            Assert(cooking.s.CanUseItem(torch, out _) && cooking.s.TryUseItem(torch, out _)
                && cooking.s.LastItemAttemptAdvanced && cooking.s.IsSpecialInteraction, "small fire could not cook");
            var forest = Setup(); forest.p.AddItem(torch, 1);
            forest.e.itemInteractions.Add(new ItemInteraction {
                requiredTag = "Fire", minimumLevel = 3, consume = false,
                insufficientLevelNarrative = "작은 불꽃이 젖은 덤불에 닿았다가 사라졌다."
            });
            Enter(forest.s, forest.m);
            Assert(forest.s.CanUseItem(torch, out _) && forest.s.TryUseItem(torch, out _)
                && !forest.s.LastItemAttemptAdvanced && !forest.s.IsSpecialInteraction && !forest.s.HasPendingChoice
                && forest.s.LastItemAttemptNarrative.Contains("젖은 덤불") && forest.p.CountItem(torch) == 0,
                "weak fire was blocked or did not produce the situational failure");
        });
        Check("different item assets with the same tag can open the same reaction", () => {
            var torch = TaggedItem("Fire", 1); var coal = TaggedItem("Fire", 2);
            foreach (RpgItem tool in new[] { torch, coal })
            {
                var x = Setup(); x.p.AddItem(tool, 1);
                x.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Fire", minimumLevel = 1, consume = false });
                Enter(x.s, x.m);
                Assert(x.s.TryUseItem(tool, out _) && x.s.LastItemAttemptAdvanced, "reaction still required one exact item asset");
            }
        });
        Check("tag lookup supports multiple capabilities and ignores authoring whitespace and case", () => {
            var tool = TaggedItem(" Fire ", 2);
            tool.tags.Add(new ItemTagLevel { tag = "Light", level = 1 });
            Assert(tool.GetTagLevel("fire") == 2 && tool.GetTagLevel(" LIGHT ") == 1 && tool.GetTagLevel("Water") == 0,
                "capability lookup mismatch");
            var x = Setup(); x.p.AddItem(tool, 1);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = " fire ", minimumLevel = 2, consume = false });
            Enter(x.s, x.m);
            Assert(x.s.TryUseItem(tool, out _) && x.s.LastItemAttemptAdvanced, "normalized tag did not match");
        });
        Check("the highest satisfied threshold is selected regardless of branch order", () => {
            foreach (bool reverse in new[] { false, true })
            {
                var x = Setup(); var torch = TaggedItem("Fire", 2); x.p.AddItem(torch, 1);
                var low = new ItemInteraction { requiredTag = "Fire", minimumLevel = 1, consume = false, title = "small effect" };
                var high = new ItemInteraction { requiredTag = "Fire", minimumLevel = 2, consume = false, title = "strong effect" };
                x.e.itemInteractions.Add(reverse ? high : low); x.e.itemInteractions.Add(reverse ? low : high);
                Enter(x.s, x.m); Assert(x.s.TryUseItem(torch, out _) && x.s.ActiveInteraction == high, "first matching branch won over a stronger reaction");
            }
        });
        Check("failed experimentation consumes exactly one and cannot grant a normal choice afterward", () => {
            var x = Setup(); var stone = TaggedItem("Weight"); x.p.AddItem(stone, 2);
            x.e.unsupportedItemNarrative = "돌을 대 보았지만 표면은 움직이지 않았다.";
            Enter(x.s, x.m); string original = x.s.LastNarrative;
            Assert(x.s.TryUseItem(stone, out _) && x.s.LastNarrative.Contains(original)
                && x.s.LastNarrative.Contains("움직이지") && !x.s.CanChoose(0, out _), "failure hid the context or left normal actions available");
            Assert(x.p.Health == 100 && x.p.CountItem(stone) == 1 && !x.s.HasPendingChoice, "failure changed the wrong state");
            Assert(!x.s.TryChoose(0, out _), "normal choice applied after a failed attempt");
        });
        Check("a failed attempt ends the event before another item can be used", () => {
            var x = Setup(); var stone = TaggedItem("Weight"); var torch = TaggedItem("Fire");
            x.p.AddItem(stone, 1); x.p.AddItem(torch, 1);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Fire", consume = false });
            Enter(x.s, x.m);
            Assert(x.s.TryUseItem(stone, out _) && !x.s.LastItemAttemptAdvanced, "first failure");
            Assert(!x.s.CanUseItem(torch, out _) && !x.s.TryUseItem(torch, out _) && x.p.CountItem(torch) == 1,
                "a second item could be spent after the encounter finished");
        });
        Check("a wrong item is testable inside a special branch and failure ends it", () => {
            var x = Setup(); var torch = TaggedItem("Fire"); var stone = TaggedItem("Weight");
            x.p.AddItem(torch, 1); x.p.AddItem(stone, 1);
            var branch = new ItemInteraction { requiredTag = "Fire", consume = false, narrative = "고기가 익어 간다." };
            x.e.itemInteractions.Add(branch); Enter(x.s, x.m);
            Assert(x.s.TryUseItem(torch, out _) && x.s.TryUseItem(stone, out _), "an attempt was blocked in the special branch");
            Assert(x.s.ActiveInteraction == null && x.s.LastNarrative.Contains(branch.narrative)
                && !x.s.CanChoose(0, out _) && x.p.CountItem(stone) == 0 && !x.s.HasPendingChoice,
                "failed trial did not consume one and complete the special branch");
        });
        Check("later failed experiments retain the item that created the active scene", () => {
            var x = Setup(); var torch = TaggedItem("Fire"); var stone = TaggedItem("Weight");
            torch.displayName = "횃불"; stone.displayName = "돌";
            x.p.AddItem(torch, 1); x.p.AddItem(stone, 1);
            x.e.itemInteractions.Add(new ItemInteraction {
                requiredTag = "Fire", consume = false, narrative = "{item}로 피운 불에 고기가 익어 간다."
            });
            Enter(x.s, x.m); Assert(x.s.TryUseItem(torch, out _), "torch activation failed");
            Assert(x.s.LastNarrative.Contains("횃불") && !x.s.LastNarrative.Contains("{item}"), "initial context was not formatted");
            Assert(x.s.TryUseItem(stone, out _), "later experiment was blocked");
            Assert(x.s.LastNarrative.Contains("횃불로 피운 불") && !x.s.LastNarrative.Contains("돌로 피운 불")
                && !x.s.LastNarrative.Contains("{item}"), "a later item rewrote the established scene context");
        });
        Check("successful activation costs reset for the next encounter", () => {
            var x = Setup(); var item = TaggedItem(); x.p.AddItem(item, 3);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Test" });
            Enter(x.s, x.m); x.s.TryUseItem(item, out _); Choose(x.s);
            Enter(x.s, x.m, 1, 1); x.s.TryUseItem(item, out _);
            Assert(x.p.CountItem(item) == 1 && x.s.LastItemAttemptAdvanced, "activation cost leaked across different encounters");
        });
        Check("a failed trial completes its cell and permits travel without revisit rewards", () => {
            var x = Setup(); var stone = TaggedItem("Weight"); var reward = TaggedItem("Food");
            x.p.AddItem(stone, 2);
            x.e.choices[0].success.rewards.Add(new ItemAmount { item = reward, amount = 3 });
            var travel = new RpgMapTravel(x.s, x.m, 0, 1, true);
            Enter(x.s, x.m); Assert(x.s.TryUseItem(stone, out _), "trial was rejected");
            Assert(!x.s.HasPendingChoice && x.s.ActiveEvent == null && x.s.ActiveInteraction == null,
                "failed encounter remained active");
            Assert(travel.TryMoveTo(1, 1, out _), "failed trial did not unlock travel"); Choose(x.s);
            Assert(travel.TryMoveTo(0, 1, out _) && !x.s.HasPendingChoice, "failed cell reopened on revisit");
            Assert(x.p.CountItem(stone) == 1 && x.p.CountItem(reward) == 3 && !x.s.TryUseItem(stone, out _),
                "revisit spent another item or repeated a reward");
        });
        Check("a failed trial clears the previous successful check result", () => {
            var x = Setup(); var stone = TaggedItem("Weight"); x.p.AddItem(stone, 1);
            Enter(x.s, x.m); Choose(x.s); Assert(x.s.LastCheckSucceeded, "baseline choice did not succeed");
            Enter(x.s, x.m, 1, 1); Assert(x.s.TryUseItem(stone, out _), "failed trial rejected");
            Assert(!x.s.LastCheckSucceeded && !x.s.LastItemAttemptAdvanced && !x.s.HasPendingChoice,
                "last successful outcome survived a failed trial");
        });
        Check("another successful tag can change branches before the event is resolved", () => {
            var x = Setup(); var fire = TaggedItem("Fire"); var water = TaggedItem("Water"); var reward = TaggedItem("Food");
            x.p.AddItem(fire, 3); x.p.AddItem(water, 1);
            var heated = new ItemInteraction { requiredTag = "Fire", amount = 2, title = "heated" };
            var cooled = new ItemInteraction { requiredTag = "Water", consume = false, title = "cooled" };
            heated.choices[0].success.rewards.Add(new ItemAmount { item = reward, amount = 9 });
            cooled.choices[0].success.rewards.Add(new ItemAmount { item = reward, amount = 2 });
            x.e.itemInteractions.Add(heated); x.e.itemInteractions.Add(cooled);
            Enter(x.s, x.m);
            Assert(x.s.TryUseItem(fire, out _) && x.s.LastItemAttemptAdvanced && x.p.CountItem(fire) == 1,
                "first branch cost was not applied");
            Assert(x.s.CanUseItem(water, out _) && x.s.TryUseItem(water, out _) && x.s.LastItemAttemptAdvanced
                && x.s.ActiveInteraction == cooled && x.p.CountItem(water) == 1, "another valid tag was blocked or charged incorrectly");
            Choose(x.s); Assert(x.p.CountItem(reward) == 2, "the old branch outcome was applied after switching");
        });
        Check("repeating a retained tool still loses one tool when the trial fails", () => {
            var x = Setup(); var key = TaggedItem("Unlock"); x.p.AddItem(key, 2);
            x.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Unlock", consume = false,
                alreadyUsedNarrative = "잠금은 이미 풀렸다. 다시 손대다 도구를 놓쳤다." });
            Enter(x.s, x.m);
            Assert(x.s.TryUseItem(key, out _) && x.s.LastItemAttemptAdvanced && x.p.CountItem(key) == 2, "successful tool use consumed its item");
            Assert(x.s.CanUseItem(key, out _) && x.s.TryUseItem(key, out _) && !x.s.LastItemAttemptAdvanced
                && !x.s.HasPendingChoice && x.p.CountItem(key) == 1 && x.s.LastNarrative.Contains("이미 풀렸다"),
                "retained-tool repeat escaped the failed trial cost or completion");
        });
        Check("an unowned item cannot be fabricated through the attempt API", () => {
            var x = Setup(); var torch = TaggedItem("Fire"); x.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Fire" });
            Enter(x.s, x.m);
            Assert(!x.s.CanUseItem(torch, out _) && !x.s.TryUseItem(torch, out _) && x.s.HasPendingChoice, "unowned item was accepted");
        });
        Check("invalid item tags and event thresholds fail authoring validation", () => {
            var item = TaggedItem("Fire"); item.tags.Add(new ItemTagLevel { tag = "fire", level = 2 });
            Assert(!item.IsValid(out _), "duplicate normalized item tags were accepted");
            item.tags.Clear(); item.tags.Add(new ItemTagLevel { tag = "", level = 1 });
            Assert(!item.IsValid(out _), "empty tag was accepted");
            item.tags[0].tag = "Fire"; item.tags[0].level = 0;
            Assert(!item.IsValid(out _), "nonpositive tag level was accepted");
            var x = Setup(); x.e.itemInteractions.Add(new ItemInteraction { requiredTag = "Fire", minimumLevel = 0 });
            Assert(!x.e.IsValid(out _), "nonpositive event threshold was accepted");
        });
        Check("default event pools diversify cells deterministically and preserve overrides", () => {
            var map = new RpgEventMap(); var pool = new List<RpgEvent>();
            for (int i = 0; i < 17; i++) pool.Add(new RpgEvent { title = "Encounter " + i });
            map.defaultEvents = pool; map.defaultEvent = new RpgEvent { title = "legacy fallback" };
            var special = new RpgEvent(); map.overrides.Add(new CellEvent { column = 1, row = 2, encounter = special });
            Assert(map.IsValid(out _), "default pool invalid");
            var seen = new HashSet<RpgEvent>();
            for (int row = 1; row <= 10; row++) for (int column = 0; column < 15; column++)
            {
                RpgEvent first = map.GetEvent(column, row);
                Assert(first != null && map.GetEvent(column, row) == first, "cell rerolled its default event");
                if (first != special) seen.Add(first);
            }
            Assert(map.GetEvent(0, 1) == pool[0] && map.GetEvent(1, 2) == special && seen.Count >= 16, "pool diversity or overrides changed");
        });
        Check("all configured default pool entries are validated", () => {
            var map = new RpgEventMap { defaultEvents = new List<RpgEvent> { new RpgEvent(), null } };
            Assert(!map.IsValid(out _), "null pooled event accepted");
            map.defaultEvents[1] = new RpgEvent(); map.defaultEvents[1].choices.Clear();
            Assert(!map.IsValid(out _), "invalid pooled content accepted");
        });
        Console.WriteLine($"{passed} domain checks passed; {failed} failed. Unity serialization/UI require Editor verification.");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }
}
