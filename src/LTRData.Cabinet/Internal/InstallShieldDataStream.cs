namespace LTRData.Cabinet.Internal;

/// <summary>Reads the stored data of one file across volumes and removes obfuscation.</summary>
internal sealed class InstallShieldDataStream(InstallShieldVolumeSet volumes,
    List<InstallShieldSegment> segments, bool isObfuscated)
{
    private int segmentIndex;
    private long segmentPosition;
    private int obfuscationPosition;

    /// <summary>Number of bytes that have not been read.</summary>
    internal long Remaining { get; private set; } = segments.Sum(segment => segment.Length);

    internal void ReadExactly(byte[] buffer, int offset, int count)
    {
        if (count > Remaining)
        {
            throw new CabinetFormatException("The stored file data ended unexpectedly.");
        }

        while (count > 0)
        {
            var segment = segments[segmentIndex];
            var read = (int)Math.Min(count, segment.Length - segmentPosition);
            volumes.ReadExactly(segment.Stream, segment.Offset + segmentPosition, buffer, offset, read);

            if (isObfuscated)
            {
                RemoveObfuscation(buffer, offset, read);
            }

            offset += read;
            count -= read;
            Remaining -= read;
            segmentPosition += read;
            if (segmentPosition == segment.Length)
            {
                segmentIndex++;
                segmentPosition = 0;
            }
        }
    }

    private void RemoveObfuscation(byte[] buffer, int offset, int count)
    {
        const int Period = 0x47;

        for (var i = offset; i < offset + count; i++)
        {
            var value = buffer[i] ^ 0xD5;
            buffer[i] = (byte)(((value >> 2) | (value << 6)) - obfuscationPosition);
            obfuscationPosition = (obfuscationPosition + 1) % Period;
        }
    }
}
