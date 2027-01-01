namespace QPortico.Terminal.Tests;

/// <summary>
/// Tests of <see cref="Core.Terminal.ITerminalEmulator"/>. They use nothing else of the engine, so
/// that they can run against another implementation.
/// </summary>
public abstract class ContractTests
{
    private protected static TestTerminal Create(
        int columns = 20,
        int rows = 5,
        int scrollback = 100,
        bool answersColors = false
    ) => new(columns, rows, scrollback, answersColors: answersColors);
}
