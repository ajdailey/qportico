namespace QPortico.Core.Util.Os;

/// <summary>What the system shows of a window that is minimized or behind others.</summary>
public enum WindowPreview
{
    /// <summary>What the desktop keeps. A program has no say in it.</summary>
    Desktop,

    /// <summary>A picture in the taskbar of Windows, for which the window can have its own.</summary>
    Taskbar,

    /// <summary>A picture in the Dock of macOS, which the window can have set.</summary>
    Dock,
}
