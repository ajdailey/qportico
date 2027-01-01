using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>What a session is doing.</summary>
internal abstract record SessionState
{
    /// <summary>True while closing the session would cut something off.</summary>
    internal bool IsLive => this is SessionConnecting or SessionConnected;
}

/// <summary>An attempt to connect runs.</summary>
/// <param name="Request">Where to, with the saved host as the list has it; null before the first attempt.</param>
internal sealed record SessionConnecting(HostRequest? Request = null) : SessionState;

/// <summary>The login succeeded.</summary>
/// <param name="Protection">What protects the connection.</param>
internal sealed record SessionConnected(SshProtection Protection) : SessionState;

/// <summary>The program at the far end has ended.</summary>
/// <param name="Exit">How, or null when the host did not say.</param>
internal sealed record SessionEnded(ProgramExit? Exit) : SessionState;

/// <summary>The connection was lost after the shell had started.</summary>
/// <param name="JumpHost">The jump host whose connection was lost; null when it was the destination's.</param>
internal sealed record SessionLost(SshTarget? JumpHost = null) : SessionState
{
    /// <summary>How the program that made the connection ended; null when that is not the reason.</summary>
    internal SshException? Program { get; init; }
}

/// <summary>The user canceled the attempt.</summary>
internal sealed record SessionCanceled : SessionState;

/// <summary>The attempt failed.</summary>
/// <param name="Reason">Why.</param>
internal sealed record SessionFailed(SshException Reason) : SessionState;

/// <summary>The configuration files allowed no attempt, so nothing was connected.</summary>
/// <param name="Reason">Why.</param>
internal sealed record SessionNotStarted(PlanException Reason) : SessionState;

/// <summary>The terminal itself failed, so the session cannot connect again.</summary>
internal sealed record SessionBroken : SessionState;
