namespace QPortico.Terminal.Engine;

/// <summary>
/// Turns controls and sequences into operations on the screen. All counts come from the program;
/// the operations limit them to the size of the screen.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="printer">Repeats characters.</param>
/// <param name="eraser">Erases.</param>
/// <param name="scroller">Scrolls.</param>
/// <param name="modes">Tells whether a line feed also returns.</param>
internal sealed class ControlDispatch(
    Screen screen,
    Printer printer,
    Eraser eraser,
    Scroller scroller,
    ModeSet modes
)
{
    private const char No = '\0';

    /// <summary>Acts on a C0 control.</summary>
    /// <param name="control">The control.</param>
    internal void Execute(byte control)
    {
        switch (control)
        {
            case (byte)'\b':
                screen.Back(1);
                break;
            case (byte)'\t':
                screen.Tab(1);
                break;
            case (byte)'\n':
            case (byte)'\v':
            case (byte)'\f':
                LineFeed();
                if (modes[Mode.NewLine])
                {
                    screen.Return();
                }
                break;
            case (byte)'\r':
                screen.Return();
                break;
            case 0x0E:
                Shift(1);
                break;
            case 0x0F:
                Shift(0);
                break;
        }
    }

    /// <summary>Acts on an escape sequence; an unknown one has no effect.</summary>
    /// <param name="name">The sequence.</param>
    internal void Escape(SequenceName name)
    {
        switch (name)
        {
            case (No, No, No, '6'):
                scroller.BackIndex();
                break;
            case (No, No, No, '7'):
                screen.Save();
                break;
            case (No, No, No, '8'):
                screen.Restore();
                break;
            case (No, No, No, '9'):
                scroller.ForwardIndex();
                break;
            case (No, No, No, 'D'):
                LineFeed();
                break;
            case (No, No, No, 'E'):
                LineFeed();
                screen.Return();
                break;
            case (No, No, No, 'H'):
                screen.Tabs.Set(screen.Column, true);
                break;
            case (No, No, No, 'M'):
                scroller.ReverseIndex();
                break;
            case (No, No, No, 'N'):
                screen.SingleShift = 2;
                break;
            case (No, No, No, 'O'):
                screen.SingleShift = 3;
                break;
            case (No, No, No, 'n'):
                Shift(2);
                break;
            case (No, No, No, 'o'):
                Shift(3);
                break;
            case (No, '#', No, '8'):
                eraser.Align();
                break;
            case (No, >= '(' and <= '+', var second, var final):
                Designate(name.First - '(', second, final);
                break;
        }
    }

    /// <summary>Acts on a control sequence; an unknown one has no effect.</summary>
    /// <param name="name">The sequence.</param>
    /// <param name="parameters">The parameters.</param>
    internal void Control(SequenceName name, Parameters parameters)
    {
        var count = parameters.Number(0, 1);
        switch (name)
        {
            case (No, No, No, var final):
                Plain(final, parameters, count);
                break;
            case (No, ' ', No, '@'):
                scroller.DeleteColumns(count, atCursor: false);
                break;
            case (No, ' ', No, 'A'):
                scroller.InsertColumns(count, atCursor: false);
                break;
            case (No, '\'', No, '}'):
                scroller.InsertColumns(count, atCursor: true);
                break;
            case (No, '\'', No, '~'):
                scroller.DeleteColumns(count, atCursor: true);
                break;
            case ('?', No, No, 'J'):
                EraseInScreen(parameters.Number(0));
                break;
            case ('?', No, No, 'K'):
                EraseInRow(parameters.Number(0));
                break;
            case ('?', No, No, 'W') when parameters.Number(0) == 5:
                screen.Tabs.Reset();
                break;
        }
    }

    private void Plain(char final, Parameters parameters, int count)
    {
        switch (final)
        {
            case '@':
                eraser.InsertCells(count);
                break;
            case 'A':
                screen.Up(count);
                break;
            case 'B':
                screen.Down(count);
                break;
            case 'C':
                screen.Forward(count);
                break;
            case 'D':
                screen.Back(count);
                break;
            case 'E':
                screen.Down(count);
                screen.Return();
                break;
            case 'F':
                screen.Up(count);
                screen.Return();
                break;
            case 'G':
            case '`':
                screen.Position(null, count);
                break;
            case 'H':
            case 'f':
                screen.Position(count, parameters.Number(1, 1));
                break;
            case 'I':
                screen.Tab(count);
                break;
            case 'J':
                EraseInScreen(parameters.Number(0));
                break;
            case 'K':
                EraseInRow(parameters.Number(0));
                break;
            case 'L':
                scroller.InsertRows(count);
                break;
            case 'M':
                scroller.DeleteRows(count);
                break;
            case 'P':
                eraser.DeleteCells(count);
                break;
            case 'S':
                scroller.Up(count);
                break;
            // With more parameters it starts highlight tracking, a mouse mode.
            case 'T' when parameters.Count <= 1:
            case '^':
                scroller.Down(count);
                break;
            case 'X':
                eraser.Cells(count);
                break;
            case 'Z':
                screen.TabBack(count);
                break;
            case 'a':
                screen.MoveTo(screen.Line, screen.Column + count);
                break;
            case 'b':
                printer.Repeat(count);
                break;
            case 'd':
                screen.Position(count, null);
                break;
            case 'e':
                screen.MoveTo(screen.Line + count, screen.Column);
                break;
            case 'g':
                ClearTabs(parameters.Number(0));
                break;
            case 'r':
                screen.SetTopBottom(count, parameters.Number(1));
                break;
            case 's' when screen.HasSideMargins:
                screen.SetLeftRight(count, parameters.Number(1));
                break;
            case 's' when parameters.Count == 0:
                screen.Save();
                break;
            case 'u':
                screen.Restore();
                break;
        }
    }

    private void EraseInRow(int part)
    {
        switch (part)
        {
            case 0:
                eraser.RestOfRow();
                break;
            case 1:
                eraser.StartOfRow();
                break;
            case 2:
                eraser.WholeRow();
                break;
        }
    }

    private void EraseInScreen(int part)
    {
        switch (part)
        {
            case 0:
                eraser.Below();
                break;
            case 1:
                eraser.Above();
                break;
            case 2:
                eraser.All();
                break;
            case 3:
                screen.Scrollback.Clear();
                break;
        }
    }

    private void ClearTabs(int which)
    {
        switch (which)
        {
            case 0:
                screen.Tabs.Set(screen.Column, false);
                break;
            case 3:
                screen.Tabs.Clear();
                break;
        }
    }

    /// <summary>
    /// Goes to the next row. On the main screen it ends the current link, or one left open would take
    /// the next prompt and the output of later commands.
    /// </summary>
    private void LineFeed()
    {
        scroller.Index();
        if (!screen.IsAlternate)
        {
            screen.EndLink();
        }
    }

    private void Shift(byte set) => screen.Charsets = screen.Charsets with { Active = set };

    /// <summary>
    /// Selects line drawing or ASCII for a set. The national sets count as ASCII; a set xterm does
    /// not know changes nothing.
    /// </summary>
    private void Designate(int set, char second, char final)
    {
        var isKnown = second != No || "AB012<=>4567CEHKQRYZf9`".Contains(final);
        if (isKnown)
        {
            var drawing = (second, final) == (No, '0');
            screen.Charsets = screen.Charsets.With(set, drawing);
        }
    }
}
