using System;
using System.Collections.Generic;
using System.IO;
using MapGame.MapStamps;

static class Program
{
    static int passed, failed;
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Check(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception error) { failed++; Console.Error.WriteLine("FAIL " + name + ": " + error.Message); }
    }
    static void FileCheck(Action<string> action)
    {
        string folder = Path.GetFullPath("Temp/StandaloneStampChecks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { action(Path.Combine(folder, "map-stamps.json")); }
        finally { foreach (string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
    }
    static void Main()
    {
        Check("all six stamp kinds fit map cells", () => {
            var d = new MapStampDocument();
            foreach (MapStampKind kind in Enum.GetValues(typeof(MapStampKind))) Assert(d.TryPlace((int)kind, 1, kind), "kind rejected");
            Assert(d.Count == 6, "kind count");
        });
        Check("replace and remove have independent reversible history", () => {
            var d = new MapStampDocument(); d.TryPlace(0, 1, MapStampKind.Combat); d.TryPlace(0, 1, MapStampKind.Complete);
            Assert(d.Count == 1 && !d.TryPlace(0, 1, MapStampKind.Complete), "duplicate changed state");
            d.TryRemove(0, 1);
            Assert(d.TryUndo() && d.GetAt(0, 1) == MapStampKind.Complete, "remove undo");
            Assert(d.TryUndo() && d.GetAt(0, 1) == MapStampKind.Combat && d.TryUndo() && d.Count == 0 && !d.TryUndo(), "replace/place undo");
        });
        Check("invalid coordinates and kinds do not change state", () => {
            var d = new MapStampDocument();
            foreach (var point in new[] { (-1, 1), (15, 1), (0, 0), (0, 11) }) Assert(!d.TryPlace(point.Item1, point.Item2, MapStampKind.Rest), "bounds accepted");
            Assert(!d.TryPlace(0, 1, (MapStampKind)42) && !d.TryRemove(0, 1) && !d.CanUndo, "invalid kind/history");
        });
        Check("all 150 cells retain one stamp", () => {
            var d = new MapStampDocument();
            for (int row = 1; row <= 10; row++) for (int column = 0; column < 15; column++) Assert(d.TryPlace(column, row, MapStampKind.Resource), "valid cell");
            Assert(d.Count == 150 && d.Snapshot()[149].column == 14 && d.Snapshot()[149].row == 10, "capacity/order");
            int undo = 0; while (d.TryUndo()) undo++; Assert(undo == 30 && d.Count == 120, "bounded undo");
        });
        Check("snapshot does not expose mutable live records", () => {
            var d = new MapStampDocument(); d.TryPlace(3, 4, MapStampKind.Treasure);
            var snapshot = d.Snapshot(); snapshot[0].kind = MapStampKind.Complete; snapshot.Clear();
            Assert(d.Count == 1 && d.GetAt(3, 4) == MapStampKind.Treasure, "snapshot mutated original");
        });
        Check("invalid serialized stamps and duplicates are rejected", () => {
            Assert(!MapStampDocument.TryRestore(null, out _, out _), "null accepted");
            foreach (var records in new[] {
                new List<MapStampRecord> { null },
                new List<MapStampRecord> { new MapStampRecord { column = 15, row = 1 } },
                new List<MapStampRecord> { new MapStampRecord { row = 1, kind = (MapStampKind)8 } },
                new List<MapStampRecord> { new MapStampRecord { row = 1 }, new MapStampRecord { row = 1 } }
            }) Assert(!MapStampDocument.TryRestore(records, out _, out _), "bad record accepted");
        });
        Check("JSON roundtrip restores six kinds and exact cells", () => FileCheck(path => {
            var d = new MapStampDocument(); foreach (MapStampKind kind in Enum.GetValues(typeof(MapStampKind))) d.TryPlace((int)kind, (int)kind + 1, kind);
            Assert(MapStampStore.TrySave(path, d, out string error), error);
            Assert(MapStampStore.TryLoad(path, out MapStampDocument loaded, out error), error);
            foreach (MapStampKind kind in Enum.GetValues(typeof(MapStampKind))) Assert(loaded.GetAt((int)kind, (int)kind + 1) == kind, "roundtrip kind/cell");
            Assert(!loaded.CanUndo, "load reused stale undo history");
        }));
        Check("existing saves are atomically replaced after edits", () => FileCheck(path => {
            var d = new MapStampDocument(); d.TryPlace(0, 1, MapStampKind.Combat);
            Assert(MapStampStore.TrySave(path, d, out string error), error); d.TryPlace(0, 1, MapStampKind.Complete);
            Assert(MapStampStore.TrySave(path, d, out error), error);
            Assert(MapStampStore.TryLoad(path, out MapStampDocument loaded, out error) && loaded.GetAt(0, 1) == MapStampKind.Complete, error);
        }));
        Check("malformed and unsupported files cannot be overwritten", () => FileCheck(path => {
            foreach (string bad in new[] { "", "{}", "null", "{", "{\"format\":\"map-game-stamps\",\"version\":2,\"stamps\":[]}" })
            {
                File.WriteAllText(path, bad);
                Assert(!MapStampStore.TryLoad(path, out _, out _) && !MapStampStore.TrySave(path, new MapStampDocument(), out _) && File.ReadAllText(path) == bad, "bad save overwritten");
            }
        }));
        Check("locked save failure preserves the previous data", () => FileCheck(path => {
            var d = new MapStampDocument(); d.TryPlace(0, 1, MapStampKind.Rest);
            Assert(MapStampStore.TrySave(path, d, out string error), error); string before = File.ReadAllText(path);
            using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            { d.TryPlace(1, 2, MapStampKind.Danger); Assert(!MapStampStore.TrySave(path, d, out _), "locked save succeeded"); }
            Assert(File.ReadAllText(path) == before && d.Count == 2, "failure changed old file or live document");
            Assert(MapStampStore.TrySave(path, d, out error), error);
        }));
        Check("missing save opens a blank document without creating a file", () => FileCheck(path => {
            Assert(MapStampStore.TryLoad(path, out MapStampDocument d, out string error) && d.Count == 0 && !File.Exists(path), error);
        }));
        Console.WriteLine($"{passed} stamp checks passed; {failed} failed.");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }
}
