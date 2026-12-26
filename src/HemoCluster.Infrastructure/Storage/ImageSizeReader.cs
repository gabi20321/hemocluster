using System.Buffers.Binary;

namespace HemoCluster.Infrastructure.Storage;

internal sealed record ImageSize(int Width, int Height);

// reads only the header, so listing cells never decodes the whole image
internal static class ImageSizeReader
{
    private const int OrientationTag = 0x0112;

    /// <summary>Returns null when the content is not a readable png or jpeg.</summary>
    public static async Task<ImageSize?> ReadAsync(Stream content, CancellationToken cancellationToken)
    {
        try
        {
            var start = await ReadBytesAsync(content, 2, cancellationToken);
            return start switch
            {
                [0x89, 0x50] => await ReadPngAsync(content, cancellationToken),
                [0xFF, 0xD8] => await ReadJpegAsync(content, cancellationToken),
                _ => null
            };
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    private static async Task<ImageSize> ReadPngAsync(Stream content, CancellationToken cancellationToken)
    {
        // the ihdr chunk always comes first: rest of signature (6), length (4), type (4), width, height
        var header = await ReadBytesAsync(content, 22, cancellationToken);
        return new ImageSize(
            BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(14)),
            BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(18)));
    }

    private static async Task<ImageSize?> ReadJpegAsync(Stream content, CancellationToken cancellationToken)
    {
        var isSideways = false;
        while (true)
        {
            var header = await ReadBytesAsync(content, 4, cancellationToken);
            var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)) - 2;
            // pixel data starts at 0xda, so a size header can no longer follow
            if (header[0] != 0xFF || header[1] == 0xDA || length < 0)
            {
                return null;
            }

            var segment = await ReadBytesAsync(content, length, cancellationToken);
            if (header[1] == 0xE1 && segment.AsSpan().StartsWith("Exif\0\0"u8))
            {
                isSideways = ReadOrientation(segment.AsSpan(6)) >= 5;
            }
            else if (header[1] is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC) && length >= 5)
            {
                var height = BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(1));
                var width = BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(3));
                // the worker and browsers both rotate by exif, so boxes refer to the rotated image
                return isSideways ? new ImageSize(height, width) : new ImageSize(width, height);
            }
        }
    }

    private static int ReadOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return 1;
        }

        var littleEndian = tiff[0] == 'I';
        var directory = littleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..])
            : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (directory > tiff.Length - 2)
        {
            return 1;
        }

        var entries = tiff[(int)directory..];
        var count = ReadUInt16(entries, littleEndian);
        for (var offset = 2; count > 0 && offset + 12 <= entries.Length; offset += 12, count--)
        {
            if (ReadUInt16(entries[offset..], littleEndian) == OrientationTag)
            {
                return ReadUInt16(entries[(offset + 8)..], littleEndian);
            }
        }

        return 1;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static async Task<byte[]> ReadBytesAsync(Stream content, int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        await content.ReadExactlyAsync(buffer, cancellationToken);
        return buffer;
    }
}
