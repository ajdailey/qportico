using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using QPortico.Core.Terminal;

namespace QPortico.Core.IO;

/// <summary>
/// Writes a picture of a terminal as a PNG file (W3C, third edition): 8 bits each of red, green, blue and
/// alpha, one pixel for one, and no metadata.
/// </summary>
public static class PngWriter
{
    /// <summary>The compressed bytes after which a chunk is written.</summary>
    private const int _chunk = 64 * 1024;

    /// <summary>Writes the file row by row. For a worker: it copies all pixels first, up to 64 MB.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="target">Takes the file; it stays open.</param>
    /// <param name="stop">Looked at before each row.</param>
    /// <exception cref="OperationCanceledException">The caller canceled; the file is not complete.</exception>
    public static void Write(TerminalPicture picture, Stream target, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var pixels = new uint[checked(picture.Width * picture.Height)];
        picture.CopyTo(pixels);
        target.Write([
            0x89,
            (byte)'P',
            (byte)'N',
            (byte)'G',
            (byte)'\r',
            (byte)'\n',
            0x1A,
            (byte)'\n',
        ]);
        WriteHeader(picture, target);
        using var data = new MemoryStream(2 * _chunk);
        using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true))
        {
            // The first byte names the filter. None suits pictures of few colors, which these are.
            var row = new byte[1 + (picture.Width * sizeof(uint))];
            for (var y = 0; y < picture.Height; y++)
            {
                stop.ThrowIfCancellationRequested();
                Fill(row.AsSpan(1), pixels.AsSpan(y * picture.Width, picture.Width));
                zlib.Write(row);
                if (data.Length >= _chunk)
                {
                    WriteData(data, target);
                }
            }
        }
        WriteData(data, target);
        WriteChunk(target, "IEND"u8, []);
    }

    /// <summary>
    /// 0xAARRGGBB becomes the bytes R, G, B, A. A pixel of a <see cref="TerminalPicture"/> is opaque or 0, so
    /// its color is the same with and without the alpha multiplied in.
    /// </summary>
    private static void Fill(Span<byte> row, ReadOnlySpan<uint> pixels)
    {
        for (var x = 0; x < pixels.Length; x++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(
                row[(x * sizeof(uint))..],
                BitOperations.RotateLeft(pixels[x], 8)
            );
        }
    }

    private static void WriteHeader(TerminalPicture picture, Stream target)
    {
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, picture.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], picture.Height);
        // Bits, color type, compression, filter method, no interlace.
        ((ReadOnlySpan<byte>)[8, 6, 0, 0, 0]).CopyTo(header[8..]);
        WriteChunk(target, "IHDR"u8, header);
    }

    private static void WriteData(MemoryStream data, Stream target)
    {
        WriteChunk(target, "IDAT"u8, data.GetBuffer().AsSpan(0, (int)data.Length));
        data.SetLength(0);
    }

    private static void WriteChunk(Stream target, ReadOnlySpan<byte> type, ReadOnlySpan<byte> body)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, body.Length);
        target.Write(number);
        target.Write(type);
        target.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32.Of(type, body));
        target.Write(number);
    }
}
