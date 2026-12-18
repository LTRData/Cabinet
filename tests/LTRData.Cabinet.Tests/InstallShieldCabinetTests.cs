using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace LTRData.Cabinet.Tests;

public sealed class InstallShieldCabinetTests
{
    private const uint Version50 = 0x01000004;
    private const uint Version51 = 0x01005100;
    private const uint Version52 = 0x01005201;
    private const uint Version6 = 0x0100600C;
    private const uint Version12 = 0x020004B0;
    private const uint Version21 = 0x04000834;

    public static TheoryData<uint, bool> Layouts
    {
        get
        {
            var data = new TheoryData<uint, bool>();
            foreach (var version in new[] { Version50, Version51, Version52, Version6, Version12, Version21 })
            {
                data.Add(version, false);
                data.Add(version, true);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void OpenReadsFilesInAllLayouts(uint version, bool headerInVolume)
    {
        var large = CreateContents(100_000);
        var text = Encoding.ASCII.GetBytes("stored without compression");
        var builder = new InstallShieldSetBuilder(version)
        {
            HeaderInVolume = headerInVolume,
            Directories = ["", @"sub\dir"],
        };
        builder.Add("large.bin", large);
        builder.Add("stored.txt", text, compress: false).Directory = 1;

        using var cabinet = Open(builder.Build());

        Assert.Equal(version, cabinet.Version);
        Assert.Equal(["", @"sub\dir"], cabinet.Directories);
        var group = Assert.Single(cabinet.FileGroups);
        Assert.Equal(("Group", 0, 1), (group.Name, group.FirstFileIndex, group.LastFileIndex));

        Assert.Equal(["large.bin", @"sub\dir\stored.txt"], cabinet.Files.Select(file => file.FullName));
        Assert.All(cabinet.Files, file =>
        {
            Assert.True(file.IsValid);
            Assert.False(file.IsExternal);
            Assert.Equal(new DateTime(1999, 12, 15, 14, 30, 20), file.LastWriteTime);
            Assert.Equal(FileAttributes.Archive, file.Attributes);
        });

        Assert.Equal(large, ReadAll(cabinet.Files[0], 777));
        Assert.Equal(text, ReadAll(cabinet.Files[1], 5));
    }

    [Theory]
    [InlineData(Version50, 0)]
    [InlineData(Version51, 5)]
    [InlineData(Version6, 6)]
    [InlineData(0x01009500, 9)]
    [InlineData(Version12, 12)]
    [InlineData(Version21, 21)]
    public void MajorVersionIsDecoded(uint version, int expected)
    {
        var builder = new InstallShieldSetBuilder(version);
        builder.Add("a", [1]);
        using var cabinet = Open(builder.Build());
        Assert.Equal(expected, cabinet.MajorVersion);
    }

    [Theory]
    [InlineData(0x03000600u)]
    [InlineData(0x01003000u)]
    [InlineData(0x02000064u)]
    public void OpenRejectsUnknownVersions(uint version)
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("a", [1]);
        var files = builder.Build();
        BinaryPrimitives.WriteUInt32LittleEndian(files["data1.hdr"].AsSpan(4), version);
        Assert.Throws<CabinetFormatException>(() => Open(files));
    }

    [Fact]
    public void Version51RecordsDoNotContainHash()
    {
        // The records are 42 bytes. Bytes 42 to 57 belong to the next record and are not a hash.
        var builder = new InstallShieldSetBuilder(Version51);
        builder.Add("first", CreateContents(100));
        builder.Add("second", CreateContents(200));

        using var cabinet = Open(builder.Build());
        Assert.Equal(CreateContents(100), ReadAll(cabinet.Files[0]));
        Assert.Equal(CreateContents(200), ReadAll(cabinet.Files[1]));
    }

    [Theory]
    [InlineData(Version51, true)]
    [InlineData(Version51, false)]
    [InlineData(Version52, true)]
    [InlineData(Version6, true)]
    [InlineData(Version21, true)]
    public void FileOpenReadsFileSplitAcrossVolumes(uint version, bool setFlag)
    {
        var contents = CreateContents(150_000);
        var builder = new InstallShieldSetBuilder(version);
        builder.Add("before", [1, 2, 3]);
        var split = builder.Add("split", contents);
        builder.Add("after", [4, 5, 6]);

        // The first part ends inside a chunk size prefix.
        split.Parts = [1, 1000, split.Stored.Length - 1001];
        if (setFlag)
        {
            split.Flags |= InstallShieldFileFlags.Split;
        }

        using var cabinet = Open(builder.Build());
        Assert.Equal([1, 2, 3], ReadAll(cabinet.Files[0]));
        Assert.Equal(contents, ReadAll(cabinet.Files[1], 4096));
        Assert.Equal([4, 5, 6], ReadAll(cabinet.Files[2]));
    }

    [Fact]
    public void FileOpenRemovesObfuscation()
    {
        // Expected data was produced by unshield_deobfuscate() in unshield 6f14d7a7.
        var expected = Convert.FromBase64String(
            "tfYvcK73OHGz3B1WlNUeX5naA0SCu/xFh8ABKmip4iNtrucoZs8QSYvUFU6MzfY3cbL7PHqz9B1fmNkiYKHaG0WGvwA+h8hIivM0bavsNXaw8RpbmdITXJ7XGEF/wPk6hMX+P32m5yBiq+wlY6QNTojJElORygs0dq/wOXe48TJcndYXVZ7fGFqDxP07fAxNh8gxcrDpKnO17i9YltcQUZvcFVaUvf43ecIDPHq75CVfoOkqaKHiS43GB1COzwhJc7TtLmy19i9xmtsUUpPcHVeYwQJAwAFKjMUGb63uJ2iy8yxtq9QVTpDZGlOR0vs8drcAQX+4+SJknd4nZabfIIrLBEWDzA1GiLHyK2mq8zRur9gZV5DRGlyV1v+Exf4/icoDRILrLGWn8DFq");
        var builder = new InstallShieldSetBuilder(Version6);
        var entry = builder.Add("data", expected, compress: false);
        entry.Flags |= InstallShieldFileFlags.Obfuscated;
        entry.Stored = [.. Enumerable.Range(0, 300).Select(i => (byte)((i * 7) + 3))];

        using var cabinet = Open(builder.Build());
        Assert.Equal(expected, ReadAll(cabinet.Files[0], 50));
    }

    [Fact]
    public void FileOpenFollowsLinks()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        var original = builder.Add("original", CreateContents(500));
        AddLink(builder, original, 0);
        AddLink(builder, original, 1);

        using var cabinet = Open(builder.Build());
        Assert.False(cabinet.Files[2].IsExternal);
        Assert.Equal(CreateContents(500), ReadAll(cabinet.Files[2]));
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(1000u)]
    [InlineData(uint.MaxValue)]
    public void FileOpenRejectsInvalidLinks(uint link)
    {
        var builder = new InstallShieldSetBuilder(Version6);
        var original = builder.Add("original", CreateContents(500));
        AddLink(builder, original, link);
        AddLink(builder, original, 1);

        using var cabinet = Open(builder.Build());
        Assert.Throws<CabinetFormatException>(() => cabinet.Files[1].Open());
    }

    [Theory]
    [InlineData(Version52)]
    [InlineData(Version6)]
    public void ExternalAndInvalidEntriesCannotBeOpened(uint version)
    {
        var builder = new InstallShieldSetBuilder(version);
        builder.Add("external", [1, 2], compress: false).IsExternal = true;
        builder.Add("unused", []).Flags |= InstallShieldFileFlags.Invalid;

        using var cabinet = Open(builder.Build());
        Assert.True(cabinet.Files[0].IsExternal);
        Assert.Equal(2, cabinet.Files[0].Length);
        Assert.Throws<InvalidOperationException>(() => cabinet.Files[0].Open());
        Assert.False(cabinet.Files[1].IsValid);
        Assert.Throws<InvalidOperationException>(() => cabinet.Files[1].Open());
    }

    [Theory]
    [InlineData(Version52)]
    [InlineData(Version6)]
    public void ReadDetectsInvalidHash(uint version)
    {
        var builder = new InstallShieldSetBuilder(version);
        builder.Add("compressed", CreateContents(100)).Md5![0] ^= 1;
        builder.Add("stored", CreateContents(100), compress: false).Md5![0] ^= 1;

        using var cabinet = Open(builder.Build());
        Assert.All(cabinet.Files, file =>
        {
            using var stream = file.Open();
            var buffer = new byte[100];
            Assert.Throws<CabinetFormatException>(() => stream.Read(buffer, 0, buffer.Length));
            Assert.Throws<CabinetFormatException>(() => stream.Read(buffer, 0, buffer.Length));
        });
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void ReadDetectsWrongLength(int difference)
    {
        var builder = new InstallShieldSetBuilder(Version6);
        var entry = builder.Add("file", CreateContents(40_000));
        entry.Length += difference;
        entry.Md5 = null;

        using var cabinet = Open(builder.Build());
        Assert.Throws<CabinetFormatException>(() => ReadAll(cabinet.Files[0]));
    }

    [Fact]
    public void ReadRejectsUnusedStoredData()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        var entry = builder.Add("file", CreateContents(100));
        entry.Stored = [.. entry.Stored, 0];

        using var cabinet = Open(builder.Build());
        Assert.Throws<CabinetFormatException>(() => ReadAll(cabinet.Files[0]));
    }

    public static TheoryData<byte[]> InvalidChunks => new()
    {
        new byte[] { 0, 0 },                            // No data
        new byte[] { 5 },                               // Incomplete size
        new byte[] { 5, 0, 1, 2 },                      // Size beyond the stored data
        new byte[] { 2, 0, 0xFF, 0xFF },                // Invalid DEFLATE block type
        new byte[] { 5, 0, 1, 0, 0, 0xFF, 0xFF },       // Valid DEFLATE stream without output
        InstallShieldSetBuilder.Compress(new byte[65537], 65537),
    };

    [Theory]
    [MemberData(nameof(InvalidChunks))]
    public void ReadRejectsInvalidChunks(byte[] stored)
    {
        var builder = new InstallShieldSetBuilder(Version6);
        var entry = builder.Add("file", new byte[65537]);
        entry.Stored = stored;

        using var cabinet = Open(builder.Build());
        Assert.Throws<CabinetFormatException>(() => ReadAll(cabinet.Files[0]));
    }

    [Fact]
    public void ReadAcceptsLargestChunk()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", new byte[65536]).Stored = InstallShieldSetBuilder.Compress(new byte[65536], 65536);

        using var cabinet = Open(builder.Build());
        Assert.Equal(new byte[65536], ReadAll(cabinet.Files[0]));
    }

