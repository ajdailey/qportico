namespace QPortico.App.Command;

/// <summary>
/// The one table of shortcuts: the menus show it and the window runs commands from it. Ctrl with a
/// letter belongs to the program in the terminal, so outside macOS a letter needs Shift too, as does the comma.
/// </summary>
public sealed class Keymap
{
    private readonly bool _mac;

    private Keymap(bool mac, IReadOnlyList<Binding> bindings)
    {
        _mac = mac;
        Bindings = bindings;
    }

    /// <summary>The bindings, in menu order.</summary>
    public IReadOnlyList<Binding> Bindings { get; }

    /// <summary>Returns the default bindings of a platform.</summary>
    /// <param name="mac">True for macOS, where the system supplies Quit's key.</param>
    public static Keymap Defaults(bool mac)
    {
        List<Binding> bindings =
        [
            Letter(CommandId.Connect, StrokeKey.N),
            Letter(CommandId.OpenSavedHost, StrokeKey.O),
            Letter(CommandId.CloseTab, StrokeKey.W),
            Letter(CommandId.Preferences, StrokeKey.Comma),
            Letter(CommandId.Exit, StrokeKey.Q),
            Letter(CommandId.Copy, StrokeKey.C),
            Letter(CommandId.Paste, StrokeKey.V),
            Letter(CommandId.SelectAll, StrokeKey.A),
            Letter(CommandId.HostsPanel, StrokeKey.B),
            Other(CommandId.ZoomIn, StrokeKey.Equal),
            Other(CommandId.ZoomIn, StrokeKey.Plus),
            Other(CommandId.ZoomIn, StrokeKey.KeypadPlus),
            Other(CommandId.ZoomOut, StrokeKey.Minus),
            Other(CommandId.ZoomOut, StrokeKey.KeypadMinus),
            Other(CommandId.ZoomReset, StrokeKey.Zero),
            Letter(CommandId.GoToQuestion, StrokeKey.J),
            Other(CommandId.NextTab, StrokeKey.PageDown),
            Other(CommandId.PreviousTab, StrokeKey.PageUp),
        ];
        return new Keymap(
            mac,
            [.. bindings.Where(binding => !mac || binding.Command != CommandId.Exit)]
        );

        Binding Letter(CommandId command, StrokeKey key) => new(command, new KeyStroke(key, !mac));
        Binding Other(CommandId command, StrokeKey key) => new(command, new KeyStroke(key));
    }

    /// <summary>Returns the stroke a menu item shows: the command's first, or null.</summary>
    /// <param name="command">The command.</param>
    public KeyStroke? Accelerator(CommandId command) =>
        Bindings.FirstOrDefault(binding => binding.Command == command)?.Stroke;

    /// <summary>Returns the names of a command's first keys; empty when it has none.</summary>
    /// <param name="command">The command.</param>
    public string MenuText(CommandId command) => Accelerator(command)?.Text(_mac) ?? "";

    /// <summary>Returns the command a stroke runs, or null.</summary>
    /// <param name="stroke">The stroke.</param>
    public CommandId? Find(KeyStroke stroke) =>
        Bindings.FirstOrDefault(binding => binding.Stroke == stroke)?.Command;
}
