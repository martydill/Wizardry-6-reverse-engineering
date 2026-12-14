using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CharacterRosterEditor;

internal sealed class PcfileDocument
{
    public const int DefaultRecordSize = 0x01B0;
    public const int HeaderSize = 0x18;

    public ushort RecordSize { get; private set; }

    /// <summary>Slot count declared in the file header. Written back unchanged.</summary>
    public ushort SlotCount { get; private set; }

    public ushort FirstRecordOffset { get; private set; }

    public byte[] RawHeaderBytes { get; private set; } = Array.Empty<byte>();

    /// <summary>
    /// Every byte after the last complete record (including a partial record when the file is
    /// truncated). Written back verbatim so a save never drops data the editor does not understand.
    /// </summary>
    public byte[] TrailingBytes { get; private set; } = Array.Empty<byte>();

    /// <summary>True when the header declares more slots than the file holds complete records for.</summary>
    public bool IsTruncated => SlotCount > Records.Count;

    public List<CharacterRecord> Records { get; } = new List<CharacterRecord>();

    public static PcfileDocument Load(string path)
    {
        return FromBytes(File.ReadAllBytes(path));
    }

    public static PcfileDocument FromBytes(byte[] bytes)
    {
        if (bytes.Length < HeaderSize)
        {
            throw new InvalidDataException("File is too small to be a valid PCFILE.DBS.");
        }

        var doc = new PcfileDocument
        {
            RecordSize = BitConverter.ToUInt16(bytes, 0),
            SlotCount = BitConverter.ToUInt16(bytes, 2),
            FirstRecordOffset = BitConverter.ToUInt16(bytes, 4),
        };

        if (doc.RecordSize < CharacterRecord.RecordSize)
        {
            throw new InvalidDataException(
                $"Header record size 0x{doc.RecordSize:X} is smaller than a character record (0x{CharacterRecord.RecordSize:X}). This does not look like a PCFILE.DBS.");
        }

        if (doc.FirstRecordOffset < 6 || doc.FirstRecordOffset > bytes.Length)
        {
            throw new InvalidDataException($"First record offset 0x{doc.FirstRecordOffset:X} is invalid for a {bytes.Length}-byte file.");
        }

        doc.RawHeaderBytes = new byte[doc.FirstRecordOffset - 6];
        Buffer.BlockCopy(bytes, 6, doc.RawHeaderBytes, 0, doc.RawHeaderBytes.Length);

        var offset = (int)doc.FirstRecordOffset;
        for (var slot = 0; slot < doc.SlotCount; slot++)
        {
            if (offset + doc.RecordSize > bytes.Length)
            {
                break;
            }

            var rawRecord = new byte[doc.RecordSize];
            Buffer.BlockCopy(bytes, offset, rawRecord, 0, doc.RecordSize);
            doc.Records.Add(CharacterRecord.FromBytes(slot, rawRecord));
            offset += doc.RecordSize;
        }

        doc.TrailingBytes = new byte[bytes.Length - offset];
        Buffer.BlockCopy(bytes, offset, doc.TrailingBytes, 0, doc.TrailingBytes.Length);
        return doc;
    }

    public byte[] ToBytes()
    {
        var recordSize = RecordSize == 0 ? (ushort)DefaultRecordSize : RecordSize;
        var firstRecordOffset = FirstRecordOffset == 0 ? (ushort)HeaderSize : FirstRecordOffset;
        var slotCount = SlotCount == 0 ? (ushort)Records.Count : SlotCount;
        if (Records.Count > slotCount)
        {
            slotCount = (ushort)Records.Count;
        }

        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(recordSize);
            writer.Write(slotCount);
            writer.Write(firstRecordOffset);

            var headerPayloadLength = firstRecordOffset - 6;
            var header = RawHeaderBytes ?? Array.Empty<byte>();
            if (header.Length < headerPayloadLength)
            {
                header = header.Concat(new byte[headerPayloadLength - header.Length]).ToArray();
            }

            writer.Write(header, 0, headerPayloadLength);

            foreach (var record in Records)
            {
                var raw = record.ToBytes(recordSize);
                writer.Write(raw, 0, recordSize);
            }

            writer.Write(TrailingBytes ?? Array.Empty<byte>());
            writer.Flush();
            return stream.ToArray();
        }
    }

    /// <summary>
    /// Writes the document to a temporary file first and then swaps it into place, so a failed
    /// write never leaves a truncated roster. When <paramref name="backupPath"/> is given and the
    /// target exists, the previous file is kept there.
    /// </summary>
    public void Save(string path, string? backupPath = null)
    {
        var bytes = ToBytes();
        var fullPath = Path.GetFullPath(path);
        // Unique name so an existing file (for example PCFILE.DBS.tmp) is never overwritten.
        var tempPath = Path.Combine(
            Path.GetDirectoryName(fullPath) ?? string.Empty,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllBytes(tempPath, bytes);
            if (File.Exists(fullPath))
            {
                File.Replace(tempPath, fullPath, backupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        if (RecordSize == 0)
        {
            RecordSize = DefaultRecordSize;
        }

        if (FirstRecordOffset == 0)
        {
            FirstRecordOffset = HeaderSize;
        }

        if (SlotCount < Records.Count)
        {
            SlotCount = (ushort)Records.Count;
        }
    }
}
