using System.Collections.Generic;

namespace CharacterRosterEditor;

/// <summary>
/// Spell ids used by the PCFILE.DBS known-spell bitset (bit n = spell id n).
/// Mirrors bane/data/pcfile_spell_catalog.py.
/// </summary>
internal static class SpellCatalog
{
    public static readonly string[] SchoolNames = { "Fire", "Water", "Air", "Earth", "Mental", "Magic" };

    public static readonly IReadOnlyList<SpellDefinition> Spells = new[]
    {
        new SpellDefinition(0, "Energy Blast", "Fire", 1),
        new SpellDefinition(1, "Blinding Flash", "Fire", 2),
        new SpellDefinition(2, "Fireball", "Fire", 3),
        new SpellDefinition(3, "Fire Shield", "Fire", 3),
        new SpellDefinition(4, "Fire Bomb", "Fire", 4),
        new SpellDefinition(5, "Lightning", "Fire", 5),
        new SpellDefinition(6, "Prismic Missile", "Fire", 5),
        new SpellDefinition(7, "Firestorm", "Fire", 6),
        new SpellDefinition(8, "Nuclear Blast", "Fire", 7),
        new SpellDefinition(9, "Chilling Touch", "Water", 1),
        new SpellDefinition(10, "Stamina", "Water", 1),
        new SpellDefinition(11, "Terror", "Water", 1),
        new SpellDefinition(12, "Weaken", "Water", 2),
        new SpellDefinition(13, "Slow", "Water", 2),
        new SpellDefinition(14, "Haste", "Water", 3),
        new SpellDefinition(15, "Cure Paralysis", "Water", 3),
        new SpellDefinition(16, "Ice Shield", "Water", 3),
        new SpellDefinition(17, "Iceball", "Water", 4),
        new SpellDefinition(18, "Paralyze", "Water", 4),
        new SpellDefinition(19, "Deep Freeze", "Water", 5),
        new SpellDefinition(20, "Poison", "Air", 1),
        new SpellDefinition(21, "Missile Shield", "Air", 2),
        new SpellDefinition(22, "Stink Bomb", "Air", 3),
        new SpellDefinition(23, "Air Pocket", "Air", 3),
        new SpellDefinition(24, "Silence", "Air", 3),
        new SpellDefinition(25, "Poison Gas", "Air", 4),
        new SpellDefinition(26, "Cure Poison", "Air", 4),
        new SpellDefinition(27, "Whirlwind", "Air", 4),
        new SpellDefinition(28, "Purify Air", "Air", 5),
        new SpellDefinition(29, "Deadly Poison", "Air", 5),
        new SpellDefinition(30, "Levitate", "Air", 5),
        new SpellDefinition(31, "Toxic Vapors", "Air", 6),
        new SpellDefinition(32, "Noxious Fumes", "Air", 6),
        new SpellDefinition(33, "Asphyxiation", "Air", 6),
        new SpellDefinition(34, "Deadly Air", "Air", 7),
        new SpellDefinition(35, "Acid Splash", "Earth", 1),
        new SpellDefinition(36, "Itching Skin", "Earth", 1),
        new SpellDefinition(37, "Armor Shield", "Earth", 1),
        new SpellDefinition(38, "Direction", "Earth", 1),
        new SpellDefinition(39, "Knock-knock", "Earth", 2),
        new SpellDefinition(40, "Blades", "Earth", 3),
        new SpellDefinition(41, "Armorplate", "Earth", 3),
        new SpellDefinition(42, "Web", "Earth", 3),
        new SpellDefinition(43, "Acid Bomb", "Earth", 4),
        new SpellDefinition(44, "Armormelt", "Earth", 4),
        new SpellDefinition(45, "Create Life", "Earth", 5),
        new SpellDefinition(46, "Cure Stone", "Earth", 6),
        new SpellDefinition(47, "Mental Attack", "Mental", 1),
        new SpellDefinition(48, "Sleep", "Mental", 1),
        new SpellDefinition(49, "Bless", "Mental", 1),
        new SpellDefinition(50, "Charm", "Mental", 1),
        new SpellDefinition(51, "Cure Lesser Cnd", "Mental", 2),
        new SpellDefinition(52, "Divine Trap", "Mental", 2),
        new SpellDefinition(53, "Detect Secret", "Mental", 2),
        new SpellDefinition(54, "Identify", "Mental", 2),
        new SpellDefinition(55, "Hold Monsters", "Mental", 3),
        new SpellDefinition(56, "Mindread", "Mental", 3),
        new SpellDefinition(57, "Sane Mind", "Mental", 3),
        new SpellDefinition(58, "Psionic Blast", "Mental", 4),
        new SpellDefinition(59, "Illusion", "Mental", 4),
        new SpellDefinition(60, "Wizard Eye", "Mental", 4),
        new SpellDefinition(61, "Death", "Mental", 5),
        new SpellDefinition(62, "Locate Object", "Mental", 6),
        new SpellDefinition(63, "Mind Flay", "Mental", 7),
        new SpellDefinition(64, "Heal Wounds", "Magic", 1),
        new SpellDefinition(65, "Make Wounds", "Magic", 1),
        new SpellDefinition(66, "Magic Missile", "Magic", 2),
        new SpellDefinition(67, "Dispel Undead", "Magic", 2),
        new SpellDefinition(68, "Enchanted Blade", "Magic", 2),
        new SpellDefinition(69, "Blink", "Magic", 3),
        new SpellDefinition(70, "Magic Screen", "Magic", 4),
        new SpellDefinition(71, "Conjuration", "Magic", 4),
        new SpellDefinition(72, "Anti-magic", "Magic", 5),
        new SpellDefinition(73, "Remove Curse", "Magic", 5),
        new SpellDefinition(74, "Lifesteal", "Magic", 6),
        new SpellDefinition(75, "Astral Gate", "Magic", 6),
        new SpellDefinition(76, "Word Of Death", "Magic", 7),
        new SpellDefinition(77, "Resurrection", "Magic", 7),
        new SpellDefinition(78, "Death Wish", "Magic", 7),
        new SpellDefinition(79, "Holy Water", "Magic", 0),
        new SpellDefinition(80, "Helpfood", "Magic", 0),
        new SpellDefinition(81, "Magicfood", "Magic", 0),
    };

    public static int SpellCount => Spells.Count;
}

internal sealed class SpellDefinition
{
    public SpellDefinition(int id, string name, string school, int level)
    {
        Id = id;
        Name = name;
        School = school;
        Level = level;
    }

    public int Id { get; }

    public string Name { get; }

    public string School { get; }

    /// <summary>Spell level; 0 for item-only effects.</summary>
    public int Level { get; }

    public override string ToString() => Level > 0 ? $"{Id,2}: {Name} ({School} {Level})" : $"{Id,2}: {Name} ({School})";
}
