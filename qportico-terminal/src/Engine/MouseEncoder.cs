using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>Encodes mouse events as xterm does, for the mode the program asked for.</summary>
internal static class MouseEncoder
{
    /// <summary>
    /// The last column and row, from 0, that the form without <see cref="Mode.SgrMouse"/> can name:
    /// it has one byte for each.
    /// </summary>
    internal const int LastInByte = byte.MaxValue - Offset - 1;

    private const int Offset = 32;
    private const int NoButton = 3;
    private const int Motion = 32;
    private const int Wheel = 64;

    /// <summary>Encodes an event.</summary>
    /// <param name="mouse">The event. Its position is not used.</param>
    /// <param name="column">The column on the screen.</param>
    /// <param name="row">The row on the live screen.</param>
    /// <param name="tracking">The events the program asked for.</param>
    /// <param name="sgr">True for the form of mode ?1006.</param>
    /// <returns>The report; empty for an event the program did not ask for.</returns>
    internal static byte[] Encode(
        TerminalMouse mouse,
        int column,
        int row,
        MouseTracking tracking,
        bool sgr
    )
    {
        if (!Wants(tracking, mouse) || Code(mouse) is not { } code)
        {
            return [];
        }
        // The oldest mode has no modifiers.
        if (tracking != MouseTracking.Press)
        {
            code += Modifiers(mouse.Modifiers);
        }
        var isRelease = mouse.Action == MouseAction.Release;
        if (sgr)
        {
            return Encoding.ASCII.GetBytes(
                $"\e[<{code};{column + 1};{row + 1}{(isRelease ? 'm' : 'M')}"
            );
        }
        if (isRelease)
        {
            code |= NoButton;
        }
        if (column > LastInByte || row > LastInByte)
        {
            // A click there would act on another cell. A drag has to end, or it goes on without the
            // button.
            if (!isRelease)
            {
                return [];
            }
            (column, row) = (Math.Min(column, LastInByte), Math.Min(row, LastInByte));
        }
        return
        [
            0x1B,
            (byte)'[',
            (byte)'M',
            (byte)(code + Offset),
            (byte)(column + 1 + Offset),
            (byte)(row + 1 + Offset),
        ];
    }

    private static bool Wants(MouseTracking tracking, TerminalMouse mouse) =>
        mouse.Action switch
        {
            MouseAction.Press => tracking != MouseTracking.None,
            MouseAction.Move when mouse.Button == MouseButton.None => tracking == MouseTracking.Any,
            MouseAction.Move => tracking is MouseTracking.Drag or MouseTracking.Any,
            _ => tracking is not (MouseTracking.None or MouseTracking.Press),
        };

    private static int? Code(TerminalMouse mouse) =>
        (mouse.Action, mouse.Button) switch
        {
            (MouseAction.WheelUp, _) => Wheel,
            (MouseAction.WheelDown, _) => Wheel + 1,
            (MouseAction.Move, MouseButton.None) => Motion + NoButton,
            (_, MouseButton.None) => null,
            (MouseAction.Move, var button) => Motion + Number(button),
            (_, var button) => Number(button),
        };

    private static int Number(MouseButton button) => (int)button - (int)MouseButton.Left;

    private static int Modifiers(TerminalModifiers modifiers) =>
        (modifiers.HasFlag(TerminalModifiers.Shift) ? 4 : 0)
        + (modifiers.HasFlag(TerminalModifiers.Alt) ? 8 : 0)
        + (modifiers.HasFlag(TerminalModifiers.Control) ? 16 : 0);
}
