using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MapEditor;

/// <summary>How the value of an event field is shown and edited.</summary>
internal enum FieldKind
{
    Number,
    Hex,
    Bool,
    Choice,
    Direction,
    Message,
    Item,
    Monster,
    Npc,
    Treasure,
    Map,
    MapFlag,
    GlobalFlag,
    Feature,
    Wall,
    Sound,
    Completion,
}

/// <summary>A bit range of one of an event's value slots (w0, w1, w2 or param).</summary>
internal sealed class EventField
{
    public EventField(string name, EventSlot slot, int shift, int width, FieldKind kind, string[]? choices = null, string? help = null)
    {
        Name = name;
        Slot = slot;
        Shift = shift;
        Width = width;
        Kind = kind;
        Choices = choices;
        Help = help;
    }

    public string Name { get; }

    public EventSlot Slot { get; }

    public int Shift { get; }

    public int Width { get; }

    public FieldKind Kind { get; }

    public string[]? Choices { get; }

    public string? Help { get; }

    public int MaxValue => (1 << Width) - 1;

    public string Location
    {
        get
        {
            var slot = Slot == EventSlot.Param ? "param" : Slot.ToString().ToLowerInvariant();
            var slotWidth = Slot == EventSlot.Param ? 8 : 16;
            if (Shift == 0 && Width == slotWidth)
            {
                return slot;
            }

            return Width == 1 ? $"{slot} bit {Shift}" : $"{slot} bits {Shift}-{Shift + Width - 1}";
        }
    }

    public int Get(MapEvent entry) => BitPacking.Extract(entry.GetSlot(Slot), Shift, Width);

    public void Set(MapEvent entry, int value)
    {
        if (value < 0 || value > MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{Name} must be between 0 and {MaxValue}.");
        }

        entry.SetSlot(Slot, BitPacking.Insert(entry.GetSlot(Slot), Shift, Width, value));
    }
}

internal sealed class OpcodeInfo
{
    public OpcodeInfo(byte opcode, string name, char glyph, string summary, IReadOnlyList<EventField> fields, Func<MapEvent, INameLookup, string> describe)
    {
        Opcode = opcode;
        Name = name;
        Glyph = glyph;
        Summary = summary;
        Fields = fields;
        Describe = describe;
    }

    public byte Opcode { get; }

    public string Name { get; }

    public char Glyph { get; }

    public string Summary { get; }

    public IReadOnlyList<EventField> Fields { get; }

    public Func<MapEvent, INameLookup, string> Describe { get; }

    public string Label => $"0x{Opcode:X2} {Name}";

    public override string ToString() => Label;
}

/// <summary>
/// The decoded event opcodes (WMAZE 0xC807, dispatch at true 0xC9CE) and the meaning of their bits.
/// See file_format_docs/MAP_NEWGAME_DBS.md, "Chunk B".
/// </summary>
internal static class EventSchema
{
    private static readonly Dictionary<byte, OpcodeInfo> ByOpcode = Build().ToDictionary(o => o.Opcode);

    public static IEnumerable<OpcodeInfo> All => ByOpcode.Values.OrderBy(o => o.Opcode);

    public static bool IsKnownOpcode(byte opcode) => ByOpcode.ContainsKey(opcode);

    public static OpcodeInfo? Get(byte opcode) => ByOpcode.TryGetValue(opcode, out var info) ? info : null;

    public static string NameOf(byte opcode)
    {
        if (opcode == 0)
        {
            return "(empty)";
        }

        return ByOpcode.TryGetValue(opcode, out var info) ? info.Name : $"OP{opcode:X2} (no-op)";
    }

    public static string Describe(MapEvent entry, INameLookup names)
    {
        if (entry.IsEmpty)
        {
            return "(empty slot)";
        }

        var info = Get(entry.Opcode);
        if (info == null)
        {
            return $"opcode 0x{entry.Opcode:X2} is a no-op in the game; w0={entry.W0} w1=0x{entry.W1:X4} w2=0x{entry.W2:X4} param={entry.Param}";
        }

        try
        {
            return info.Describe(entry, names);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException)
        {
            return info.Name;
        }
    }

