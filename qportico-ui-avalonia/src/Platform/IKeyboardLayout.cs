using Avalonia.Input;

namespace QPortico.Ui.Platform;

/// <summary>Tells what the keys type on the layout in use. For the UI thread; it never waits.</summary>
internal interface IKeyboardLayout
{
    /// <summary>
    /// Returns what the key of an event types, whatever is held with it, or null when the system does not tell. A dead
    /// key has its accent.
    /// </summary>
    /// <param name="e">The event.</param>
    KeySigns? Find(KeyEventArgs e);
}

/// <summary>What a key types.</summary>
/// <param name="Alone">Without any modifier and lock.</param>
/// <param name="Shifted">With Shift alone; null for nothing.</param>
internal readonly record struct KeySigns(string Alone, string? Shifted);
