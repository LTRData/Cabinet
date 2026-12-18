using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace LTRData.Cabinet.Tests;

/// <summary>Creates small InstallShield cabinet sets. The layout is described in docs/InstallShield-format.md.</summary>
internal sealed class InstallShieldSetBuilder(uint version)
{
    private const int DescriptorOffset = 0x200;
    private const int GroupNodeOffset = 0x280;
    private const int GroupOffset = 0x290;
    private const int GroupNameOffset = 0x2F0;
    private const int FileTableOffset = 0x340;

    internal sealed class Entry
    {
        internal string Name { get; set; } = "file.txt";
        internal ushort Directory { get; set; }
        internal InstallShieldFileFlags Flags { get; set; } = InstallShieldFileFlags.Compressed;
        internal byte[] Stored { get; set; } = [];
        internal long Length { get; set; }
        internal byte[]? Md5 { get; set; }
        internal uint? PreviousLink { get; set; }
        internal bool IsExternal { get; set; }

        /// <summary>Number of stored bytes in each volume, for files that are split.</summary>
        internal int[]? Parts { get; set; }

        internal long Offset { get; set; }
        internal int Volume { get; set; } = 1;
    }

    private sealed class Volume
    {
        internal MemoryStream Data { get; } = new();
        internal int First { get; set; } = -1;
        internal int Last { get; set; } = -1;
        internal (long Offset, long Expanded, long Stored) FirstPart { get; set; }
        internal (long Offset, long Expanded, long Stored) LastPart { get; set; }
    }

    internal string[] Directories { get; set; } = [""];
    internal List<Entry> Entries { get; } = [];
    internal bool HeaderInVolume { get; set; }

    private bool IsLegacy => ((version >> 24) == 1) && (((version >> 12) & 15) <= 5);
    private bool IsUnicode => ((version >> 24) == 4) && ((version & 0xFFFF) >= 1700);
    private bool HasMd5 => !IsLegacy || ((version & 0xFFFF) >= 0x5200);

    internal static byte[] Compress(byte[] data, int chunkSize = 32768)
    {
        using var result = new MemoryStream();
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            using var chunk = new MemoryStream();
            using (var deflate = new DeflateStream(chunk, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(data, offset, Math.Min(chunkSize, data.Length - offset));
            }

            var size = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(size, checked((ushort)chunk.Length));
            result.Write(size);
            result.Write(chunk.ToArray());
        }

        return result.ToArray();
    }

    internal Entry Add(string name, byte[] contents, bool compress = true)
    {
        var entry = new Entry
        {
            Name = name,
            Flags = compress ? InstallShieldFileFlags.Compressed : InstallShieldFileFlags.None,
            Stored = compress ? Compress(contents) : contents,
            Length = contents.Length,
            Md5 = MD5.HashData(contents),
        };

        Entries.Add(entry);
        return entry;
    }

    internal Dictionary<string, byte[]> Build()
    {
        var metadata = CreateMetadata();
        var volumes = new List<Volume> { new() };
        volumes[0].Data.Write(new byte[HeaderInVolume ? DescriptorOffset + metadata.Length : DescriptorOffset]);

        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            if (entry.IsExternal || entry.PreviousLink is not null)
            {
                volumes[^1].Last = i;
                continue;
            }

            entry.Volume = volumes.Count;
            entry.Offset = volumes[^1].Data.Length;
            var written = 0;
            var parts = entry.Parts ?? [entry.Stored.Length];
            for (var part = 0; part < parts.Length; part++)
            {
                if (part > 0)
                {
                    volumes.Add(new Volume());
                    volumes[^1].Data.Write(new byte[DescriptorOffset]);
                }

                var volume = volumes[^1];
                var range = (volume.Data.Length, entry.Length, (long)parts[part]);
                if (volume.First < 0)
                {
                    volume.First = i;
                    volume.FirstPart = range;
                }

                volume.Last = i;
                volume.LastPart = entry.Parts is not null && part < parts.Length - 1 ? range : default;
                volume.Data.Write(entry.Stored, written, parts[part]);
                written += parts[part];
            }
        }

        metadata = CreateMetadata();
        var files = new Dictionary<string, byte[]>();
        for (var i = 0; i < volumes.Count; i++)
        {
            var data = volumes[i].Data.ToArray();
            WriteVolumeHeader(data, volumes[i], HeaderInVolume && i == 0 ? metadata.Length : 0);
            if (HeaderInVolume && i == 0)
            {
                metadata.CopyTo(data, DescriptorOffset);
            }

            files.Add($"data{i + 1}.cab", data);
        }

        if (!HeaderInVolume)
        {
            var header = new byte[DescriptorOffset + metadata.Length];
            WriteCommonHeader(header, metadata.Length);
            metadata.CopyTo(header, DescriptorOffset);
            files.Add("data1.hdr", header);
        }

