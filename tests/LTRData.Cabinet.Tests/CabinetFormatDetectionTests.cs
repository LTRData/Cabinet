using System.Runtime.ExceptionServices;
using System.Text;
using Xunit;

namespace LTRData.Cabinet.Tests;

public sealed class CabinetFormatDetectionTests
{
    private static readonly byte[] microsoft = CreateMicrosoftCabinet();

    [Theory]
    [InlineData("MSCF", CabinetFormat.Microsoft)]
    [InlineData("MSCFxyz", CabinetFormat.Microsoft)]
    [InlineData("ISc(", CabinetFormat.InstallShield)]
    [InlineData("ISc", CabinetFormat.Unknown)]
    [InlineData("", CabinetFormat.Unknown)]
    [InlineData("PK\u0003\u0004", CabinetFormat.Unknown)]
    public void DetectExaminesSignature(string start, CabinetFormat expected)
    {
        var data = Encoding.ASCII.GetBytes(start);
        Assert.Equal(expected, CabinetFormatDetector.Detect(data.AsSpan()));

        using var stream = new MemoryStream([9, 9, .. data]) { Position = 2 };
        Assert.Equal(expected, CabinetFormatDetector.Detect(stream));
        Assert.Equal(2, stream.Position);

        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, data);
            Assert.Equal(expected, CabinetFormatDetector.Detect(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DetectRejectsForwardOnlyStream() =>
        Assert.Throws<ArgumentException>(() => CabinetFormatDetector.Detect(new ForwardOnlyStream(microsoft)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryOpenOpensMicrosoftCabinet(bool forwardOnly)
    {
        Stream Create() => forwardOnly ? new ForwardOnlyStream(microsoft) : new MemoryStream(microsoft);

        Assert.True(CabinetArchive.TryOpen(Create(), out var archive));
        using (archive)
        {
            Assert.Equal((uint)microsoft.Length, archive.CabinetSize);
        }

        using var second = await CabinetArchive.TryOpenAsync(
            Create(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryOpenReturnsFalseForOtherDataWithoutExceptions(bool forwardOnly)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        foreach (var data in new[] { [], new byte[3], new byte[100], CreateInstallShieldSet()["data1.cab"] })
        {
            Stream stream = forwardOnly ? new ForwardOnlyStream(data) : new MemoryStream(data);
            AssertNoExceptions(() =>
            {
                Assert.False(CabinetArchive.TryOpen(stream, out var archive));
                Assert.Null(archive);
                Assert.Null(CabinetArchive.TryOpenAsync(stream, cancellationToken: cancellationToken).Result);
            });

            Assert.True(stream.CanRead);
            if (!forwardOnly)
            {
                Assert.Equal(0, stream.Position);
            }
        }
    }

    [Fact]
    public async Task TryOpenReturnsFalseForDamagedMicrosoftCabinet()
    {
        using var stream = new MemoryStream(microsoft[..20]);
        Assert.False(CabinetArchive.TryOpen(stream, out _));
        Assert.Equal(0, stream.Position);
        Assert.Null(await CabinetArchive.TryOpenAsync(
            stream, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position);
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void TryOpenDeletesTemporaryFile()
    {
        var directory = Directory.CreateTempSubdirectory("ltrcab-test-");
        try
        {
            var options = new CabinetOptions { MemoryBufferThreshold = 0, TemporaryDirectory = directory.FullName };
            Assert.False(CabinetArchive.TryOpen(new ForwardOnlyStream(new byte[100]), out _, options));
            Assert.Empty(directory.GetFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void TryOpenPropagatesReadErrors()
    {
        Assert.Throws<IOException>(() => CabinetArchive.TryOpen(new ForwardOnlyStream(null), out _));
        Assert.Throws<IOException>(() => InstallShieldCabinet.TryOpen(_ => throw new IOException(), out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryOpenOpensInstallShieldSet(bool headerInVolume)
    {
        var files = CreateInstallShieldSet(headerInVolume);
        Assert.True(InstallShieldCabinet.TryOpen(
            name => files.TryGetValue(name, out var data) ? new MemoryStream(data) : null, out var cabinet));

        using (cabinet)
        {
            using var stream = Assert.Single(cabinet.Files).Open();
            Assert.Equal(42, stream.ReadByte());
        }
    }

    [Theory]
    [InlineData("data1.cab")]
    [InlineData("data1.hdr")]
    public void TryOpenReturnsFalseForOtherFilesWithoutExceptions(string name)
    {
        foreach (var data in new[] { null, [], new byte[100], microsoft })
        {
            var stream = data is null ? null : new MemoryStream(data);
            AssertNoExceptions(() =>
            {
                Assert.False(InstallShieldCabinet.TryOpen(
                    requested => requested == name ? stream : null, out var cabinet));
                Assert.Null(cabinet);
            });
            Assert.False(stream?.CanRead ?? false);
        }
    }

    [Theory]
    [InlineData("data1.cab", 30)]
    [InlineData("data1.hdr", 30)]
    public void TryOpenReturnsFalseForDamagedInstallShieldSet(string name, int length)
    {
        var data = CreateInstallShieldSet(name == "data1.cab")[name][..length];
        var stream = new MemoryStream(data);
        Assert.False(InstallShieldCabinet.TryOpen(requested => requested == name ? stream : null, out _));
        Assert.False(stream.CanRead);
    }

    [Fact]
    public void TryOpenPathReturnsFalseForMissingOrOtherFile()
    {
        var directory = Directory.CreateTempSubdirectory("ltrcab-test-");
        try
        {
            var path = Path.Combine(directory.FullName, "data1.cab");
            AssertNoExceptions(() => Assert.False(InstallShieldCabinet.TryOpen(path, out _)));
            File.WriteAllBytes(path, microsoft);
            AssertNoExceptions(() => Assert.False(InstallShieldCabinet.TryOpen(path, out _)));
            File.WriteAllBytes(path, CreateInstallShieldSet(headerInVolume: true)["data1.cab"]);
            Assert.True(InstallShieldCabinet.TryOpen(path, out var cabinet));
            cabinet.Dispose();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Verifies that no exceptions are thrown, including those that are caught internally.</summary>
    private static void AssertNoExceptions(Action action)
    {
        var thread = Environment.CurrentManagedThreadId;
        var exceptions = new List<Exception>();
        void Handler(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (Environment.CurrentManagedThreadId == thread)
            {
                exceptions.Add(e.Exception);
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += Handler;
        try
        {
            action();
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Handler;
        }

        Assert.Empty(exceptions);
    }

    private static Dictionary<string, byte[]> CreateInstallShieldSet(bool headerInVolume = false)
    {
        var builder = new InstallShieldSetBuilder(0x0100600C) { HeaderInVolume = headerInVolume };
        builder.Add("file", [42]);
        return builder.Build();
    }

    private static byte[] CreateMicrosoftCabinet()
    {
        var data = new byte[36];
        "MSCF"u8.CopyTo(data);
        data[8] = (byte)data.Length;
        data[16] = (byte)data.Length;
        data[24] = 3;
        data[25] = 1;
        return data;
    }

    /// <summary>A stream that cannot seek and fails to read if created without data.</summary>
    private sealed class ForwardOnlyStream(byte[]? data) : MemoryStream(data ?? [])
    {
        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count) =>
            data is null ? throw new IOException() : base.Read(buffer, offset, count);
    }
}
