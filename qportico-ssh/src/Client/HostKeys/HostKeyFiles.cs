using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>Every file that says something about the key of one host.</summary>
internal sealed class HostKeyFiles
{
    private readonly List<KnownHostsFile> _own;
    private readonly List<KnownHostsFile> _shared;
    private readonly RevokedKeysFile? _revoked;

    /// <summary>Names the files; reads nothing yet.</summary>
    /// <param name="target">The host, and the files.</param>
    /// <param name="name">The host as the files name it.</param>
    /// <param name="os">Opens the files.</param>
    internal HostKeyFiles(SshTarget target, KnownHostsName name, OsTraits os)
    {
        _own = [.. target.KnownHosts.Select(Create)];
        _shared = [.. target.SharedKnownHosts.Select(Create)];
        _revoked = target.RevokedKeys is { } path
            ? new RevokedKeysFile(Path.GetFullPath(path), os)
            : null;

        KnownHostsFile Create(string path) => new(Path.GetFullPath(path), name, os);
    }

    /// <summary>Gets a key the user trusts for good; null when the target names no file.</summary>
    internal KnownHostsFile? First => _own.FirstOrDefault();

    /// <summary>Reads all.</summary>
    /// <exception cref="SshException">One cannot be read.</exception>
    internal Task<List<KnownHostsContent>> ReadAsync(CancellationToken cancel) =>
        ReadAsync(_own, cancel);

    /// <summary>Reads all but <see cref="First"/>.</summary>
    /// <exception cref="SshException">One cannot be read.</exception>
    internal Task<List<KnownHostsContent>> ReadOthersAsync(CancellationToken cancel) =>
        ReadAsync(_own.Skip(1), cancel);

    /// <summary>The failure of a known-hosts file that was read.</summary>
    internal SshException Unreadable(string path, string reason) =>
        _own.Concat(_shared).First(file => file.Path == path).Unreadable(reason);

    private async Task<List<KnownHostsContent>> ReadAsync(
        IEnumerable<KnownHostsFile> own,
        CancellationToken cancel
    )
    {
        List<KnownHostsContent> contents = [];
        foreach (var file in own.Concat(_shared))
        {
            contents.Add(await file.ReadAsync(cancel).ConfigureAwait(false));
        }
        if (_revoked is not null)
        {
            contents.Add(await _revoked.ReadAsync(cancel).ConfigureAwait(false));
        }
        return contents;
    }
}