        return files;
    }

    /// <summary>Offset in the header file of a file descriptor.</summary>
    internal int GetFileOffset(int index)
    {
        var start = DescriptorOffset + FileTableOffset + (Directories.Length * 4);
        return IsLegacy
            ? start + (Entries.Count * 4) + (index * (HasMd5 ? 58 : 42))
            : start + (index * 0x57);
    }

    private void WriteCommonHeader(byte[] data, int metadataSize)
    {
        U32(data, 0, 0x28635349);
        U32(data, 4, version);
        U32(data, 8, 0);
        U32(data, 12, DescriptorOffset);
        U32(data, 16, (uint)metadataSize);
    }

    private void WriteVolumeHeader(byte[] data, Volume volume, int metadataSize)
    {
        WriteCommonHeader(data, metadataSize);
        var offset = 20;
        void Write(long value)
        {
            U32(data, offset, (uint)value);
            offset += 4;
            if (!IsLegacy)
            {
                U32(data, offset, (uint)(value >> 32));
                offset += 4;
            }
        }

        Write(DescriptorOffset + metadataSize);
        if (IsLegacy)
        {
            offset += 4;
        }

        U32(data, offset, (uint)Math.Max(volume.First, 0));
        U32(data, offset + 4, (uint)Math.Max(volume.Last, 0));
        offset += 8;
        foreach (var part in new[] { volume.FirstPart, volume.LastPart })
        {
            Write(part.Offset);
            Write(part.Expanded);
            Write(part.Stored);
        }
    }

    private byte[] CreateMetadata()
    {
        var recordSize = IsLegacy ? (HasMd5 ? 58 : 42) : 0x57;
        var indexSize = (Directories.Length + (IsLegacy ? Entries.Count : 0)) * 4;
        var stringsOffset = indexSize + (Entries.Count * recordSize);
        var encoding = IsUnicode ? Encoding.Unicode : Encoding.ASCII;

        using var strings = new MemoryStream();
        uint AddString(string value)
        {
            var result = (uint)(stringsOffset + strings.Length);
            strings.Write(encoding.GetBytes(value + "\0"));
            return result;
        }

        var directoryNames = Array.ConvertAll(Directories, AddString);
        var fileNames = Entries.ConvertAll(entry => AddString(entry.Name));
        var data = new byte[FileTableOffset + stringsOffset + strings.Length];
        strings.ToArray().CopyTo(data, FileTableOffset + stringsOffset);

        U32(data, 0x0C, FileTableOffset);
        U32(data, 0x1C, (uint)Directories.Length);
        U32(data, 0x28, (uint)Entries.Count);
        U32(data, 0x2C, (uint)indexSize);
        U32(data, 0x3E + (5 * 4), GroupNodeOffset);

        U32(data, GroupNodeOffset, GroupNameOffset);
        U32(data, GroupNodeOffset + 4, GroupOffset);
        U32(data, GroupOffset, GroupNameOffset);
        var range = GroupOffset + (IsLegacy ? 0x4C : 0x16);
        U32(data, range, 0);
        U32(data, range + 4, (uint)(Entries.Count - 1));
        encoding.GetBytes("Group\0").CopyTo(data, GroupNameOffset);

        for (var i = 0; i < Directories.Length; i++)
        {
            U32(data, FileTableOffset + (i * 4), directoryNames[i]);
        }

        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            var record = data.AsSpan(FileTableOffset + indexSize + (i * recordSize), recordSize);
            var dataOffset = entry.IsExternal ? 0 : entry.Offset;
            if (IsLegacy)
            {
                U32(data, FileTableOffset + ((Directories.Length + i) * 4), (uint)(indexSize + (i * recordSize)));
                BinaryPrimitives.WriteUInt32LittleEndian(record, fileNames[i]);
                BinaryPrimitives.WriteUInt16LittleEndian(record[4..], entry.Directory);
                BinaryPrimitives.WriteUInt16LittleEndian(record[8..], (ushort)entry.Flags);
                BinaryPrimitives.WriteUInt32LittleEndian(record[10..], (uint)entry.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(record[14..], (uint)entry.Stored.Length);
                WriteAttributes(record[18..]);
                BinaryPrimitives.WriteUInt32LittleEndian(record[38..], (uint)dataOffset);
                if (HasMd5)
                {
                    entry.Md5?.CopyTo(record[42..]);
                }
            }
            else
            {
                BinaryPrimitives.WriteUInt16LittleEndian(record, (ushort)entry.Flags);
                BinaryPrimitives.WriteInt64LittleEndian(record[2..], entry.Length);
                BinaryPrimitives.WriteInt64LittleEndian(record[10..], entry.Stored.Length);
                BinaryPrimitives.WriteInt64LittleEndian(record[18..], dataOffset);
                entry.Md5?.CopyTo(record[26..]);
                BinaryPrimitives.WriteUInt32LittleEndian(record[58..], fileNames[i]);
                BinaryPrimitives.WriteUInt16LittleEndian(record[62..], entry.Directory);
                WriteAttributes(record[64..]);
                BinaryPrimitives.WriteUInt32LittleEndian(record[76..], entry.PreviousLink ?? 0);
                record[84] = (byte)(entry.PreviousLink is null ? 0 : 1);
                BinaryPrimitives.WriteUInt16LittleEndian(record[85..], (ushort)entry.Volume);
            }
        }

        return data;
    }

    private static void WriteAttributes(Span<byte> target)
    {
        // Archive attribute, 1999-12-15 14:30:20.
        BinaryPrimitives.WriteUInt32LittleEndian(target, 0x20);
        BinaryPrimitives.WriteUInt16LittleEndian(target[4..], (19 << 9) | (12 << 5) | 15);
        BinaryPrimitives.WriteUInt16LittleEndian(target[6..], (14 << 11) | (30 << 5) | 10);
    }

    private static void U32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
}
