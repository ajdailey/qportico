namespace QPortico.App.View;

/// <summary>What one host sent before its login.</summary>
/// <param name="Mark">Our words that name the host; null when no jump host has sent a banner before.</param>
/// <param name="Text">The host's text, cleaned; untrusted.</param>
public sealed record HostBanner(string? Mark, string Text);
