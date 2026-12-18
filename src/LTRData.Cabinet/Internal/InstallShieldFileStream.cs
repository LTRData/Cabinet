using System.IO.Compression;
using System.Security.Cryptography;

namespace LTRData.Cabinet.Internal;

/// <summary>Sequentially decodes one file and verifies its length and hash.</summary>
internal sealed class InstallShieldFileStream : Stream
{
    private const int MaximumChunkOutput = 65536;

    private readonly InstallShieldDataStream data;
    private readonly long length;
    private readonly bool isCompressed;
    private readonly byte[]? expectedHash;
    private readonly IncrementalHash? hash;

    private byte[] input = [];
    private byte[] output = [];
    private int outputOffset;
    private int outputCount;
    private long decoded;
    private long position;
    private bool disposed;

    internal InstallShieldFileStream(InstallShieldDataStream data, long length, bool isCompressed, byte[]? expectedHash)
    {
        this.data = data;
        this.length = length;
        this.isCompressed = isCompressed;

        if (expectedHash is not null && length > 0)
        {
            this.expectedHash = expectedHash;
            hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        }
    }

    public override bool CanRead => !disposed;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => length;

    public override long Position
    {
        get => position;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateReadArguments(buffer, offset, count);
        if (disposed)
        {
            throw new ObjectDisposedException(nameof(InstallShieldFileStream));
        }

        if (count == 0 || position == length)
        {
            return 0;
        }

        int read;
        if (isCompressed)
        {
            if (outputOffset == outputCount)
            {
                DecodeChunk();
            }

            read = Math.Min(count, outputCount - outputOffset);
            Buffer.BlockCopy(output, outputOffset, buffer, offset, read);
            outputOffset += read;
        }
        else
        {
            read = (int)Math.Min(count, length - position);
            data.ReadExactly(buffer, offset, read);
            CompleteDecoded(buffer, offset, read);
        }

        position += read;
        return read;
    }

    public override int ReadByte()
    {
        var buffer = new byte[1];
        return Read(buffer, 0, 1) == 0 ? -1 : buffer[0];
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) =>
        throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!disposed && disposing)
        {
            hash?.Dispose();
        }

        disposed = true;
        base.Dispose(disposing);
    }

    /// <summary>Decodes a chunk: a 16-bit size followed by an independent, complete DEFLATE stream.</summary>
    private void DecodeChunk()
    {
        outputOffset = 0;
        outputCount = 0;

        var prefix = new byte[sizeof(ushort)];
        data.ReadExactly(prefix, 0, prefix.Length);
        var inputSize = prefix[0] | (prefix[1] << 8);
        if (inputSize == 0 || inputSize > data.Remaining)
        {
            throw InvalidChunk();
        }

        if (input.Length < inputSize)
        {
            input = new byte[inputSize];
        }

        if (output.Length == 0)
        {
            output = new byte[MaximumChunkOutput];
        }

        data.ReadExactly(input, 0, inputSize);

        var count = 0;
        try
        {
            using var inflater = new DeflateStream(
                new MemoryStream(input, 0, inputSize, writable: false), CompressionMode.Decompress);

            int read;
            while ((read = inflater.Read(output, count, output.Length - count)) != 0)
            {
                count += read;
                if (count == output.Length)
                {
                    if (inflater.ReadByte() != -1)
                    {
                        throw InvalidChunk();
                    }

                    break;
                }
            }
        }
        catch (InvalidDataException exception)
        {
            throw InvalidChunk(exception);
        }

        if (count == 0)
        {
            throw InvalidChunk();
        }

        if (count > length - decoded)
        {
            throw new CabinetFormatException("The file expanded beyond its declared size.");
        }

        CompleteDecoded(output, 0, count);
        outputCount = count;
    }

    /// <summary>Verifies the hash when the last data is decoded, before that data is returned.</summary>
    private void CompleteDecoded(byte[] buffer, int offset, int count)
    {
        hash?.AppendData(buffer, offset, count);
        decoded += count;
        if (decoded < length)
        {
            return;
        }

        if (data.Remaining != 0)
        {
            throw new CabinetFormatException("The stored file data continues after the declared file size.");
        }

        if (hash is not null && !hash.GetHashAndReset().AsSpan().SequenceEqual(expectedHash))
        {
            throw new CabinetFormatException("The MD5 hash of the file is invalid.");
        }
    }

    private static CabinetFormatException InvalidChunk(Exception? innerException = null)
    {
        const string Message = "The file contains an invalid compressed chunk. The data is damaged or uses an "
            + "early InstallShield 5 variant without chunk sizes, which is not supported.";

        return innerException is null
            ? new CabinetFormatException(Message)
            : new CabinetFormatException(Message, innerException);
    }

    private static void ValidateReadArguments(byte[] buffer, int offset, int count)
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(buffer);
#else
        if (buffer is null)
        {
            throw new ArgumentNullException(nameof(buffer));
        }
#endif

        if (offset < 0 || count < 0 || buffer.Length - offset < count)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
    }
}
