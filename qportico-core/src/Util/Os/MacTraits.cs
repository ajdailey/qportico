using System.Net.Sockets;

namespace QPortico.Core.Util.Os;

/// <summary>macOS: the user's Application Support folder.</summary>
public sealed class MacTraits : UnixTraits
{
    private static readonly MacFile _files = new();

    private protected override UnixFile Files => _files;

    private protected override UnixSpawn Spawn => UnixSpawn.Mac;

    private protected override uint PeerOf(Socket socket) => UnixPeer.OnMac(socket);

    /// <summary>
    /// The mode is there from the start. The access list the file gets from its folder counts beside it and
    /// goes right after, while the file is empty. An account on that list that opens the file before keeps it
    /// open and reads what is written later.
    /// </summary>
    /// <param name="path">A path that nothing has.</param>
    /// <param name="options">How to open it.</param>
    private protected override FileStream CreateOwnerOnly(string path, FileStreamOptions options)
    {
        var file = base.CreateOwnerOnly(path, options);
        try
        {
            MacFile.RemoveList(file.SafeFileHandle);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private protected override Func<string, bool> ShareList() =>
        new MacMounts(MacMounts.Read(MacFile.Mounts())).IsShare;

    private protected override bool IsOpenDrive(UnixStatus folder) =>
        MacMounts.IsOpenDrive(MacMounts.Read(MacFile.Mounts()), folder.Device);

    /// <inheritdoc/>
    /// <remarks>
    /// A file or folder whose content is only in the cloud counts as on another computer. The next name is not
    /// asked for then: that would fetch the list of the folder.
    /// </remarks>
    private protected override string? LinkOf(string path) =>
        MacFile.StatusOfName(path) is not { } status ? null
        : MacFile.IsAbsent(status) ? throw new IOException("The content is not on this computer.")
        : base.LinkOf(path);

    private protected override void CreateFolder(string path)
    {
        base.CreateFolder(path);
        _files.RemoveList(path);
    }

    /// <inheritdoc/>
    public override void MakeOwnerOnly(string path)
    {
        base.MakeOwnerOnly(path);
        _files.RemoveList(path);
    }

    /// <inheritdoc/>
    public override string? KeepOutOfDumps() => CoreFile.Limit(0);

    /// <inheritdoc/>
    public override bool HidesListeners => true;

    /// <inheritdoc/>
    public override string PngClipboardType => "public.png";

    /// <inheritdoc/>
    public override BusyCursor BusyCursor => BusyCursor.Wait;

    /// <inheritdoc/>
    public override WindowPreview WindowPreview => WindowPreview.Dock;

    /// <inheritdoc/>
    public override KeyboardSource KeyboardSource => KeyboardSource.Mac;

    /// <inheritdoc/>
    public override bool HasApplicationMenu => true;

    /// <inheritdoc/>
    public override bool HasCommandKey => true;

    /// <inheritdoc/>
    public override bool DeadKeysNeedInputMethod => true;

    /// <inheritdoc/>
    public override void RepeatHeldKeys() =>
        MacDefaults.Choose(MacDefaults.HeldKeyOffersAccents, false);

    /// <inheritdoc/>
    protected override ISecureInput SecureInput => new MacSecureInput();

    /// <inheritdoc/>
    public override IReadOnlyList<string> TerminalFonts { get; } = ["Menlo", "Monaco", "Courier"];

    /// <inheritdoc/>
    public override int TerminalFontPoints => 12;

    /// <inheritdoc/>
    public override double UnitsPerPoint => 1;

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home) =>
        Path.Combine(home, "Library", "Application Support", "QPortico");
}
