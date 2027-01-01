using System.Collections.Concurrent;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>Records the frames whose pictures a session prepares.</summary>
internal sealed class FakePictures : IPictureCache
{
    internal ConcurrentQueue<TerminalFrame> Prepared { get; } = [];

    internal bool IsClosed { get; private set; }

    internal bool Fails { get; set; }

    public void Prepare(TerminalFrame frame)
    {
        Prepared.Enqueue(frame);
        if (Fails)
        {
            throw new InvalidOperationException("no picture");
        }
    }

    public void Close() => IsClosed = true;
}

/// <summary>A picture whose pixels a function gives; opaque red by default.</summary>
internal sealed class FakePicture(
    int width,
    int height,
    CellPixels cell,
    Func<int, int, uint>? pixel = null
) : TerminalPicture(width, height, cell)
{
    /// <summary>Called on each copy, before it writes.</summary>
    internal Action? Copying { get; init; }

    public override void CopyTo(Span<uint> pixels)
    {
        Copying?.Invoke();
        for (var i = 0; i < Width * Height; i++)
        {
            pixels[i] = pixel?.Invoke(i % Width, i / Width) ?? 0xffff0000;
        }
    }
}
