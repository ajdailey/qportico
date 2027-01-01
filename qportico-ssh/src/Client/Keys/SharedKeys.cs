using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The unlocked keys of the files that several hosts on one way name, so that the user types each passphrase once for
/// an attempt. It has the key and never the passphrase. A key is cleared when no host that names its file is left, and
/// at the end of the attempt. One flow uses it.
/// </summary>
internal sealed class SharedKeys : IDisposable
{
    /// <summary>By the full path. Two names of one file stay two files.</summary>
    private readonly Dictionary<string, SharedFile> _files = new(StringComparer.Ordinal);

    /// <param name="destination">The host at the end of the way.</param>
    internal SharedKeys(SshTarget destination)
    {
        var way = new Stack<SshTarget>();
        for (var next = destination; next is not null; next = (next.Route as SshJump)?.Host)
        {
            way.Push(next);
        }
        foreach (var host in way)
        {
            foreach (var file in FilesOf(host))
            {
                if (!_files.TryGetValue(file, out var shared))
                {
                    _files[file] = shared = new SharedFile();
                }
                shared.Hosts.Enqueue(host);
            }
        }
    }

    /// <summary>Returns the hosts behind the one that logs in now that name a file too.</summary>
    internal IReadOnlyList<SshTarget> HostsBehind(string path) =>
        FileOf(path) is { } file ? [.. file.Hosts.Skip(1)] : [];

    /// <summary>Returns the key of a file; null when it has none. This object goes on owning it.</summary>
    internal PrivateKey? Find(string path) => FileOf(path)?.Key;

    /// <summary>Takes over an unlocked key that another host on the way can need.</summary>
    /// <returns>False when none can; the key then stays with the caller.</returns>
    internal bool TryKeep(string path, PrivateKey key)
    {
        if (FileOf(path) is not { Key: null, Hosts.Count: > 1 } file)
        {
            return false;
        }
        file.Key = key;
        return true;
    }

    /// <summary>A host has let the user in. Call it once for each, in the order of the way.</summary>
    internal void LoggedIn(SshTarget host)
    {
        foreach (var path in FilesOf(host))
        {
            if (!_files.TryGetValue(path, out var file))
            {
                continue;
            }
            file.Hosts.Dequeue();
            if (file.Hosts.Count == 0)
            {
                _files.Remove(path);
                file.Key?.Dispose();
            }
        }
    }

    public void Dispose()
    {
        foreach (var file in _files.Values)
        {
            file.Key?.Dispose();
        }
        _files.Clear();
    }

    private SharedFile? FileOf(string path) =>
        FullPath(path) is { } full ? _files.GetValueOrDefault(full) : null;

    private static IEnumerable<string> FilesOf(SshTarget host) =>
        host
            .Credentials.OfType<SshKeyFileCredential>()
            .Select(file => FullPath(file.Path))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal);

    /// <summary>Returns null for what is no path. The login skips such a file, or ends at it.</summary>
    private static string? FullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            // The login says why when it opens the file.
            return null;
        }
    }

    private sealed class SharedFile
    {
        /// <summary>Those that name the file and have not let the user in yet, in the order of the way.</summary>
        internal Queue<SshTarget> Hosts { get; } = [];

        internal PrivateKey? Key { get; set; }
    }
}
