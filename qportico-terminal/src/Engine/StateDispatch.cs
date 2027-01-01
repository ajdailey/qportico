namespace QPortico.Terminal.Engine;

/// <summary>
/// Turns sequences into changes of modes, style, title and the whole state.
/// <see cref="ControlDispatch"/> has those that act on the screen, <see cref="Queries"/> those that
/// ask.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="modes">The modes.</param>
/// <param name="palette">The colors.</param>
/// <param name="titles">The titles.</param>
/// <param name="budget">Counts the rows a reset clears.</param>
internal sealed class StateDispatch(
    Screen screen,
    ModeSet modes,
    Palette palette,
    TitleHistory titles,
    WorkBudget budget
)
{
    private const char No = '\0';

    /// <summary>Acts on an escape sequence; an unknown one has no effect.</summary>
    /// <param name="name">The sequence.</param>
    internal void Escape(SequenceName name)
    {
        switch (name)
        {
            case (No, No, No, '='):
                modes[Mode.ApplicationKeypad] = true;
                break;
            case (No, No, No, '>'):
                modes[Mode.ApplicationKeypad] = false;
                break;
            case (No, No, No, 'c'):
                Reset();
                break;
        }
    }

    /// <summary>Acts on a control sequence; an unknown one has no effect.</summary>
    /// <param name="name">The sequence.</param>
    /// <param name="parameters">The parameters.</param>
    internal void Control(SequenceName name, Parameters parameters)
    {
        switch (name)
        {
            case (No, No, No, 'm'):
                screen.Style = SgrReader.Apply(screen.Style, parameters);
                break;
            case (No, No, No, 'h' or 'l'):
                for (var i = 0; i < parameters.Count; i++)
                {
                    modes.SetPlain(parameters.Number(i), name.Final == 'h');
                }
                break;
            case ('?', No, No, 'h' or 'l'):
                for (var i = 0; i < parameters.Count; i++)
                {
                    modes.Set(parameters.Number(i), name.Final == 'h');
                }
                break;
            case ('?', No, No, 's'):
                for (var i = 0; i < parameters.Count; i++)
                {
                    modes.Save(parameters.Number(i));
                }
                break;
            case ('?', No, No, 'r'):
                for (var i = 0; i < parameters.Count; i++)
                {
                    modes.Restore(parameters.Number(i));
                }
                break;
            case (No, ' ', No, 'q'):
                modes.SetCursor(parameters.Number(0));
                break;
            case (No, '!', No, 'p'):
                SoftReset();
                break;
            case ('>', No, No, 'm') when parameters.Count == 0 || parameters.Number(0) == 4:
                modes.Keys.SetOtherKeys(parameters.Number(1));
                break;
            case ('>', No, No, 'n') when parameters.Number(0) == 4:
                modes.Keys.SetOtherKeys(0);
                break;
            case ('=', No, No, 'u'):
                modes.Keys.Set(parameters.Number(0), parameters.Number(1, otherwise: 1));
                break;
            case ('>', No, No, 'u'):
                modes.Keys.Push(parameters.Number(0));
                break;
            case ('<', No, No, 'u'):
                modes.Keys.Pop(parameters.Number(0, otherwise: 1));
                break;
            case (No, No, No, 't') when parameters.Number(1) is 0 or 2:
                ChangeTitle(parameters.Number(0));
                break;
        }
    }

    /// <summary>The title and the saved titles stay, as in xterm.</summary>
    private void Reset()
    {
        budget.Add(2 * screen.Lines * WorkBudget.Row);
        screen.Reset();
        modes.Reset();
        palette.Reset();
    }

    /// <summary>The program's colors for text, background and cursor stay, as in xterm.</summary>
    private void SoftReset()
    {
        screen.SoftReset();
        modes.SoftReset();
        palette.ResetNumbered();
    }

    private void ChangeTitle(int operation)
    {
        switch (operation)
        {
            case 22:
                titles.Save();
                break;
            case 23:
                titles.Restore();
                break;
        }
    }
}
