using System.Text;
using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.Core.IO;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.App.Hosts;

/// <summary>
/// Reads and writes <c>hosts.json</c>, which several running programs can change. A file that cannot be used stays as it
/// is until the user starts a new one. Callable from any thread.
/// </summary>
/// <param name="folder">The settings folder; the first save creates it.</param>
/// <param name="os">Opens and replaces the file.</param>
/// <param name="log">Receives what is wrong with the file: a place in it, and never a value.</param>
/// <param name="names">Hides user names in the log that can hold a password.</param>
/// <param name="patience">The longest wait for another program that saves; null for the usual one.</param>
public sealed class HostStore(
    string folder,
    OsTraits os,
    ILogger log,
    SecretNames names,
    TimeSpan? patience = null
)
{
    /// <summary>The file's name.</summary>
    public const string FileName = "hosts.json";

    private readonly Lock _lock = new();
    private readonly string _path = Path.Combine(folder, FileName);
    private readonly SharedFile _file = new(
        Path.Combine(folder, FileName),
        Path.Combine(folder, SettingsStore.LockName),
        HostRules.LongestFile,
        os,
        patience
    );

    private HostFile _current = new(
        HostList.Empty,
        HostFileState.Usable,
        Path.Combine(folder, FileName)
    );

    /// <summary>What <see cref="_current"/> was read from; null without a file.</summary>
    private byte[]? _content;

    /// <summary>Changes with each list, so that a reading that took longer does not bring an older one back.</summary>
    private int _generation;

    /// <summary>Counts the readings that another account could have changed.</summary>
    private int _findings;

    /// <summary>The last of them, or 0 once the user has checked the hosts.</summary>
    private int _unchecked;

    /// <summary>What the last reading or change gave.</summary>
    public HostFile Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>Reads the file. Blocking.</summary>
    /// <returns>False when it is as it was.</returns>
    public bool Load()
    {
        int generation;
        lock (_lock)
        {
            generation = _generation;
        }
        var (file, content) = Read(_file.Read);
        bool isFinding;
        lock (_lock)
        {
            if (generation != _generation || IsSame(file, content))
            {
                return false;
            }
            isFinding = Show(file, content, isOwn: false);
        }
        LogWriters(file, isFinding);
        Log(file);
        return true;
    }

    /// <summary>Takes note that the user has checked the hosts. A finding that is newer stays.</summary>
    /// <param name="finding">The <see cref="HostFile.Finding"/> that the user saw.</param>
    public void Check(int finding)
    {
        lock (_lock)
        {
            if (_unchecked == finding)
            {
                _unchecked = 0;
                _current = _current with { Finding = 0 };
            }
        }
    }

    /// <summary>Changes the list as the file has it now: another program can have changed it.</summary>
    /// <param name="change">Makes the new list. It must not take longer than another program waits for the lock.</param>
    public Task<HostSave> UpdateAsync(Func<HostList, HostChange> change) =>
        HoldAsync(async held =>
        {
            var (file, content) = await ReadAsync(held).ConfigureAwait(false);
            // Before the save, which makes the file safe and replaces what others wrote.
            Publish(file, content);
            if (file.State != HostFileState.Usable)
            {
                return HostSave.Unusable;
            }
            var (list, result) = change(file.List);
            if (list is null)
            {
                return result;
            }
            return await WriteAsync(held, list).ConfigureAwait(false);
        });

    /// <summary>
    /// Gives a damaged file another name and begins an empty list. A file that can be used again, or that a newer version
    /// wrote, stays and is shown.
    /// </summary>
    /// <returns>False when the file cannot be renamed.</returns>
    public async Task<bool> StartNewAsync() =>
        await HoldAsync(async held =>
            {
                var (file, content) = await ReadAsync(held).ConfigureAwait(false);
                Publish(file, content);
                if (file.State == HostFileState.Damaged)
                {
                    log.LogInformation("{File} is now {Copy}", _path, held.SetAside());
                    Publish(new HostFile(HostList.Empty, HostFileState.Usable, _path), null);
                }
                return HostSave.Saved;
            })
            .ConfigureAwait(false) == HostSave.Saved;

    private async Task<HostSave> HoldAsync(Func<SharedFile.HeldFile, Task<HostSave>> change)
    {
        try
        {
            // Not canceled at the exit: the wait for the lock is shorter than that for the workers.
            return await _file.HoldAsync(change, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Cannot save {File}: {Reason}", _path, e.Message);
            return HostSave.Failed;
        }
    }

    private async Task<HostSave> WriteAsync(SharedFile.HeldFile held, HostList list)
    {
        var text = HostsJson.Write(list);
        var content = Encoding.UTF8.GetBytes(text);
        if (
            list.Hosts.Count > HostRules.MostHosts
            || list.Groups.Count > HostRules.MostGroups
            || content.Length > HostRules.LongestFile
        )
        {
            return HostSave.Full;
        }
        held.Write(text);
        var (writers, doubt) = await WritersAsync(held).ConfigureAwait(false);
        Publish(
            new HostFile(list, HostFileState.Usable, _path) { Writers = writers, Doubt = doubt },
            content,
            isOwn: true
        );
        return HostSave.Saved;
    }

    /// <summary>
    /// Asks again after a save. The new file is for the user's account only, but not on a drive without access rights.
    /// </summary>
    private static async Task<(OtherWriters?, string?)> WritersAsync(SharedFile.HeldFile held)
    {
        try
        {
            return await held.ReadAsync().ConfigureAwait(false) is { } found
                ? (found.Writers, found.Doubt)
                : (OtherWriters.None, null);
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The list is saved all the same.
            return (null, e.Message);
        }
    }

    private async Task<(HostFile File, byte[]? Content)> ReadAsync(SharedFile.HeldFile held)
    {
        SharedContent? read = null;
        try
        {
            read = await held.ReadAsync().ConfigureAwait(false);
        }
        catch (InvalidDataException e)
        {
            return Read(() => throw e);
        }
        return Read(() => read);
    }

    private (HostFile File, byte[]? Content) Read(Func<SharedContent?> read)
    {
        byte[]? content = null;
        var empty = new HostFile(HostList.Empty, HostFileState.Usable, _path);
        try
        {
            if (read() is not { } found)
            {
                return (empty, null);
            }
            empty = empty with { Writers = found.Writers, Doubt = found.Doubt };
            content = found.Bytes.ToArray();
            var list = HostsJson.Read(found.Bytes, names.Add);
            return (empty with { List = list }, content);
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.LogWarning("Cannot use {File}: {Reason}", _path, e.Message);
            var state = e is NewerSettingsException ? HostFileState.Newer : HostFileState.Damaged;
            return (empty with { State = state }, content);
        }
    }

    private bool IsSame(HostFile file, byte[]? content) =>
        file.State == _current.State
        && file.Writers == _current.Writers
        && (
            content is null
                ? _content is null
                : _content is { } before && before.AsSpan().SequenceEqual(content)
        );

    private void Publish(HostFile file, byte[]? content, bool isOwn = false)
    {
        bool isFinding;
        lock (_lock)
        {
            isFinding = Show(file, content, isOwn);
        }
        LogWriters(file, isFinding);
    }

    /// <summary>Call it under the lock.</summary>
    /// <param name="file">The file.</param>
    /// <param name="content">What it holds.</param>
    /// <param name="isOwn">Whether this program wrote the content, so that only other rights are a finding.</param>
    /// <returns>True for a new finding: others can write the file, and it or its rights are not as they were.</returns>
    private bool Show(HostFile file, byte[]? content, bool isOwn)
    {
        var isFinding =
            file.Writers != OtherWriters.None
            && (isOwn ? file.Writers != _current.Writers : !IsSame(file, content));
        if (isFinding)
        {
            _unchecked = ++_findings;
        }
        _current = file with { Finding = _unchecked };
        _content = content;
        _generation++;
        return isFinding;
    }

    private void LogWriters(HostFile file, bool isFinding)
    {
        if (!isFinding)
        {
            return;
        }
        if (file.Writers is null)
        {
            log.LogWarning("Cannot tell who can write {File}: {Reason}", _path, file.Doubt);
        }
        else
        {
            log.LogWarning("Other accounts can write {File}", _path);
        }
    }

    private void Log(HostFile file)
    {
        var list = file.List;
        if (file.State != HostFileState.Usable)
        {
            return;
        }
        log.LogInformation("{File}: {List}", _path, list.ToString());
        foreach (var (host, index) in list.Hosts.Select((host, index) => (host, index)))
        {
            if (list.FlawsOf(host) is not HostFlaws.None and var flaws)
            {
                log.LogWarning(
                    "{File}: host {Number} is not used: {Flaws}",
                    _path,
                    index + 1,
                    flaws
                );
            }
        }
        foreach (var (group, index) in list.Groups.Select((group, index) => (group, index)))
        {
            if (group.Flaws != HostFlaws.None)
            {
                log.LogWarning(
                    "{File}: group {Number} is not used: {Flaws}",
                    _path,
                    index + 1,
                    group.Flaws
                );
            }
        }
        var kept =
            list.Kept.Count
            + list.Groups.Sum(group => group.Kept.Count + group.Settings.Kept.Count)
            + list.Hosts.Sum(host => host.Kept.Count + host.Settings.Kept.Count);
        if (kept > 0)
        {
            log.LogInformation("{File}: {Count} keys have no effect in this version", _path, kept);
        }
    }
}
