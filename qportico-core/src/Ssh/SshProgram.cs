using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Ssh;

/// <summary>
/// A program of this computer whose input and output are the connection to the host, the <c>ProxyCommand</c> of
/// OpenSSH. A client starts it without a shell, and only after <see cref="ISshQuestions.AllowProgramAsync"/> has said
/// yes. The properties can hold a password: never log them.
/// </summary>
/// <param name="Path">The full path of the program.</param>
/// <param name="Arguments">Its arguments.</param>
public sealed record SshProgram(string Path, IReadOnlyList<string> Arguments) : SshRoute
{
    /// <summary>The full path of the folder it starts in.</summary>
    public required string Folder { get; init; }

    /// <summary>All of its environment.</summary>
    public required IReadOnlyDictionary<string, string> Environment { get; init; }

    /// <summary>The line of the configuration file as written. The user allows this text.</summary>
    public required string Line { get; init; }

    /// <summary>Where the line stands.</summary>
    public required ConfigSource Source { get; init; }

    /// <summary>Returns the place only.</summary>
    public override string ToString() => $"ProxyCommand from line {Source.Line}";
}
