namespace QPortico.App.View;

/// <summary>The fields of the Connect dialog, as text.</summary>
/// <param name="Host">The host.</param>
/// <param name="User">The user.</param>
/// <param name="Port">The port.</param>
public sealed record ConnectForm(string Host, string User, string Port);
