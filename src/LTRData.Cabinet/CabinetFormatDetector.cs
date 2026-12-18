using LTRData.Cabinet.Internal;

namespace LTRData.Cabinet;

/// <summary>Identifies cabinet formats by signature.</summary>
/// <remarks>
/// Only the signature is examined. A detected file can still be damaged or use features that are
/// not supported.
/// </remarks>
public static class CabinetFormatDetector
{
    /// <summary>Number of bytes at the start of a file that are needed to detect the format.</summary>
    public const int SignatureSize = 4;

    /// <summary>Detects the format from the first bytes of a file.</summary>
    /// <param name="start">
    /// At least <see cref="SignatureSize"/> bytes. Shorter data gives <see cref="CabinetFormat.Unknown"/>.
    /// </param>
    public static CabinetFormat Detect(ReadOnlySpan<byte> start)
    {
        if (start.Length < SignatureSize)
        {
            return CabinetFormat.Unknown;
        }

        var signature = (uint)(start[0] | (start[1] << 8) | (start[2] << 16) | (start[3] << 24));
        return signature switch
        {
            CabinetParser.Signature => CabinetFormat.Microsoft,
            InstallShieldParser.Signature => CabinetFormat.InstallShield,
            _ => CabinetFormat.Unknown,
        };
    }

    /// <summary>Detects the format of data at the current position of a stream.</summary>
    /// <param name="stream">A readable and seekable stream. The position is restored before returning.</param>
    /// <exception cref="ArgumentException">
    /// The stream is not readable and seekable. Use <see cref="Detect(ReadOnlySpan{byte})"/> with data
    /// that has already been read from such streams.
    /// </exception>
    public static CabinetFormat Detect(Stream stream)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("The stream must be readable and seekable.", nameof(stream));
        }

        var position = stream.Position;
        try
        {
            var start = new byte[SignatureSize];
            var count = 0;
            int read;
            while (count < start.Length && (read = stream.Read(start, count, start.Length - count)) != 0)
            {
                count += read;
            }

            return Detect(start.AsSpan(0, count));
        }
        finally
        {
            stream.Position = position;
        }
    }

    /// <summary>Detects the format of a file.</summary>
    /// <param name="path">Path to an existing file.</param>
    public static CabinetFormat Detect(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Detect(stream);
    }
}
