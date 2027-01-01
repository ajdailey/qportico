using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using QPortico.App.I18n;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Platform;

/// <summary>The clipboard, the save dialog, the file manager and the browser. For the UI thread.</summary>
/// <param name="window">Gives access to them.</param>
/// <param name="os">The platform's values.</param>
/// <param name="tasks">Runs the calls and logs their failures.</param>
/// <param name="activity">The trail of UI operations.</param>
internal sealed class Desktop(TopLevel window, OsTraits os, UiTasks tasks, UiActivity activity)
{
    private readonly PictureClipboard _pictures = new(os);

    /// <summary>Returns the dialogs for files.</summary>
    internal Func<IStorageProvider> Storage { get; set; } = () => window.StorageProvider;

    /// <summary>Returns a clipboard, or null where the system lacks it.</summary>
    internal Func<ClipboardKind, IClipboard?> Clipboards { get; set; } =
        kind =>
            window.TryGetClipboard(
                kind == ClipboardKind.Primary
                    ? ClipboardType.PrimarySelection
                    : ClipboardType.Default
            );

    /// <summary>Puts text on a clipboard; nothing happens without a primary selection.</summary>
    internal void CopyText(string text, Action? failed, ClipboardKind kind) =>
        tasks.Start(
            "copy",
            async () =>
            {
                await (
                    Clipboards(kind)?.SetTextAsync(text)
                    ?? (
                        kind == ClipboardKind.Primary
                            ? Task.CompletedTask
                            : throw new InvalidOperationException("The system has no clipboard.")
                    )
                );
                if (kind == ClipboardKind.Clipboard)
                {
                    _pictures.Release();
                }
            },
            failed
        );

    /// <summary>Makes a picture ready for <see cref="CopyPicture"/>. For a worker.</summary>
    internal IClipboardPicture PreparePicture(TerminalPicture picture, CancellationToken cancel) =>
        _pictures.Prepare(picture, cancel);

    /// <summary>Puts a picture on the clipboard.</summary>
    internal void CopyPicture(IClipboardPicture picture, Action failed) =>
        tasks.Start(
            "copy-picture",
            () => _pictures.PutAsync(() => Clipboards(ClipboardKind.Clipboard), picture),
            failed
        );

    /// <summary>Asks for the PNG file to save a picture in.</summary>
    /// <param name="name">The name it suggests.</param>
    /// <param name="chosen">Takes the full path, or null when the user declined.</param>
    /// <param name="failed">Called when the dialog failed or its answer is no local file.</param>
    internal void AskPictureFile(string name, Action<string?> chosen, Action failed) =>
        tasks.Start(
            "save-dialog",
            async () =>
            {
                using var file = await Storage().SaveFilePickerAsync(PictureOptions(name));
                var path = file?.TryGetLocalPath();
                if (file is not null && path is null)
                {
                    throw new IOException("The chosen place is no local file.");
                }
                activity.Run("save-dialog", () => chosen(path));
            },
            failed
        );

    /// <summary>
    /// The dialog asks before it replaces a file. On Linux the toolkit adds an extension only after that
    /// question, for a pattern or a default one, and the file replaced would be another than the one asked about.
    /// So it gets neither there, and a name without an extension stays as it is.
    /// </summary>
    private FilePickerSaveOptions PictureOptions(string name)
    {
        var png = new FilePickerFileType(Messages.Get(UiText.PictureFileType))
        {
            MimeTypes = ["image/png"],
            AppleUniformTypeIdentifiers = ["public.png"],
            Patterns = os.SaveDialogAddsExtension ? ["*.png"] : null,
        };
        return new FilePickerSaveOptions
        {
            Title = Messages.Get(UiText.SavePictureTitle),
            SuggestedFileName = name,
            DefaultExtension = os.SaveDialogAddsExtension ? "png" : null,
            FileTypeChoices = [png],
            ShowOverwritePrompt = true,
        };
    }

    /// <summary>Reads text from a clipboard.</summary>
    /// <param name="read">Takes the text, unless there is none.</param>
    /// <param name="kind">Which one.</param>
    internal void ReadText(Action<string> read, ClipboardKind kind) =>
        tasks.Start("paste", async () =>
        {
            if (
                Clipboards(kind) is { } clipboard
                && await clipboard.TryGetTextAsync() is { Length: > 0 } text
            )
            {
                activity.Run("paste", () => read(text));
            }
        });

    /// <summary>Opens a folder in the file manager.</summary>
    internal void OpenFolder(string folder, Action failed) =>
        Launch(
            folder,
            launcher => launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)),
            failed
        );

    /// <summary>Opens a page in the browser.</summary>
    internal void OpenPage(Uri page, Action failed) =>
        Launch(page.ToString(), launcher => launcher.LaunchUriAsync(page), failed);

    private void Launch(string target, Func<ILauncher, Task<bool>> launch, Action failed) =>
        tasks.Start(
            "launch",
            async () =>
            {
                if (!await launch(window.Launcher))
                {
                    throw new InvalidOperationException($"No application opened {target}.");
                }
            },
            failed
        );
}