    [Fact]
    public void FileOpenReportsMissingVolume()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("available", [1, 2, 3]);
        var split = builder.Add("split", CreateContents(1000));
        split.Flags |= InstallShieldFileFlags.Split;
        split.Parts = [10, split.Stored.Length - 10];
        var files = builder.Build();
        files.Remove("data2.cab");

        using var cabinet = Open(files);
        Assert.Equal([1, 2, 3], ReadAll(cabinet.Files[0]));
        var exception = Assert.Throws<FileNotFoundException>(() => cabinet.Files[1].Open());
        Assert.Equal("data2.cab", exception.FileName);
    }

    [Theory]
    [InlineData(0x12, 0x7FFFFFFFL)]          // Data offset after the end of the volume
    [InlineData(0x12, 1L)]                   // Data offset in the common header
    [InlineData(0x0A, 0x7FFFFFFFFFFFFFFFL)]  // Stored size overflows when added to the offset
    public void FileOpenRejectsDataOutsideVolume(int field, long value)
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", [1, 2, 3]);
        var files = builder.Build();
        BinaryPrimitives.WriteInt64LittleEndian(files["data1.hdr"].AsSpan(builder.GetFileOffset(0) + field), value);

        using var cabinet = Open(files);
        Assert.Throws<CabinetFormatException>(() => cabinet.Files[0].Open());
    }

    [Theory]
    [InlineData(0x0C)] // Descriptor offset
    [InlineData(0x200 + 0x0C)] // File table offset
    [InlineData(0x200 + 0x1C)] // Directory count
    [InlineData(0x200 + 0x28)] // File count
    [InlineData(0x200 + 0x2C)] // File descriptor offset
    [InlineData(0x200 + 0x3E)] // File group list
    [InlineData(0x200 + 0x280 + 4)] // File group offset
    [InlineData(0x200 + 0x340)] // Directory name offset
    public void OpenRejectsHeaderFieldsOutOfBounds(int offset)
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", [1, 2, 3]);
        foreach (var value in new[] { 0x00010000u, 0x7FFFFFFFu, 0xFFFFFFFFu })
        {
            var files = builder.Build();
            BinaryPrimitives.WriteUInt32LittleEndian(files["data1.hdr"].AsSpan(offset), value);
            Assert.Throws<CabinetFormatException>(() => Open(files));
        }
    }

    [Theory]
    [InlineData(Version50)]
    [InlineData(Version52)]
    [InlineData(Version6)]
    [InlineData(Version21)]
    public void OpenRejectsTruncatedHeaderAtEveryLength(uint version)
    {
        var builder = new InstallShieldSetBuilder(version);
        builder.Add("file", [1, 2, 3]);
        var files = builder.Build();
        var header = files["data1.hdr"];

        for (var length = 0; length < header.Length; length++)
        {
            files["data1.hdr"] = header[..length];
            Assert.Throws<CabinetFormatException>(() => Open(files));
        }
    }

    [Fact]
    public void OpenRejectsCircularFileGroupList()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", [1]);
        var files = builder.Build();
        BinaryPrimitives.WriteUInt32LittleEndian(files["data1.hdr"].AsSpan(0x200 + 0x280 + 8), 0x280);
        Assert.Throws<CabinetFormatException>(() => Open(files));
    }

    [Fact]
    public void OpenRejectsInvalidDirectoryIndex()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", [1]).Directory = 1;
        Assert.Throws<CabinetFormatException>(() => Open(builder.Build()));
    }

    [Fact]
    public void OpenReportsMissingSet() =>
        Assert.Throws<FileNotFoundException>(() => InstallShieldCabinet.Open(_ => null));

    [Fact]
    public void DisposeClosesStreams()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", CreateContents(100_000));
        var files = builder.Build();
        var streams = new List<MemoryStream>();
        var cabinet = InstallShieldCabinet.Open(name =>
        {
            if (!files.TryGetValue(name, out var data))
            {
                return null;
            }

            streams.Add(new MemoryStream(data));
            return streams[^1];
        });

        using var stream = cabinet.Files[0].Open();
        Assert.NotEqual(-1, stream.ReadByte());
        cabinet.Dispose();

        Assert.Equal(2, streams.Count);
        Assert.All(streams, item => Assert.False(item.CanRead));
        Assert.Throws<ObjectDisposedException>(() => stream.CopyTo(Stream.Null));
        Assert.Throws<ObjectDisposedException>(() => cabinet.Files[0].Open());
    }

    [Fact]
    public void OpenPathFindsVolumesIgnoringCase()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        var split = builder.Add("split", CreateContents(1000));
        split.Flags |= InstallShieldFileFlags.Split;
        split.Parts = [10, split.Stored.Length - 10];

        var directory = Path.Combine(Path.GetTempPath(), "ltrcab-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var (name, data) in builder.Build())
            {
                File.WriteAllBytes(Path.Combine(directory, name.Replace("data", "_SYS").ToUpperInvariant()), data);
            }

            foreach (var name in new[] { "_SYS1.CAB", "_SYS1.HDR", "_SYS2.CAB" })
            {
                using var cabinet = InstallShieldCabinet.Open(Path.Combine(directory, name));
                Assert.Equal(CreateContents(1000), ReadAll(cabinet.Files[0]));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CabinetArchiveExplainsInstallShieldFormat()
    {
        var builder = new InstallShieldSetBuilder(Version6);
        builder.Add("file", [1]);
        using var stream = new MemoryStream(builder.Build()["data1.cab"]);
        var exception = Assert.Throws<CabinetFormatException>(() => CabinetArchive.Open(stream));
        Assert.Contains(nameof(InstallShieldCabinet), exception.Message);
    }

    private static void AddLink(InstallShieldSetBuilder builder, InstallShieldSetBuilder.Entry original, uint link) =>
        builder.Entries.Add(new InstallShieldSetBuilder.Entry
        {
            Name = "link",
            Length = original.Length,
            Stored = original.Stored,
            Md5 = original.Md5,
            PreviousLink = link,
        });

    private static InstallShieldCabinet Open(Dictionary<string, byte[]> files) =>
        InstallShieldCabinet.Open(name => files.TryGetValue(name, out var data) ? new MemoryStream(data) : null);

    private static byte[] CreateContents(int length)
    {
        var contents = new byte[length];
        new Random(length).NextBytes(contents);
        for (var i = 0; i < length; i++)
        {
            contents[i] &= 0x1F;
        }

        return contents;
    }

    private static byte[] ReadAll(InstallShieldFile file, int readSize = 81920)
    {
        using var stream = file.Open();
        using var output = new MemoryStream();
        var buffer = new byte[readSize];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
        {
            output.Write(buffer, 0, read);
        }

        Assert.Equal(file.Length, output.Length);
        return output.ToArray();
    }
}
