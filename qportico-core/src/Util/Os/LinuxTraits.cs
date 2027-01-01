namespace QPortico.Core.Util.Os;

/// <summary>Linux: the XDG configuration folder.</summary>
public sealed class LinuxTraits : UnixTraits
{
    /// <inheritdoc/>
    public override bool HasPrimarySelection => true;

    /// <inheritdoc/>
    public override string PngClipboardType => "image/png";

    /// <inheritdoc/>
    public override bool SaveDialogAddsExtension => false;

    /// <inheritdoc/>
    public override IReadOnlyList<string> TerminalFonts { get; } =
    ["DejaVu Sans Mono", "Liberation Mono", "Noto Sans Mono", "Ubuntu Mono", "monospace"];

    /// <inheritdoc/>
    public override string? LoadAhead(string name) =>
        LinuxLibrary.Load(name + ".so", LinuxLibrary.Folders(), this);

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home)
    {
        var xdg = environment("XDG_CONFIG_HOME");
        // The XDG specification has a relative value ignored.
        var root = xdg is not null && xdg.StartsWith('/') ? xdg : Path.Combine(home, ".config");
        return Path.Combine(root, "qportico");
    }
}
