namespace QPortico.Launcher.Tests;

public sealed class ProgramTests : IDisposable
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public void Help_prints_the_usage_and_opens_no_window()
    {
        Assert.Equal(0, Run("--help"));
        Assert.StartsWith("Usage: qportico", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Version_prints_the_name_and_version()
    {
        Assert.Equal(0, Run("--version"));
        Assert.Matches(@"^QPortico \d+\.\d+\.\d+", _output.ToString());
    }

    [Fact]
    public void An_unknown_option_exits_2_with_the_message_on_standard_error()
    {
        Assert.Equal(Program.UsageError, Run("--nope"));
        Assert.Contains("--nope", _error.ToString(), StringComparison.Ordinal);
        Assert.Empty(_output.ToString());
    }

    [Fact]
    public void Without_options_the_window_decides_the_status() =>
        Assert.Equal(7, Program.Run([], _output, _error, _ => 7));

    private int Run(string argument) =>
        Program.Run([argument], _output, _error, _ =>
            throw new InvalidOperationException("A window was opened")
        );
}