    /// <summary>Formats one field value for display, with names where the lookup knows them.</summary>
    public static string FormatValue(EventField field, int value, INameLookup names)
    {
        switch (field.Kind)
        {
            case FieldKind.Bool: return value != 0 ? "yes" : "no";
            case FieldKind.Hex: return $"0x{value:X}";
            case FieldKind.Choice:
            case FieldKind.Completion:
                var choices = field.Kind == FieldKind.Completion ? GameConstants.CompletionModes : field.Choices;
                return choices != null && value < choices.Length ? choices[value] : value.ToString();
            case FieldKind.Direction: return value <= 3 ? $"{value}: {Directions.Name(value)}" : value.ToString();
            case FieldKind.Message: return value == 0 ? "0 (none)" : WithName(value, names.Message(value), quote: true);
            case FieldKind.Item: return WithName(value, names.Item(value));
            case FieldKind.Monster: return WithName(value, names.Monster(value));
            case FieldKind.Npc: return WithName(value, names.Npc(value));
            case FieldKind.Treasure: return WithName(value, names.Treasure(value));
            case FieldKind.Map: return value == 99 ? "99 (leave maze)" : value.ToString();
            case FieldKind.MapFlag: return value == 0 ? "0 (none)" : $"flag {value}";
            case FieldKind.GlobalFlag: return $"global flag {value}";
            case FieldKind.Feature: return GameConstants.Feature(value).Label;
            case FieldKind.Wall: return GameConstants.WallNames[value & 3];
            default: return value.ToString();
        }
    }

    /// <summary>True when a lookup returned only its numeric placeholder (no name data loaded).</summary>
    public static bool IsPlaceholder(int id, string text)
    {
        return text.EndsWith("#" + id, StringComparison.Ordinal) || text == "msg " + id;
    }

    private static string WithName(int id, string name, bool quote = false)
    {
        if (IsPlaceholder(id, name))
        {
            return id.ToString();
        }

        return quote ? $"{id} \"{name}\"" : $"{id} {name}";
    }

    // ------------------------------------------------------------------ definitions

    private static EventField F(string name, EventSlot slot, int shift, int width, FieldKind kind, string? help = null)
        => new EventField(name, slot, shift, width, kind, null, help);

    private static EventField C(string name, EventSlot slot, int shift, int width, string[] choices, string? help = null)
        => new EventField(name, slot, shift, width, FieldKind.Choice, choices, help);

    private static EventField[] Target() => new[]
    {
        F("Target column", EventSlot.W2, 0, 3, FieldKind.Number),
        F("Target row", EventSlot.W2, 3, 3, FieldKind.Number),
        F("Target block", EventSlot.W2, 6, 4, FieldKind.Number),
    };

    private static string TargetText(MapEvent e)
    {
        return $"block {BitPacking.Extract(e.W2, 6, 4)} (col {BitPacking.Extract(e.W2, 0, 3)}, row {BitPacking.Extract(e.W2, 3, 3)})";
    }

    private static string Msg(INameLookup n, int id)
    {
        if (id == 0)
        {
            return "none";
        }

        var text = n.Message(id);
        return IsPlaceholder(id, text) ? $"#{id}" : $"#{id} \"{text}\"";
    }

    private static string Named(int id, string name) => IsPlaceholder(id, name) ? $"#{id}" : $"#{id} {name}";

    private static string Face(int dir) => Directions.Name(dir);

