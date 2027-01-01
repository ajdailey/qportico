using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Terminal;

namespace QPortico.Core.Tests.IO;

/// <summary>Reads the files with a small reader of its own, which knows only what the writer may use.</summary>
public sealed class PngWriterTests
{
    private static readonly byte[] _signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Theory]
    [InlineData("", 0u)]
    [InlineData("a", 0xE8B7BE43)]
    [InlineData("123456789", 0xCBF43926)]
    [InlineData("IEND", 0xAE426082)]
    [InlineData("The quick brown fox jumps over the lazy dog", 0x414FA339)]
    public void The_checksum_matches_its_known_answers(string text, uint expected)
    {
        var bytes = Encoding.ASCII.GetBytes(text);

        Assert.Equal(expected, Crc32.Of(bytes, []));
        Assert.Equal(
            expected,
            Crc32.Of(bytes.AsSpan(..(text.Length / 2)), bytes.AsSpan(text.Length / 2))
        );
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4096, 1)]
    [InlineData(1, 4096)]
    [InlineData(3, 2)]
    [InlineData(1000, 700)]
    public void Every_pixel_comes_back_with_its_transparency(int width, int height)
    {
        var picture = new Picture(width, height, Noise);

        var (chunks, pixels) = Read(Written(picture));

        Assert.Equal(picture.Pixels(), pixels);
        Assert.Equal("IHDR", chunks[0]);
        Assert.Equal("IEND", chunks[^1]);
        // No text, time or other metadata.
        Assert.All(chunks.Skip(1).SkipLast(1), type => Assert.Equal("IDAT", type));
    }

    /// <summary>One picture of noise has several chunks, so the data must go on from one to the next.</summary>
    [Fact]
    public void A_large_picture_is_written_in_parts()
    {
        using var target = new CountingStream();

        PngWriter.Write(
            new Picture(1000, 700, Noise),
            target,
            TestContext.Current.CancellationToken
        );

        Assert.InRange(target.Writes, 10, 10_000);
        Assert.InRange(target.Largest, 1, 200_000);
    }

    [Fact]
    public void A_pixel_that_is_not_painted_is_transparent_and_an_opaque_one_keeps_its_color()
    {
        var picture = new Picture(2, 1, (x, _) => x == 0 ? 0 : 0xFF102030);

        Assert.Equal([0u, 0xFF102030], Read(Written(picture)).Pixels);
    }

    [Fact]
    public void A_cancel_stops_between_two_rows()
    {
        using var stop = new CancellationTokenSource();
        using var target = new CountingStream { Written = stop.Cancel };

        Assert.Throws<OperationCanceledException>(() =>
            PngWriter.Write(new Picture(1000, 700, Noise), target, stop.Token)
        );

        Assert.Equal(1, target.Writes);
    }

    private static uint Noise(int x, int y)
    {
        var mixed = unchecked(((uint)x * 2654435761) ^ ((uint)y * 2246822519) ^ 0x9E3779B9);
        mixed = unchecked((mixed ^ (mixed >> 15)) * 2246822519);
        return mixed % 5 == 0 ? 0 : 0xFF000000 | (mixed >> 8);
    }

    private static byte[] Written(TerminalPicture picture)
    {
        using var stream = new MemoryStream();
        PngWriter.Write(picture, stream, TestContext.Current.CancellationToken);
        return stream.ToArray();
    }

    private static (List<string> Chunks, uint[] Pixels) Read(byte[] file)
    {
        Assert.Equal(_signature, file[..8]);
        var chunks = new List<string>();
        using var data = new MemoryStream();
        var (width, height) = (0, 0);
        var at = 8;
        while (at < file.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            var body = file.AsSpan(at + 8, length);
            var type = Encoding.ASCII.GetString(file, at + 4, 4);
            Assert.Equal(
                Crc32.Of(file.AsSpan(at + 4, 4), body),
                BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 8 + length))
            );
            chunks.Add(type);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(body);
                height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                // 8 bits, red, green, blue and alpha, not interlaced.
                Assert.Equal([8, 6, 0, 0, 0], body[8..].ToArray());
            }
            else if (type == "IDAT")
            {
                data.Write(body);
            }
            else
            {
                Assert.Equal(0, length);
            }
            at += 12 + length;
        }
        data.Position = 0;
        using var inflated = new ZLibStream(data, CompressionMode.Decompress);
        var pixels = new uint[width * height];
        var row = new byte[1 + (width * 4)];
        for (var y = 0; y < height; y++)
        {
            inflated.ReadExactly(row);
            Assert.Equal(0, row[0]);
            for (var x = 0; x < width; x++)
            {
                var part = row.AsSpan(1 + (x * 4), 4);
                pixels[(y * width) + x] =
                    ((uint)part[3] << 24) | ((uint)part[0] << 16) | ((uint)part[1] << 8) | part[2];
            }
        }
        Assert.Equal(-1, inflated.ReadByte());
        return (chunks, pixels);
    }

    private sealed class Picture(int width, int height, Func<int, int, uint> pixel)
        : TerminalPicture(width, height, CellPixels.Standard)
    {
        public override void CopyTo(Span<uint> pixels)
        {
            for (var i = 0; i < Width * Height; i++)
            {
                pixels[i] = pixel(i % Width, i / Width);
            }
        }

        internal uint[] Pixels()
        {
            var pixels = new uint[Width * Height];
            CopyTo(pixels);
            return pixels;
        }
    }

    /// <summary>Counts the writes of 1,000 bytes and more: those of the pixels.</summary>
    private sealed class CountingStream : MemoryStream
    {
        internal int Writes { get; private set; }

        internal int Largest { get; private set; }

        internal Action? Written { get; init; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length >= 1000)
            {
                Writes++;
                Largest = Math.Max(Largest, buffer.Length);
                Written?.Invoke();
            }
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));
    }
}
