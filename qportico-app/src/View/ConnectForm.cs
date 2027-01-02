namespace QPortico.App.View;

/// <summary>The fields of the Connect dialog, as text.</summary>
/// <param name="Host">The host.</param>
/// <param name="User">The user.</param>
/// <param name="Port">The port.</param>
public sealed record ConnectForm(string Host, string User, string Port)
{
    /// <summary>How to save the host; null to connect only.</summary>
    public SaveForm? Save { get; init; }
}

/// <summary>The fields below <b>Save this host</b>.</summary>
/// <param name="Name">The name.</param>
/// <param name="GroupId">The id of the group; null for none.</param>
public sealed record SaveForm(string Name, string? GroupId);
