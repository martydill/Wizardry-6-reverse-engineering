using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace PicEditor.Tests;

/// <summary>
/// The PIC frame table (file_format_docs/MONSTER_PIC.md): 25 records of 24 bytes from offset 0, frame N = record N-1,
/// at most 160 tiles a frame.
/// </summary>
[TestFixture]
public sealed class PicFrameTableTests
{
    [Test]
    public void Load_KeepsEmptyRecordsAsSlots_SoFrameNumbersMatchTheGame()
    {
        var header = new byte[600];
        WriteRecord(header, 0, 600, 1, 1, 0x01);   // frame 1
        WriteRecord(header, 2, 632, 1, 1, 0x01);   // frame 3 (frame 2 empty)
        var path = WritePic(header, Tile(1), Tile(4));
        try
        {
            var doc = ImageFormats.Load(path);
            Assert.That(doc.Frames.Count, Is.EqualTo(3));
            Assert.That(doc.Frames[0].IsEmptySlot, Is.False);
            Assert.That(doc.Frames[0].Pixels[0], Is.EqualTo((byte)1));
            Assert.That(doc.Frames[1].IsEmptySlot, Is.True);
            Assert.That(doc.Frames[2].Pixels[0], Is.EqualTo((byte)4));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void SavePic_WritesEmptySlotsAndA600ByteTable()
    {
        var doc = new SpriteDocument { Kind = "pic" };
        doc.Frames.Add(IndexedFrame.CreateEmptySlot());
        doc.Frames.Add(new IndexedFrame { Width = 8, Height = 8, Pixels = Enumerable.Repeat((byte)6, 64).ToArray() });
        var path = Path.Combine(Path.GetTempPath(), $"sprite-{Guid.NewGuid():N}.pic");
        try
        {
            ImageFormats.SavePic(path, doc);
            var reloaded = ImageFormats.Load(path);
            Assert.That(reloaded.Frames.Count, Is.EqualTo(2));
            Assert.That(reloaded.Frames[0].IsEmptySlot, Is.True);
            Assert.That(reloaded.Frames[1].IsEmptySlot, Is.False);
            Assert.That(reloaded.Frames[1].Pixels[0], Is.EqualTo((byte)6));

            // Literal-run encoding: first chunk byte is a run length, then record 0's offset word = header length.
            var raw = File.ReadAllBytes(path);
            Assert.That(raw[1] | (raw[2] << 8), Is.EqualTo(600));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void SavePic_Throws_WhenMoreThan25Frames()
    {
        var doc = new SpriteDocument { Kind = "pic" };
        for (var i = 0; i < 26; i++)
        {
            doc.Frames.Add(new IndexedFrame { Width = 8, Height = 8, Pixels = new byte[64] });
        }

        var path = Path.Combine(Path.GetTempPath(), $"sprite-{Guid.NewGuid():N}.pic");
        try
        {
            Assert.That(() => ImageFormats.SavePic(path, doc), Throws.InstanceOf<InvalidDataException>());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Load_Throws_WhenFrameHasMoreTilesThanTheMaskDescribes()
    {
        var header = new byte[600];
        WriteRecord(header, 0, 600, 13, 13, 0xFF);   // 169 tiles > 160
        var path = WritePic(header, Tile(1));
        try
        {
            Assert.That(() => ImageFormats.Load(path), Throws.InstanceOf<InvalidDataException>());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteRecord(byte[] header, int index, int offset, int widthTiles, int heightTiles, byte firstMaskByte)
    {
        var o = index * 24;
        header[o] = (byte)offset;
        header[o + 1] = (byte)(offset >> 8);
        header[o + 2] = (byte)widthTiles;
        header[o + 3] = (byte)heightTiles;
        header[o + 4] = firstMaskByte;
    }

    private static byte[] Tile(int color)
    {
        var tile = new byte[32];
        for (var plane = 0; plane < 4; plane++)
        {
            for (var row = 0; row < 8; row++)
            {
                tile[(plane * 8) + row] = ((color >> plane) & 1) != 0 ? (byte)0xFF : (byte)0x00;
            }
        }

        return tile;
    }

    /// <summary>Writes the data as literal runs in one RLE chunk (the data must stay well under 4 KB).</summary>
    private static string WritePic(byte[] header, params byte[][] tiles)
    {
        var data = header.Concat(tiles.SelectMany(t => t)).ToArray();
        var encoded = new System.Collections.Generic.List<byte>();
        for (var i = 0; i < data.Length; i += 127)
        {
            var n = Math.Min(127, data.Length - i);
            encoded.Add((byte)n);
            encoded.AddRange(data.Skip(i).Take(n));
        }

        encoded.Add(0);
        var path = Path.Combine(Path.GetTempPath(), $"sprite-{Guid.NewGuid():N}.pic");
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }
}
