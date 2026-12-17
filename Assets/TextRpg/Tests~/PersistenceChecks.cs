using System;
using System.Collections.Generic;
using System.IO;
using MapGame.TextRpg;
using UnityEngine;

static class PersistenceChecks
{
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static (RpgPlayerState p, RpgEvent e, RpgEventMap m, RpgEventSession s, RpgItem item, RpgProgressCatalog catalog) Setup()
    {
        var item = new RpgItem { persistentId = "item-a" };
        item.tags.Add(new ItemTagLevel { tag = "Medicine", level = 2 });
        var p = new RpgPlayerState();
        p.AddItem(item, 3);
        var e = new RpgEvent { persistentId = "event-a" };
        e.choices[0].success.healthChange = -12;
        e.choices[0].success.maxHealthChange = 10;
        e.choices[0].success.stats.Add(new StatChange { stat = RpgStat.Luck, amount = 4 });
        e.choices[0].success.rewards.Add(new ItemAmount { item = item, amount = 2 });
        e.itemInteractions.Add(new ItemInteraction { requiredTag = "Medicine", minimumLevel = 1, amount = 1, consume = true });
        var m = new RpgEventMap { persistentId = "map-a", defaultEvent = e };
        var catalog = new RpgProgressCatalog(m, p);
        return (p, e, m, new RpgEventSession(p), item, catalog);
    }
    static string WithPath(Action<string> check)
    {
        string directory = Path.GetFullPath(Path.Combine("Temp", "MapGameProgressChecks-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        try { check(Path.Combine(directory, "progress.json")); return directory; }
        finally
        {
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }
    public static void Run(Action<string, Action> check)
    {
        check("progress JSON restores position health stats inventory and completed rewards", () => WithPath(path => {
            var x = Setup();
            Assert(x.s.TryEnter(x.m, 2, 3, out string error), error);
            Assert(x.s.TryChoose(0, out error), error);
            RpgProgress original = RpgProgressStore.Capture(x.catalog, x.s, 2, 3);
            Assert(RpgProgressStore.TrySave(path, original, x.catalog, out error), error);
            Assert(RpgProgressStore.TryLoad(path, x.catalog, out RpgProgress data, out error), error);
            var p = RpgPlayerState.FromProgress(data.player, x.catalog);
            var s = RpgEventSession.FromProgress(p, x.m, data.session);
            Assert(data.column == 2 && data.row == 3 && p.MaxHealth == 110 && p.Health == 88 && p.GetStat(RpgStat.Luck) == 9 && p.CountItem(x.item) == 5, "player roundtrip");
            Assert(!s.TryEnter(x.m, 2, 3, out _) && s.TryVisit(x.m, 2, 3, out _) && !s.HasPendingChoice && p.CountItem(x.item) == 5, "completed reward replayed");
        }));
        check("pending special reaction survives reload without refund or reused reaction", () => WithPath(path => {
            var x = Setup();
            Assert(x.s.TryEnter(x.m, 0, 1, out string error), error);
            Assert(x.s.TryUseItem(x.item, out error) && x.p.CountItem(x.item) == 2, error);
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 0, 1), x.catalog, out error), error);
            Assert(RpgProgressStore.TryLoad(path, x.catalog, out RpgProgress data, out error), error);
            var p = RpgPlayerState.FromProgress(data.player, x.catalog);
            var s = RpgEventSession.FromProgress(p, x.m, data.session);
            Assert(s.IsSpecialInteraction && s.LastNarrative == x.s.LastNarrative && p.CountItem(x.item) == 2, "pending reaction reset");
            Assert(s.TryUseItem(x.item, out error) && !s.HasPendingChoice && p.CountItem(x.item) == 1, "reaction reused after load");
        }));
        check("special choice after reload gives exactly one reward", () => {
            var x = Setup();
            x.e.itemInteractions[0].choices[0].success.rewards.Add(new ItemAmount { item = x.item, amount = 4 });
            var catalog = new RpgProgressCatalog(x.m, x.p);
            Assert(x.s.TryEnter(x.m, 0, 1, out _), "entry");
            Assert(x.s.TryUseItem(x.item, out _), "item");
            RpgProgress data = RpgProgressStore.Capture(catalog, x.s, 0, 1);
            Assert(catalog.Validate(data, out string error), error);
            var p = RpgPlayerState.FromProgress(data.player, catalog);
            var s = RpgEventSession.FromProgress(p, x.m, data.session);
            Assert(s.TryChoose(0, out _) && p.CountItem(x.item) == 6 && !s.TryChoose(0, out _), "choice rewarded twice");
        });
        check("rejected item request preserves a saveable consumed special branch", () => {
            var x = Setup();
            Assert(x.s.TryEnter(x.m, 0, 1, out _) && x.s.TryUseItem(x.item, out _), "special setup");
            Assert(!x.s.TryUseItem(null, out _), "null item accepted");
            Assert(x.catalog.Validate(RpgProgressStore.Capture(x.catalog, x.s, 0, 1), out string error), error);
            Assert(x.s.IsSpecialInteraction && x.s.LastItemAttemptAdvanced && x.p.CountItem(x.item) == 2, "rejection mutated state");
        });
        check("dead exploration reload keeps death and movement restriction", () => WithPath(path => {
            var x = Setup(); x.e.choices[0].success.healthChange = -999;
            var catalog = new RpgProgressCatalog(x.m, x.p);
            Assert(x.s.TryEnter(x.m, 0, 1, out _) && x.s.TryChoose(0, out _), "death setup");
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(catalog, x.s, 0, 1), catalog, out string error), error);
            Assert(RpgProgressStore.TryLoad(path, catalog, out RpgProgress data, out error), error);
            var p = RpgPlayerState.FromProgress(data.player, catalog);
            var s = RpgEventSession.FromProgress(p, x.m, data.session);
            Assert(!p.IsAlive && !s.TryVisit(x.m, 1, 1, out _), "dead exploration revived");
        }));
        check("corrupt and unsupported JSON rejected without modifying save", () => WithPath(path => {
            var x = Setup();
            foreach (string bad in new[] { "{", "{}", "null", "{\"format\":\"map-game-progress\",\"version\":99}" })
            {
                File.WriteAllText(path, bad);
                Assert(!RpgProgressStore.TryLoad(path, x.catalog, out _, out _) && File.ReadAllText(path) == bad, "corrupt file accepted or changed");
            }
        }));
        check("different maps and changed reaction order rules reject old progress", () => WithPath(path => {
            var x = Setup();
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 0, 1), x.catalog, out _), "save");
            x.e.itemInteractions[0].amount++;
            Assert(!RpgProgressStore.TryLoad(path, new RpgProgressCatalog(x.m, x.p), out _, out _), "changed cost accepted");
            x.e.itemInteractions[0].amount--;
            x.m.persistentId = "different-map";
            Assert(!RpgProgressStore.TryLoad(path, new RpgProgressCatalog(x.m, x.p), out _, out _), "different map accepted");
        }));
        check("unknown inventory duplicate completion invalid position and inconsistent pending rejected", () => {
            var x = Setup();
            Func<RpgProgress> capture = () => RpgProgressStore.Capture(x.catalog, x.s, 0, 1);
            RpgProgress data = capture(); data.player.inventory[0].id = "missing";
            Assert(!x.catalog.Validate(data, out _), "unknown ID");
            data = capture(); data.player.inventory.Add(data.player.inventory[0]);
            Assert(!x.catalog.Validate(data, out _), "duplicate inventory");
            data = capture(); data.session.completedCells.Add(0); data.session.completedCells.Add(0);
            Assert(!x.catalog.Validate(data, out _), "duplicate completion");
            data = capture(); data.column = 15; Assert(!x.catalog.Validate(data, out _), "invalid coordinate");
            Assert(x.s.TryEnter(x.m, 0, 1, out _) && x.s.TryUseItem(x.item, out _), "special setup");
            data = capture(); data.session.activatedInteractions.Clear();
            Assert(!x.catalog.Validate(data, out _), "pending cost state lost");
        });
        check("renamed item labels retain stable inventory ID", () => WithPath(path => {
            var x = Setup();
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 0, 1), x.catalog, out _), "save");
            x.item.displayName = "완전히 다른 번역 이름";
            var catalog = new RpgProgressCatalog(x.m, x.p);
            Assert(RpgProgressStore.TryLoad(path, catalog, out RpgProgress data, out string error), error);
            Assert(RpgPlayerState.FromProgress(data.player, catalog).CountItem(x.item) == 3, "label used as save ID");
        }));
        check("failed replacement preserves previous save bytes and cleans temporary file", () => WithPath(path => {
            var x = Setup();
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 0, 1), x.catalog, out _), "save");
            string before = File.ReadAllText(path);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert(!RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 1, 1), x.catalog, out _), "locked replacement succeeded");
            Assert(File.ReadAllText(path) == before, "previous save changed");
            Assert(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "temporary file leak");
        }));
        check("successful replacement keeps latest completed state", () => WithPath(path => {
            var x = Setup();
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 0, 1), x.catalog, out _), "first save");
            Assert(x.s.TryEnter(x.m, 1, 1, out _) && x.s.TryChoose(0, out _), "advance");
            Assert(RpgProgressStore.TrySave(path, RpgProgressStore.Capture(x.catalog, x.s, 1, 1), x.catalog, out string error), error);
            Assert(RpgProgressStore.TryLoad(path, x.catalog, out RpgProgress data, out error), error);
            Assert(data.column == 1 && data.session.completedCells.Contains(1), "old progress retained");
        }));
    }
}
