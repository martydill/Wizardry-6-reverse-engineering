using System;
using System.IO;
using System.Linq;

namespace MapEditor;

internal static class Program
{
    private static int Main(string[] args)
    {
        var folder = args[0];
        if (args.Length > 2 && args[1] == "--messages")
        {
            using var w = new StreamWriter(args[2]);
            foreach (var kv in GameText.Load(folder).Messages.OrderBy(k => k.Key))
            {
                w.WriteLine($"{kv.Key}\t{kv.Value.Replace("\n", "|")}");
            }

            return 0;
        }

        if (args.Length > 7 && args[1] == "--render")
        {
            // --render OUT.ppm MAP BLOCK ROW COL FACING [ANIM]: the maze window as the C# renderer draws it
            var doc = MapDocument.Load(GameText.FindFile(folder, "NEWGAME.DBS")!);
            var assets = MazeAssets.Load(folder);
            var builder = new MazeViewBuilder();
            assets.Configure(builder);
            var n = args.Skip(3).Select(int.Parse).ToArray();
            var view = MazeAssets.Viewport(assets.RenderScreen(builder.Build(doc.Maps[n[0]], n[1], n[2], n[3], n[4], n.Length > 5 ? n[5] : 0)));
            using var f = File.Create(args[2]);
            var header = System.Text.Encoding.ASCII.GetBytes($"P6 {MazeAssets.ViewWidth} {MazeAssets.ViewHeight} 255\n");
            f.Write(header, 0, header.Length);
            foreach (var c in view)
            {
                var rgb = MazeAssets.Palette[c];
                f.WriteByte((byte)(rgb >> 16));
                f.WriteByte((byte)(rgb >> 8));
                f.WriteByte((byte)rgb);
            }

            return 0;
        }

        if (args.Length > 2 && args[1] == "--view-oracle")
        {
            return ViewOracle(folder, args[2]);
        }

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

    /// <summary>Compares the C# maze-view port with draw lists recorded from the game's own routine (scratch/render_ref/gen_oracle.py).</summary>
    private static int ViewOracle(string folder, string oraclePath)
    {
        var doc = MapDocument.Load(GameText.FindFile(folder, "NEWGAME.DBS")!);
        var text = GameText.Load(folder);
        var builder = new MazeViewBuilder();
        foreach (var kv in MazeAssets.SlotPictures)
        {
            builder.SetSlotMetadata(kv.Key, text.Record(8, kv.Value));
        }

        int total = 0, bad = 0;
        foreach (var line in File.ReadLines(oraclePath))
        {
            var parts = line.Split(" | ");
            var k = parts[0].Split(' ').Select(int.Parse).ToArray();
            var expected = parts.Length > 1 ? parts[1] : string.Empty;
            var ops = builder.Build(doc.Maps[k[0]], k[1], k[2], k[3], k[4], k[5]);
            var actual = string.Join(";", ops.Select(o => o.ToString()));
            total++;
            if (actual != expected)
            {
                if (bad++ < 8)
                {
                    Console.WriteLine($"MISMATCH {parts[0]}\n  game: {expected}\n  port: {actual}");
                }
            }
        }

        Console.WriteLine($"view oracle: {total - bad}/{total} identical");
        return bad == 0 ? 0 : 1;
    }
}
