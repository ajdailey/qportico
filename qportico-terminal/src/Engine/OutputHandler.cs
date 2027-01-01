namespace QPortico.Terminal.Engine;

/// <summary>
/// Hands what the parser finds to the classes that act. Each sequence has a function in one of them
/// at most. No output makes it throw, and the time of one call is bounded by the size of the
/// screen.
/// </summary>
/// <param name="printer">Prints text.</param>
/// <param name="controls">Acts on the screen.</param>
/// <param name="states">Changes modes, style, title and all together.</param>
/// <param name="queries">Answers.</param>
/// <param name="strings">Acts on an OSC.</param>
/// <param name="pictures">Decodes pictures.</param>
/// <param name="report">Collects what the owner learns after a write.</param>
/// <param name="replies">Ends a write that answers too much.</param>
/// <param name="budget">Ends a write that works too much.</param>
internal sealed class OutputHandler(
    Printer printer,
    ControlDispatch controls,
    StateDispatch states,
    Queries queries,
    StringCommands strings,
    PictureCommand pictures,
    WriteReport report,
    Replies replies,
    WorkBudget budget
) : IParserHandler
{
    private const byte Bell = 0x07;

    /// <inheritdoc/>
    public bool Paused => budget.IsSpent || replies.IsSpent || report.Transfers.Found != null;

    /// <inheritdoc/>
    public void Print(ReadOnlySpan<byte> text)
    {
        report.Transfers.Print(text);
        printer.Print(text);
    }

    /// <inheritdoc/>
    public void Print(int scalar)
    {
        report.Transfers.Interrupt();
        printer.Print(scalar);
    }

    /// <inheritdoc/>
    public void Execute(byte control)
    {
        report.Transfers.Execute(control);
        printer.Interrupt();
        controls.Execute(control);
        report.Bell |= control == Bell;
    }

    /// <inheritdoc/>
    public void Escape(SequenceName name)
    {
        Interrupt();
        controls.Escape(name);
        states.Escape(name);
        queries.Escape(name);
    }

    /// <inheritdoc/>
    public void Control(SequenceName name, Parameters parameters)
    {
        Interrupt();
        controls.Control(name, parameters);
        states.Control(name, parameters);
        queries.Control(name, parameters);
    }

    /// <inheritdoc/>
    public void SystemCommand(SystemCommand command)
    {
        Interrupt();
        strings.Act(command);
    }

    /// <inheritdoc/>
    public void LongSystemCommand(int number)
    {
        Interrupt();
        strings.ActOnLong(number);
    }

    /// <inheritdoc/>
    public void SettingQuery(ReadOnlySpan<byte> setting)
    {
        Interrupt();
        queries.Setting(setting);
    }

    /// <inheritdoc/>
    public void BeginPicture(Parameters parameters)
    {
        Interrupt();
        pictures.Begin(parameters);
    }

    /// <inheritdoc/>
    public void Picture(ReadOnlySpan<byte> data) => pictures.Read(data);

    /// <inheritdoc/>
    public void EndPicture(bool complete) => pictures.End(complete);

    /// <summary>
    /// Ends the text and a transfer header, for everything between them that is not part of either.
    /// </summary>
    internal void Interrupt()
    {
        report.Transfers.Interrupt();
        printer.Interrupt();
    }
}
