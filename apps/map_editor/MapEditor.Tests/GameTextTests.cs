using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class GameTextTests
{
    [Test]
    public void HuffmanDecoder_DecodesMsbFirstBits()
    {
        // Root: 0 -> 'A', 1 -> node 1; node 1: 0 -> 'B', 1 -> 'C'.
        var tree = new byte[] { (byte)'A', 0, 0xFF, 0xFF, (byte)'B', 0, (byte)'C', 0 };
        var decoder = new HuffmanDecoder(tree);
        // Bits: 0 10 11 0 -> A B C A
        var output = decoder.Decode(new byte[] { 0b0101_1000 }, 4);
        Assert.That(Encoding.ASCII.GetString(output), Is.EqualTo("ABCA"));
    }

    [Test]
    public void LoadMessageRecords_GivesEveryIdInRangeItsOwnRecord()
    {
        var tree = new byte[] { (byte)'A', 0, 0xFF, 0xFF, (byte)'B', 0, (byte)'C', 0 };
        var dbs = new byte[1024];
        // Record 1: "AB" -> bits 0 10 -> 0b0100_0000 ; record 2: "C" -> bits 11 -> 0b1100_0000.
        dbs[10] = 2; dbs[11] = 2; dbs[12] = 0b0100_0000;
        dbs[13] = 2; dbs[14] = 1; dbs[15] = 0b1100_0000;
        var hdr = new byte[8];
        hdr[0] = 1;
        hdr[2] = 0xD0; hdr[3] = 0x07; // first id 2000
        hdr[4] = 10;                   // offset
        hdr[6] = 1;                    // span 1, bank 0

        var messages = GameText.LoadMessageRecords(dbs, hdr, tree);
        Assert.That(messages[2000], Is.EqualTo("AB"));
        Assert.That(messages[2001], Is.EqualTo("C"));
    }

    [Test]
    public void Record_UsesMasterSizesAndDiskBases()
    {
        var scenario = new byte[200];
        Encoding.ASCII.GetBytes("LONG SWORD").CopyTo(scenario, 100);
        var sizes = new ushort[20];
        sizes[GameText.ItemType] = 74;
        var bases = new uint[10];
        bases[GameText.ItemType] = 100;
        bases[GameText.ItemType + 1] = 200;
        var text = GameText.FromParts(scenario, sizes, bases, new Dictionary<int, string>());

        Assert.That(text.Item(0), Is.EqualTo("LONG SWORD"));
        Assert.That(text.Item(5), Is.EqualTo("item #5"));
        Assert.That(text.RecordCount(GameText.ItemType), Is.EqualTo(1));
    }

    [Test]
    public void Clean_CollapsesControlCharacters()
    {
        Assert.That(GameText.Clean("OPEN^ME\u001fFIRST"), Is.EqualTo("OPEN ME FIRST"));
    }
}
