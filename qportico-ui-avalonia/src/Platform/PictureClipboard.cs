using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using QPortico.App.View;
using QPortico.Core.IO;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Platform;

/// <summary>
/// Pictures for the clipboard. On Linux and macOS it gets the finished PNG file: from a bitmap the toolkit would
/// make one on the UI thread, each time a program pastes. On Windows it gets a bitmap, of which the toolkit makes
/// the formats Windows programs know.
/// </summary>
/// <param name="os">Tells the name of the PNG format.</param>
internal sealed class PictureClipboard(OsTraits os)
{
    private Prepared? _held;

    /// <summary>Makes a picture ready. For a worker.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="cancel">Cancels it.</param>
    internal IClipboardPicture Prepare(TerminalPicture picture, CancellationToken cancel)
    {
        if (os.PngClipboardType is null)
        {
            cancel.ThrowIfCancellationRequested();
#pragma warning disable CA2000 // The result owns it.
            return new Prepared(PictureBitmap.Create(picture), null);
#pragma warning restore CA2000
        }
        using var file = new MemoryStream();
        PngWriter.Write(picture, file, cancel);
        return new Prepared(null, file.ToArray());
    }

    /// <summary>
    /// Puts a picture on the clipboard, which reads it when a program pastes. It is kept until
    /// <see cref="Release"/>, or freed at once when the clipboard does not take it.
    /// </summary>
    /// <param name="find">Returns the clipboard, or null where the system has none.</param>
    /// <param name="picture">What <see cref="Prepare"/> returned.</param>
    internal async Task PutAsync(Func<IClipboard?> find, IClipboardPicture picture)
    {
        var prepared = (Prepared)picture;
        try
        {
            var clipboard = find()
                ?? throw new InvalidOperationException("The system has no clipboard.");
#pragma warning disable CA2000 // The clipboard owns it.
            await clipboard.SetDataAsync(Data(prepared));
#pragma warning restore CA2000
        }
        catch
        {
            prepared.Dispose();
            throw;
        }
        Release();
        _held = prepared;
    }

    /// <summary>Frees the picture. Call it once something else is on the clipboard.</summary>
    internal void Release()
    {
        _held?.Dispose();
        _held = null;
    }

    /// <summary>Offers what was prepared. The clipboard owns the result, which holds no memory of its own.</summary>
    private DataTransfer Data(Prepared picture)
    {
        var data = new DataTransfer();
        data.Add(
            os.PngClipboardType is { } type
                ? DataTransferItem.Create(DataFormat.CreateBytesPlatformFormat(type), picture.Png)
                : DataTransferItem.Create(DataFormat.Bitmap, picture.Bitmap)
        );
        return data;
    }

    /// <summary>A picture for the clipboard, in one of two forms.</summary>
    private sealed record Prepared(Bitmap? Bitmap, byte[]? Png) : IClipboardPicture
    {
        public void Dispose() => Bitmap?.Dispose();
    }
}