    private static IEnumerable<OpcodeInfo> Build()
    {
        yield return new OpcodeInfo(0x01, "Teleport / map change", 'T',
            "Moves the party to a cell, on this map or another. Map 99 leaves the maze without redrawing.",
            Target().Concat(new[]
            {
                F("Completion", EventSlot.W2, 10, 2, FieldKind.Completion),
                F("Target map", EventSlot.Param, 0, 8, FieldKind.Map, "99 = special exit (map -1)."),
                C("Variant", EventSlot.W0, 0, 16, GameConstants.TeleportVariants, "Jump table at true 0xA365."),
                F("w1 (unused)", EventSlot.W1, 0, 16, FieldKind.Number),
            }).ToArray(),
            (e, n) => $"teleport to {(e.Param == 99 ? "special exit" : "map " + e.Param)} {TargetText(e)}"
                + (e.W0 >= 2 && e.W0 < GameConstants.TeleportVariants.Length ? $" [{GameConstants.TeleportVariants[e.W0].Substring(3)}]" : string.Empty));

        yield return new OpcodeInfo(0x02, "Spinner / forced move", 'S',
            "Turns or pushes the party.",
            new[]
            {
                F("Repeat count", EventSlot.W2, 0, 8, FieldKind.Number),
                F("Allow direction 0 (+row)", EventSlot.W2, 8, 1, FieldKind.Bool),
                F("Allow direction 1 (+col)", EventSlot.W2, 9, 1, FieldKind.Bool),
                F("Allow direction 2 (-row)", EventSlot.W2, 10, 1, FieldKind.Bool),
                F("Allow direction 3 (-col)", EventSlot.W2, 11, 1, FieldKind.Bool),
                F("Animate", EventSlot.W2, 12, 1, FieldKind.Bool),
                F("Clockwise", EventSlot.W2, 13, 1, FieldKind.Bool),
                F("Random distance", EventSlot.W2, 14, 1, FieldKind.Bool),
                F("w2 bit 15", EventSlot.W2, 15, 1, FieldKind.Bool),
                F("Distance", EventSlot.Param, 0, 8, FieldKind.Number),
                F("Delay", EventSlot.W1, 0, 16, FieldKind.Number),
                F("Message", EventSlot.W0, 0, 16, FieldKind.Message),
            },
            (e, n) =>
            {
                var dirs = string.Join(",", Enumerable.Range(0, 4).Where(d => ((e.W2 >> (8 + d)) & 1) != 0).Select(Directions.ShortName));
                return $"spinner x{e.W2 & 0xFF}, distance {e.Param}, directions [{dirs}]{((e.W2 & 0x2000) != 0 ? ", clockwise" : string.Empty)}";
            });

        yield return new OpcodeInfo(0x03, "Treasure", '$',
            "Gives a SCENARIO.DBS treasure record (state 0x15, WTREA).",
            new[]
            {
                F("Treasure record", EventSlot.Param, 0, 8, FieldKind.Treasure),
                F("Message on entry", EventSlot.W0, 0, 16, FieldKind.Message),
                F("Message when opened", EventSlot.W1, 0, 16, FieldKind.Message),
                F("Container (loot via OPEN)", EventSlot.W2, 8, 1, FieldKind.Bool, "Off: loot is given on entry."),
                F("Directional", EventSlot.W2, 14, 1, FieldKind.Bool),
                F("Facing", EventSlot.W2, 12, 2, FieldKind.Direction),
                F("w2 bits 0-7", EventSlot.W2, 0, 8, FieldKind.Hex),
                F("w2 bits 9-11", EventSlot.W2, 9, 3, FieldKind.Hex),
                F("w2 bit 15", EventSlot.W2, 15, 1, FieldKind.Bool),
            },
            (e, n) => $"treasure {Named(e.Param, n.Treasure(e.Param))} ({((e.W2 & 0x100) != 0 ? "container" : "on entry")}); msg {Msg(n, e.W0)}"
                + ((e.W2 & 0x4000) != 0 ? $", facing {Face((e.W2 >> 12) & 3)}" : string.Empty));

        yield return new OpcodeInfo(0x04, "Fixed combat", 'C',
            "Starts a fight with a monster, or with a random group from an encounter table.",
            new[]
            {
                F("Use encounter table", EventSlot.W2, 3, 1, FieldKind.Bool),
                F("Monster / table", EventSlot.Param, 0, 8, FieldKind.Monster, "Monster ID, or the encounter table if 'Use encounter table' is on."),
                F("Completion", EventSlot.W2, 4, 2, FieldKind.Completion),
                F("w2 bits 0-2", EventSlot.W2, 0, 3, FieldKind.Hex),
                F("w2 bits 6-15", EventSlot.W2, 6, 10, FieldKind.Hex),
                F("w0", EventSlot.W0, 0, 16, FieldKind.Number),
                F("w1", EventSlot.W1, 0, 16, FieldKind.Number),
            },
            (e, n) => (e.W2 & 8) != 0 ? $"fixed combat: encounter table {e.Param}" : $"fixed combat: monster {Named(e.Param, n.Monster(e.Param))}");

        yield return new OpcodeInfo(0x05, "NPC", 'N',
            "Meets an NPC (state 0x12, WMNPC).",
            new[]
            {
                F("NPC", EventSlot.Param, 0, 8, FieldKind.Npc),
                F("Directional", EventSlot.W2, 2, 1, FieldKind.Bool),
                F("Facing", EventSlot.W2, 0, 2, FieldKind.Direction),
                F("w2 bits 3-15", EventSlot.W2, 3, 13, FieldKind.Hex),
                F("w0", EventSlot.W0, 0, 16, FieldKind.Number),
                F("w1", EventSlot.W1, 0, 16, FieldKind.Number),
            },
            (e, n) => $"NPC {Named(e.Param, n.Npc(e.Param))}" + ((e.W2 & 4) != 0 ? $", facing {Face(e.W2 & 3)}" : string.Empty));

        yield return new OpcodeInfo(0x06, "Item check", 'i',
            "BRANCH(w1, param, !found): if the party holds the item, flag w1 is cleared and flag param set; otherwise the reverse.",
            new[]
            {
                F("Item", EventSlot.W0, 0, 16, FieldKind.Item),
                F("Flag set when missing (w1)", EventSlot.W1, 0, 16, FieldKind.MapFlag),
                F("Flag set when found (param)", EventSlot.Param, 0, 8, FieldKind.MapFlag),
                F("Completion when found", EventSlot.W2, 0, 2, FieldKind.Completion),
                F("w2 bits 2-15", EventSlot.W2, 2, 14, FieldKind.Hex),
            },
            (e, n) => $"has {n.Item(e.W0)}? found: flag {e.Param}, missing: flag {e.W1}");

        var lockFields = new List<EventField>();
        for (var d = 0; d < 4; d++)
        {
            lockFields.Add(C($"Lock {Directions.Name(d)}", EventSlot.W2, 2 * d, 2, GameConstants.LockStates));
        }

        for (var d = 0; d < 4; d++)
        {
            lockFields.Add(C($"Hidden {Directions.Name(d)}", EventSlot.W2, 8 + (2 * d), 2, GameConstants.HiddenStates));
        }

        lockFields.Add(F("Key item", EventSlot.W1, 0, 16, FieldKind.Item, "0 = no key."));
        lockFields.Add(F("Lock difficulty", EventSlot.Param, 0, 5, FieldKind.Number));
        lockFields.Add(F("Completion", EventSlot.Param, 5, 2, FieldKind.Completion));
        lockFields.Add(F("param bit 7", EventSlot.Param, 7, 1, FieldKind.Bool));
        lockFields.Add(F("Message", EventSlot.W0, 0, 16, FieldKind.Message));
        yield return new OpcodeInfo(0x07, "Door lock / secret door", 'D',
            "Locks doors and hides secret doors on the sides of this cell. Secret doors must sit on solid (2) walls.",
            lockFields,
            (e, n) =>
            {
                var parts = new List<string>();
                for (var d = 0; d < 4; d++)
                {
                    var lockState = (e.W2 >> (2 * d)) & 3;
                    var hidden = (e.W2 >> (8 + (2 * d))) & 3;
                    if (lockState == 0 && hidden == 0)
                    {
                        continue;
                    }

                    var text = Directions.ShortName(d) + ":";
                    text += lockState == 3 ? "walk-through" : lockState != 0 ? "locked" : string.Empty;
                    text += hidden == 2 ? " secret" : hidden != 0 ? $" hidden{hidden}" : string.Empty;
                    parts.Add(text);
                }

                return $"lock [{string.Join(" ", parts)}] difficulty {e.Param & 0x1F}" + (e.W1 != 0 ? $", key {n.Item(e.W1)}" : string.Empty);
            });

        yield return new OpcodeInfo(0x08, "Search spot", '?',
            "Shows a message, or runs a notice check if the message is 0. The Search command uses the w2 fields.",
            new[]
            {
                F("Message (0 = notice check)", EventSlot.W0, 0, 16, FieldKind.Message),
                F("Flag set by Search", EventSlot.W2, 0, 8, FieldKind.MapFlag),
                F("Completion", EventSlot.W2, 8, 2, FieldKind.Completion),
                F("w2 bit 10", EventSlot.W2, 10, 1, FieldKind.Bool, "Meaning unknown."),
                F("w2 bit 11", EventSlot.W2, 11, 1, FieldKind.Bool),
                F("Facing", EventSlot.W2, 12, 2, FieldKind.Direction),
                F("Directional", EventSlot.W2, 14, 1, FieldKind.Bool),
                F("w2 bit 15", EventSlot.W2, 15, 1, FieldKind.Bool),
                F("w1", EventSlot.W1, 0, 16, FieldKind.Number),
                F("param", EventSlot.Param, 0, 8, FieldKind.Number),
            },
            (e, n) => $"search spot: {(e.W0 > 0 ? Msg(n, e.W0) : "notice check")}" + ((e.W2 & 0xFF) != 0 ? $", sets flag {e.W2 & 0xFF}" : string.Empty));

        yield return new OpcodeInfo(0x09, "Trap", 'X',
            "Damages party members who fail the avoid check, then applies the trap type.",
            new[]
            {
                C("Trap type", EventSlot.W2, 8, 4, GameConstants.TrapTypes),
                F("Damage", EventSlot.W2, 0, 4, FieldKind.Number),
                F("Level", EventSlot.W2, 4, 4, FieldKind.Number),
                F("Levitation protects", EventSlot.W2, 12, 1, FieldKind.Bool),
                F("Completion", EventSlot.W2, 13, 2, FieldKind.Completion),
                F("No damage", EventSlot.W2, 15, 1, FieldKind.Bool),
                F("Resist stat (0 = none)", EventSlot.W1, 0, 16, FieldKind.Number, "Character byte +0x152+w1 is compared against random(100)."),
                F("Sound (>= 0xE is music)", EventSlot.Param, 0, 8, FieldKind.Sound),
                F("Message", EventSlot.W0, 0, 16, FieldKind.Message),
            },
            (e, n) =>
            {
                var type = (e.W2 >> 8) & 0xF;
                return $"trap {GameConstants.TrapTypes[type].Substring(type < 10 ? 3 : 4)}, level {(e.W2 >> 4) & 0xF}, damage {e.W2 & 0xF}"
                    + ((e.W2 & 0x1000) != 0 ? ", levitation protects" : string.Empty)
                    + ((e.W2 & 0x8000) != 0 ? ", no damage" : string.Empty);
            });

        yield return new OpcodeInfo(0x0A, "Set walls", 'W',
            "Rewrites the four walls of a target cell.",
            Target().Concat(new[]
            {
                F("Redraw", EventSlot.W2, 10, 1, FieldKind.Bool),
                F("Completion", EventSlot.W2, 11, 2, FieldKind.Completion),
                F("w2 bits 13-15", EventSlot.W2, 13, 3, FieldKind.Hex),
                F("Wall 0 (+row)", EventSlot.Param, 0, 2, FieldKind.Wall),
                F("Wall 1 (+col)", EventSlot.Param, 2, 2, FieldKind.Wall),
                F("Wall 2 (-row)", EventSlot.Param, 4, 2, FieldKind.Wall),
                F("Wall 3 (-col)", EventSlot.Param, 6, 2, FieldKind.Wall),
                F("Sound", EventSlot.W0, 0, 16, FieldKind.Sound),
                F("w1", EventSlot.W1, 0, 16, FieldKind.Number),
            }).ToArray(),
            (e, n) => $"set walls of {TargetText(e)} to [" + string.Join(", ", Enumerable.Range(0, 4).Select(d => GameConstants.WallNames[(e.Param >> (2 * d)) & 3].Substring(3))) + "]");

        yield return new OpcodeInfo(0x0B, "Flag operation", 'f',
            "Runs when flag w0 and flag w1 both equal the test value, then changes a flag (possibly on another map).",
            new[]
            {
                F("Test flag A", EventSlot.W0, 0, 16, FieldKind.MapFlag),
                F("Test flag B", EventSlot.W1, 0, 16, FieldKind.MapFlag),
                F("Test value", EventSlot.W2, 15, 1, FieldKind.Bool),
                C("Operation", EventSlot.W2, 12, 2, GameConstants.FlagOperations),
                F("Flag to change", EventSlot.W2, 0, 8, FieldKind.MapFlag),
                F("Map of flag", EventSlot.W2, 8, 4, FieldKind.Map),
                F("Persist", EventSlot.W2, 14, 1, FieldKind.Bool),
                F("Sound", EventSlot.Param, 0, 8, FieldKind.Sound),
            },
            (e, n) => $"if flag {e.W0} = flag {e.W1} = {(e.W2 >> 15) & 1}: {GameConstants.FlagOperations[(e.W2 >> 12) & 3].Substring(3)} map {(e.W2 >> 8) & 0xF} flag {e.W2 & 0xFF}"
                + ((e.W2 & 0x4000) != 0 ? " (persist)" : string.Empty));

        yield return new OpcodeInfo(0x0C, "Choice / sequence puzzle", 'P',
            "Option texts are messages from w0; each starts with 2 ASCII digits naming its flag.",
            new[]
            {
                F("First option message", EventSlot.W0, 0, 16, FieldKind.Message),
                F("Choice count", EventSlot.W2, 0, 4, FieldKind.Number),
                F("Rounds", EventSlot.W2, 4, 4, FieldKind.Number),
                F("Sound", EventSlot.W2, 8, 4, FieldKind.Sound),
                F("Options", EventSlot.W2, 12, 4, FieldKind.Number),
                F("Fail flag", EventSlot.W1, 0, 8, FieldKind.MapFlag),
                F("Success flag", EventSlot.W1, 8, 8, FieldKind.MapFlag),
                F("Intro message offset", EventSlot.Param, 0, 8, FieldKind.Number),
            },
            (e, n) => $"choice puzzle: options from {Msg(n, e.W0)}, {e.W2 & 0xF} choices, {(e.W2 >> 4) & 0xF} rounds; success flag {e.W1 >> 8}, fail flag {e.W1 & 0xFF}");

        yield return new OpcodeInfo(0x0D, "Typed answer", 'A',
            "Accepted answers are messages w0 + (w2 & 0xFF). BRANCH(w1, param, failed).",
            new[]
            {
                F("First answer message", EventSlot.W0, 0, 16, FieldKind.Message),
                F("Answer count / offset", EventSlot.W2, 0, 8, FieldKind.Number),
                F("Completion - 1", EventSlot.W2, 8, 1, FieldKind.Number, "Completion mode is this bit + 1."),
                F("Facing", EventSlot.W2, 9, 2, FieldKind.Direction),
                F("Directional", EventSlot.W2, 11, 1, FieldKind.Bool),
                F("w2 bits 12-15", EventSlot.W2, 12, 4, FieldKind.Hex),
                F("Flag set on failure (w1)", EventSlot.W1, 0, 16, FieldKind.MapFlag),
                F("Flag set on success (param)", EventSlot.Param, 0, 8, FieldKind.MapFlag),
            },
            (e, n) => $"typed answer: {Msg(n, e.W0)} (+{e.W2 & 0xFF}); success flag {e.Param}, fail flag {e.W1}");

        yield return new OpcodeInfo(0x10, "Message", 'M',
            "Shows a message.",
            new[]
            {
                F("Message", EventSlot.W0, 0, 16, FieldKind.Message),
                F("Completion", EventSlot.W2, 0, 2, FieldKind.Completion),
                F("Style", EventSlot.W2, 2, 1, FieldKind.Bool),
                F("w2 bit 3", EventSlot.W2, 3, 1, FieldKind.Bool),
                F("Facing", EventSlot.W2, 4, 2, FieldKind.Direction),
                F("Directional", EventSlot.W2, 6, 1, FieldKind.Bool),
                F("w2 bits 7-15", EventSlot.W2, 7, 9, FieldKind.Hex),
                F("w1", EventSlot.W1, 0, 16, FieldKind.Number),
                F("param", EventSlot.Param, 0, 8, FieldKind.Number),
            },
            (e, n) => $"message {Msg(n, e.W0)}" + ((e.W2 & 0x40) != 0 ? $", facing {Face((e.W2 >> 4) & 3)}" : string.Empty));

        yield return new OpcodeInfo(0x13, "Item use", 'U',
            "Handled in WDOPT: using the item in this cell clears one flag and sets another.",
            new[]
            {
                F("Item", EventSlot.W0, 0, 16, FieldKind.Item),
                F("Flag to clear", EventSlot.W2, 0, 8, FieldKind.MapFlag),
                F("Flag to set", EventSlot.W2, 8, 8, FieldKind.MapFlag),
                F("Sound / music", EventSlot.Param, 0, 8, FieldKind.Sound),
                F("w1", EventSlot.W1, 0, 16, FieldKind.Number),
            },
            (e, n) => $"use {n.Item(e.W0)}: clear flag {e.W2 & 0xFF}, set flag {e.W2 >> 8}");

        yield return new OpcodeInfo(0x15, "Gate / portcullis", 'G',
            "Opens (wall becomes 1) or closes (wall becomes 2) an edge of a target cell.",
            Target().Concat(new[]
            {
                F("Animate", EventSlot.W2, 10, 1, FieldKind.Bool),
                F("Close instead of open", EventSlot.W2, 11, 1, FieldKind.Bool),
                F("w2 bits 12-15", EventSlot.W2, 12, 4, FieldKind.Hex),
                F("Edge direction", EventSlot.W1, 8, 8, FieldKind.Direction),
                F("w1 low byte", EventSlot.W1, 0, 8, FieldKind.Hex),
                F("Animation parameters", EventSlot.W0, 0, 16, FieldKind.Hex),
                F("Sound", EventSlot.Param, 0, 8, FieldKind.Sound),
            }).ToArray(),
            (e, n) => $"gate {((e.W2 & 0x800) != 0 ? "close" : "open")} {TargetText(e)} edge {Directions.Name(e.W1 >> 8)}");

        yield return new OpcodeInfo(0x16, "Random branch", 'R',
            "With probability param/N enables flag w0, otherwise flag w1.",
            new[]
            {
                F("N", EventSlot.W2, 0, 8, FieldKind.Number),
                F("Chance (out of N)", EventSlot.Param, 0, 8, FieldKind.Number),
                F("Flag if chosen", EventSlot.W0, 0, 16, FieldKind.MapFlag),
                F("Flag otherwise", EventSlot.W1, 0, 16, FieldKind.MapFlag),
                F("Persist", EventSlot.W2, 8, 1, FieldKind.Bool),
                F("Completion", EventSlot.W2, 9, 2, FieldKind.Completion),
                F("w2 bits 11-15", EventSlot.W2, 11, 5, FieldKind.Hex),
            },
            (e, n) => $"random {e.Param}/{e.W2 & 0xFF}: flag {e.W0}, else flag {e.W1}");

        yield return new OpcodeInfo(0x17, "Set feature", 'F',
            "Rewrites the feature and feature facing of a target cell.",
            Target().Concat(new[]
            {
                F("Redraw", EventSlot.W2, 10, 1, FieldKind.Bool),
                F("Completion", EventSlot.W2, 11, 2, FieldKind.Completion),
                F("w2 bits 13-15", EventSlot.W2, 13, 3, FieldKind.Hex),
                F("Feature", EventSlot.W0, 0, 4, FieldKind.Feature),
                F("w0 bits 4-15", EventSlot.W0, 4, 12, FieldKind.Hex),
                F("Feature facing", EventSlot.Param, 0, 2, FieldKind.Direction),
                F("param bits 2-7", EventSlot.Param, 2, 6, FieldKind.Hex),
                F("Sound", EventSlot.W1, 0, 16, FieldKind.Sound),
            }).ToArray(),
            (e, n) => $"set feature of {TargetText(e)} to {GameConstants.Feature(e.W0 & 0xF).Label} facing {Face(e.Param & 3)}");

        yield return new OpcodeInfo(0x18, "Global flag test", 'g',
            "BRANCH(w1, param, global_flag[w0]): if the global flag is set, flag param is cleared and flag w1 set; otherwise the reverse.",
            new[]
            {
                F("Global flag", EventSlot.W0, 0, 16, FieldKind.GlobalFlag),
                F("Flag if set (w1)", EventSlot.W1, 0, 16, FieldKind.MapFlag),
                F("Flag if clear (param)", EventSlot.Param, 0, 8, FieldKind.MapFlag),
                F("Completion", EventSlot.W2, 0, 2, FieldKind.Completion),
                F("w2 bits 2-15", EventSlot.W2, 2, 14, FieldKind.Hex),
            },
            (e, n) => $"global flag {e.W0} set? flag {e.W1}, else flag {e.Param}");

        var fountain = new List<EventField>
        {
            F("Message", EventSlot.W0, 0, 16, FieldKind.Message),
            F("Required facing", EventSlot.Param, 0, 8, FieldKind.Direction),
            F("Dice count", EventSlot.W1, 4, 4, FieldKind.Number),
            F("Dice sides", EventSlot.W1, 0, 4, FieldKind.Number),
            F("w1 bits 8-15", EventSlot.W1, 8, 8, FieldKind.Hex),
        };
        for (var bit = 0; bit < 16; bit++)
        {
            fountain.Add(F($"Effect: {GameConstants.FountainEffects[bit]}", EventSlot.W2, bit, 1, FieldKind.Bool));
        }

        yield return new OpcodeInfo(0x19, "Fountain / drink", 'H',
            "A character drinks; each set w2 bit applies an effect rolled with the dice.",
            fountain,
            (e, n) =>
            {
                var effects = Enumerable.Range(0, 15).Where(b => b != 7 && ((e.W2 >> b) & 1) != 0).Select(b => GameConstants.FountainEffects[b]).ToList();
                return $"drink: {(effects.Count == 0 ? "nothing" : string.Join(", ", effects))}; dice {(e.W1 >> 4) & 0xF}d{e.W1 & 0xF}; facing {Face(e.Param & 3)}";
            });
    }

    public static string DescribeFields(MapEvent entry, INameLookup names)
    {
        var info = Get(entry.Opcode);
        if (info == null)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var field in info.Fields)
        {
            builder.AppendLine($"{field.Name} [{field.Location}]: {FormatValue(field, field.Get(entry), names)}");
        }

        return builder.ToString();
    }
}
