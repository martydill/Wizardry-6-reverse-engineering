using System.Drawing;

namespace MapEditor;

internal enum FeatureKind
{
    None,
    WallMounted,
    Floor,
    Ceiling,
}

internal sealed class FeatureInfo
{
    public FeatureInfo(int id, FeatureKind kind, string name, Color color)
    {
        Id = id;
        Kind = kind;
        Name = name;
        Color = color;
    }

    public int Id { get; }

    public FeatureKind Kind { get; }

    public string Name { get; }

    public Color Color { get; }

    public string Label => Id == 0 ? "0: none" : $"{Id:X}: {Name}";

    public override string ToString() => Label;
}

internal static class GameConstants
{
    public static readonly string[] WallNames = { "0: open", "1: doorway", "2: wall", "3: door" };

    public static readonly Color[] WallColors =
    {
        Color.Transparent,
        Color.FromArgb(90, 200, 90),
        Color.FromArgb(235, 235, 235),
        Color.FromArgb(230, 150, 40),
    };

    /// <summary>Feature IDs (+0x1F8). Features only pick graphics; behaviour comes from events.</summary>
    public static readonly FeatureInfo[] Features =
    {
        new FeatureInfo(0x0, FeatureKind.None, "none", Color.Transparent),
        new FeatureInfo(0x1, FeatureKind.WallMounted, "stairs up", Color.FromArgb(120, 210, 255)),
        new FeatureInfo(0x2, FeatureKind.WallMounted, "stairs down", Color.FromArgb(90, 160, 255)),
        new FeatureInfo(0x3, FeatureKind.WallMounted, "sconce", Color.FromArgb(255, 120, 0)),
        new FeatureInfo(0x4, FeatureKind.WallMounted, "fountain", Color.FromArgb(0, 220, 220)),
        new FeatureInfo(0x5, FeatureKind.WallMounted, "button / switch", Color.FromArgb(255, 80, 160)),
        new FeatureInfo(0x6, FeatureKind.Floor, "pressure plate", Color.FromArgb(200, 200, 90)),
        new FeatureInfo(0x7, FeatureKind.WallMounted, "portcullis / gate", Color.FromArgb(160, 160, 255)),
        new FeatureInfo(0x8, FeatureKind.WallMounted, "shackles", Color.FromArgb(150, 150, 150)),
        new FeatureInfo(0x9, FeatureKind.WallMounted, "niche (empty)", Color.FromArgb(170, 120, 80)),
        new FeatureInfo(0xA, FeatureKind.WallMounted, "niche with box (blue)", Color.FromArgb(60, 110, 255)),
        new FeatureInfo(0xB, FeatureKind.WallMounted, "niche with box (red)", Color.FromArgb(230, 50, 50)),
        new FeatureInfo(0xC, FeatureKind.WallMounted, "niche (bones)", Color.FromArgb(230, 220, 190)),
        new FeatureInfo(0xD, FeatureKind.Floor, "water", Color.FromArgb(40, 90, 200)),
        new FeatureInfo(0xE, FeatureKind.Floor, "pit (floor hole)", Color.FromArgb(40, 40, 40)),
        new FeatureInfo(0xF, FeatureKind.Ceiling, "ceiling hole", Color.FromArgb(120, 70, 150)),
    };

    public static readonly string[] CompletionModes =
    {
        "0: never set flag",
        "1: set flag (until map is left)",
        "2: set flag (persistent)",
        "3: set flag (persistent)",
    };

    public static readonly string[] TeleportVariants =
    {
        "0: plain",
        "1: plain",
        "2: chute (\"a chute\" + fall)",
        "3: does nothing",
        "4: stairs sound",
        "5: stairs sound",
        "6: stairs sound",
    };

    public static readonly string[] TrapTypes =
    {
        "0: damage only",
        "1: unconscious",
        "2: stone",
        "3: dies",
        "4: death fall (party dies)",
        "5: lost",
        "6: silenced",
        "7: frightened",
        "8: asleep",
        "9: paralyzed",
        "10: blinded",
        "11: poisoned",
        "12: diseased",
        "13: veggified",
        "14: nauseous",
        "15: cursed",
    };

    public static readonly string[] LockStates = { "0: none", "1: locked", "2: locked", "3: walk through wall" };

    public static readonly string[] HiddenStates = { "0: visible", "1: (unknown 1)", "2: secret (Search reveals)", "3: (unknown 3)" };

    public static readonly string[] FlagOperations = { "0: clear", "1: set", "2: toggle", "3: (unused)" };

    public static readonly string[] FountainEffects =
    {
        "+stamina",
        "+SP (all realms)",
        "+HP",
        "cure poison",
        "cure paralysis",
        "cure status 2",
        "cure minor conditions",
        "(bit 7 unused)",
        "-stamina (can put to sleep)",
        "-SP",
        "-HP (can kill)",
        "poison",
        "paralyze",
        "status 2",
        "sleep",
        "(bit 15 unused)",
    };

    public static readonly string[] SpecialAMeaning =
    {
        "pit (death fall)",       // 0
        "chute (block 10) / death fall", // 1
        "pit (death fall)",       // 2
        "pit (death fall)",       // 3
        "pit (death fall)",       // 4
        "no effect",              // 5
        "pit (death fall)",       // 6
        "no effect",              // 7
        "water (raft needed)",    // 8
        "no effect",              // 9
        "water",                  // 10
        "pit (death fall)",       // 11
        "water (blocks 9-11 never push back)", // 12
        "no effect",              // 13
        "no effect",              // 14
        "no effect",              // 15
    };

    public static string SpecialBMeaning(int map) => map == 2 ? "solid rock (\"you are in rock\")" : "ceiling marker (drawing only)";

    public static FeatureInfo Feature(int id) => Features[id & 0xF];
}
