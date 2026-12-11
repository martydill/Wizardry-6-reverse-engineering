using System;
using System.IO;
using System.Linq;

namespace MapEditor;

internal static class Program
{
    private static int Main(string[] args)
    {
        var folder = args[0];
        var failures = 0;
        var text = GameText.Load(folder);
        Console.WriteLine($"names: scenario={text.HasScenario} messages={text.MessageCount} monsters={text.RecordCount(4)} items={text.RecordCount(1)}");
        foreach (var name in new[] { "NEWGAME.DBS", "SCENARIO.DBS" })
        {
            var path = GameText.FindFile(folder, name)!;
            var original = File.ReadAllBytes(path);
            var doc = MapDocument.Load(path);
            var saved = doc.ToBytes();
            var same = saved.SequenceEqual(original);
            failures += same ? 0 : 1;
            if (!same)
            {
                var diffs = Enumerable.Range(0, original.Length).Where(i => original[i] != saved[i]).ToList();
                Console.WriteLine($"  {diffs.Count} bytes differ, first: " + string.Join(" ", diffs.Take(12).Select(i => $"0x{i:X}:{original[i]:X2}->{saved[i]:X2}")));
            }
            Console.WriteLine($"{name}: kind={doc.Kind} size=0x{original.Length:X} round-trip identical={same}");
            foreach (var m in doc.Maps)
            {
                var layout = m.IsEventLayoutValid(out var problem);
                Console.WriteLine($"  map {m.MapIndex,2}: live blocks {Enumerable.Range(0, 12).Count(m.IsBlockLive),2}, events {m.UsedEventCount,3}, layout ok={layout} {problem}");
            }

            foreach (var v in doc.Validate())
            {
                Console.WriteLine("  validate: " + v);
            }

            if (doc.Party != null)
            {
                var p = doc.Party;
                Console.WriteLine($"  party: map {p.CurrentMap} world ({p.WorldColumn},{p.WorldRow}) local ({p.LocalColumn},{p.LocalRow}) block {p.Block} facing {p.Facing}");
            }
        }

        var a = MapDocument.Load(GameText.FindFile(folder, "NEWGAME.DBS")!);
        var b = MapDocument.Load(GameText.FindFile(folder, "SCENARIO.DBS")!);
        Console.WriteLine("maps identical in NEWGAME and SCENARIO: " + Enumerable.Range(0, 16).All(i => a.Maps[i].Data.SequenceEqual(b.Maps[i].Data)));

        // Field dump for map 0 events, for comparison with the Python decoder.
        using var dump = new StreamWriter(Path.Combine(args.Length > 1 ? args[1] : ".", "cs_events.txt"));
        foreach (var m in a.Maps)
        {
            foreach (var e in m.UsedEvents())
            {
                dump.WriteLine($"{m.MapIndex} {e.Index} {e.Block} {e.Row} {e.Column} {e.Opcode} {e.Flag} {e.Param} {e.W0} {e.W1} {e.W2}");
            }

            for (var blk = 0; blk < 12; blk++)
            {
                var cells = string.Join(",", Enumerable.Range(0, 64).Select(i => $"{m.GetWallA(blk, i / 8, i % 8)}{m.GetWallB(blk, i / 8, i % 8)}{m.GetFeature(blk, i / 8, i % 8):X}{m.GetFeatureFacing(blk, i / 8, i % 8)}{(m.GetSpecialA(blk, i / 8, i % 8) ? 1 : 0)}{(m.GetSpecialB(blk, i / 8, i % 8) ? 1 : 0)}"));
                dump.WriteLine($"cells {m.MapIndex} {blk} {m.GetOriginColumn(blk)} {m.GetOriginRow(blk)} {cells}");
            }
        }

        Console.WriteLine("sample descriptions (map 0):");
        foreach (var e in a.Maps[0].UsedEvents().Take(25))
        {
            Console.WriteLine($"  #{e.Index,3} blk{e.Block} ({e.Column},{e.Row}) {EventSchema.NameOf(e.Opcode),-22} {EventSchema.Describe(e, text)}");
        }

        return failures;
    }
}
