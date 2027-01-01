using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Platform;

/// <summary>Copies the pixels of a picture into a bitmap of the toolkit, whose memory is native.</summary>
internal static class PictureBitmap
{
    /// <summary>Makes a bitmap of one pixel for each pixel of the picture. For a worker.</summary>
    /// <param name="picture">The picture.</param>
    internal static Bitmap Create(TerminalPicture picture)
    {
        // Cleared by .NET, so a picture that writes too few pixels shows nothing of other memory.
        var pixels = new uint[checked(picture.Width * picture.Height)];
        picture.CopyTo(pixels);
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            // 0xAARRGGBB is B, G, R, A in memory: every system .NET runs on for QPortico is little-endian.
            return new Bitmap(
                PixelFormats.Bgra8888,
                AlphaFormat.Premul,
                pinned.AddrOfPinnedObject(),
                new PixelSize(picture.Width, picture.Height),
                new Vector(96, 96),
                picture.Width * sizeof(uint)
            );
        }
        finally
        {
            pinned.Free();
        }
    }
}
