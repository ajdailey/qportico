using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Session;

/// <summary>A line of a known-hosts file without effect.</summary>
/// <param name="File">The file.</param>
/// <param name="Number">The number of the line.</param>
/// <param name="HasUnknownMarker">Whether its marker is unknown, and not the type of its key.</param>
internal sealed record IgnoredLine(string File, int Number, bool HasUnknownMarker);

/// <summary>A certificate that vouched for a changed key.</summary>
/// <param name="Certificate">The certificate.</param>
/// <param name="JumpHost">The jump host whose key it is; null for the destination.</param>
internal sealed record ReplacedKey(SshHostCertificate Certificate, SshTarget? JumpHost);

/// <summary>A jump host whose connection has a classical key exchange or weak algorithms.</summary>
internal sealed record WeakJumpHost(SshTarget Host, SshProtection Protection);

/// <summary>
/// What the user reads once a login has ended, whichever way, until the message is dismissed. UI thread only.
/// </summary>
internal sealed class LoginNotices
{
    private readonly List<string> _readableKeyFiles = [];
    private readonly List<ReplacedKey> _replaced = [];
    private readonly List<WeakJumpHost> _weakJumpHosts = [];
    private readonly List<TunnelResult> _tunnels = [];

    /// <summary>The private key files that other accounts can read, each once.</summary>
    internal IReadOnlyList<string> ReadableKeyFiles => _readableKeyFiles;

    /// <summary>Whether a host key the user trusted for good could not be remembered.</summary>
    internal bool HostNotRemembered { get; private set; }

    /// <summary>The file it was not written to; null when there is none.</summary>
    internal string? KnownHostsFile { get; private set; }

    /// <summary>The changed keys a certificate vouched for, at most one for each host on the route.</summary>
    internal IReadOnlyList<ReplacedKey> Replaced => _replaced;

    /// <summary>In the order of the route, each once.</summary>
    internal IReadOnlyList<WeakJumpHost> WeakJumpHosts => _weakJumpHosts;

    /// <summary>The tunnels of the configuration file, in its order.</summary>
    internal IReadOnlyList<TunnelResult> Tunnels => _tunnels;

    /// <summary>The lines of the configuration files without an effect that the user has not read yet.</summary>
    internal IReadOnlyList<ConfigNote> ConfigNotes { get; private set; } = [];

    /// <summary>How many more there are.</summary>
    internal int MoreConfigNotes { get; private set; }

    /// <summary>The line that revokes a key without effect; null when there is none.</summary>
    internal IgnoredLine? IgnoredRevocation { get; set; }

    /// <summary>Whether the saved host was changed since the session connected.</summary>
    internal bool IsHostChanged { get; set; }

    internal bool IsEmpty =>
        !IsHostChanged
        && _readableKeyFiles.Count == 0
        && !HostNotRemembered
        && _replaced.Count == 0
        && _weakJumpHosts.Count == 0
        && _tunnels.Count == 0
        && ConfigNotes.Count == 0
        && MoreConfigNotes == 0
        && IgnoredRevocation is null;

    internal void AddReadableKeyFile(string path)
    {
        if (!_readableKeyFiles.Contains(path))
        {
            _readableKeyFiles.Add(path);
        }
    }

    internal void AddReplaced(SshHostCertificate certificate, SshTarget? jumpHost) =>
        _replaced.Add(new(certificate, jumpHost));

    internal void AddWeakJumpHost(SshTarget host, SshProtection protection) =>
        _weakJumpHosts.Add(new(host, protection));

    internal void AddTunnel(TunnelResult tunnel) => _tunnels.Add(tunnel);

    internal void AddConfigNotes(IReadOnlyList<ConfigNote> notes, int more) =>
        (ConfigNotes, MoreConfigNotes) = (notes, more);

    /// <summary>Finds the certificate that vouched for the changed key of one host; null when none had to.</summary>
    /// <param name="jumpHost">The jump host; null for the destination.</param>
    internal SshHostCertificate? ReplacedFor(SshTarget? jumpHost) =>
        _replaced.Find(each => each.JumpHost == jumpHost)?.Certificate;

    internal void AddHostNotRemembered(string? path) =>
        (HostNotRemembered, KnownHostsFile) = (true, path);

    /// <summary>A new login starts, or the user has read them.</summary>
    internal void Clear()
    {
        _readableKeyFiles.Clear();
        (HostNotRemembered, KnownHostsFile) = (false, null);
        _replaced.Clear();
        _weakJumpHosts.Clear();
        _tunnels.Clear();
        (ConfigNotes, MoreConfigNotes) = ([], 0);
        IgnoredRevocation = null;
        IsHostChanged = false;
    }
}
