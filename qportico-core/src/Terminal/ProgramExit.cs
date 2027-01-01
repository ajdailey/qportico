namespace QPortico.Core.Terminal;

/// <summary>How a program stopped.</summary>
/// <param name="Status">The exit status.</param>
/// <param name="Signal">The signal that ended it, without <c>SIG</c>, or null.</param>
public sealed record ProgramExit(int Status, string? Signal = null);
