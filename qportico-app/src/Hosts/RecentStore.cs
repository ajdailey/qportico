using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.Core.IO;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.App.Hosts;

/// <summary>
/// Reads and writes <c>recent.json</c>, which several running programs can change. A damaged file is replaced, since it
/// holds nothing that the user wrote. Callable from any thread.
/// </summary>
/// <param name="folder">The settings folder.</param>
/// <param name="os">Opens and replaces the file.</param>
/// <param name="log">Receives what could not be read or written, without a name.</param>
/// <param name="names">Hides user names in the log that can hold a password.</param>
/// <param name="patience">The longest wait for another program that saves; null for the usual one.</param>
public sealed class RecentStore(
    string folder,
    OsTraits os,
    ILogger log,
    SecretNames names,
    TimeSpan? patience = null
)
{
    /// <summary>The file's name.</summary>
    public const string FileName = "recent.json";

    private const int _version = 1;
    private const int _longest = 256 * 1024;

    private readonly string _path = Path.Combine(folder, FileName);
    private readonly SharedFile _file = new(
        Path.Combine(folder, FileName),
        Path.Combine(folder, SettingsStore.LockName),
        _longest,
        os,
        patience
    );

    private volatile IReadOnlyList<RecentHost> _current = [];

    /// <summary>What the last reading or change gave.</summary>
    public IReadOnlyList<RecentHost> Current => _current;

    /// <summary>Reads the file. Blocking.</summary>
    public void Load()
    {
        try
        {
            _current = Parse(_file.Read());
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.LogWarning("Cannot read {File}: {Reason}", _path, e.Message);
            _current = [];
        }
    }

    /// <summary>Changes the entries as the file has them now. Without one left, the file goes.</summary>
    /// <param name="change">Returns the new entries.</param>
    /// <returns>False when it could not be written.</returns>
    public async Task<bool> UpdateAsync(
        Func<IReadOnlyList<RecentHost>, IReadOnlyList<RecentHost>> change
    )
    {
        try
        {
            return await _file
                .HoldAsync(
                    async held =>
                    {
                        var before = await ReadAsync(held).ConfigureAwait(false);
                        var after = change(before);
                        if (after.Count == 0)
                        {
                            held.Delete();
                        }
                        else if (!after.SequenceEqual(before))
                        {
                            held.Write(Write(after));
                        }
                        _current = after;
                        return true;
                    },
                    // Not canceled at the exit: the wait for the lock is shorter than that for the workers.
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Cannot change {File}: {Reason}", _path, e.Message);
            return false;
        }
    }

    private async Task<IReadOnlyList<RecentHost>> ReadAsync(SharedFile.HeldFile held)
    {
        try
        {
            return Parse(await held.ReadAsync().ConfigureAwait(false));
        }
        catch (InvalidDataException e)
        {
            log.LogWarning("Replacing {File}: {Reason}", _path, e.Message);
            return [];
        }
    }

    private List<RecentHost> Parse(SharedContent? content)
    {
        if (content is null)
        {
            return [];
        }
        using var document = HostsJson.Open(content.Bytes, _version);
        if (
            !document.RootElement.TryGetProperty("hosts", out var hosts)
            || hosts.ValueKind != JsonValueKind.Array
        )
        {
            throw new InvalidDataException("it has no list");
        }
        return
        [
            .. hosts
                .EnumerateArray()
                .Where(each => each.ValueKind == JsonValueKind.Object)
                .Select(Entry)
                .OfType<RecentHost>()
                .Take(RecentHosts.Most),
        ];
    }

    /// <summary>Reads an entry; null for a damaged one, which is left out.</summary>
    private RecentHost? Entry(JsonElement entry)
    {
        var host = Text(entry, "host");
        var user = Text(entry, "user");
        names.Add(user ?? "");
        var id = Text(entry, "id");
        int? port = entry.TryGetProperty("port", out var number)
            ? HostEntry.Port(number) ?? 0
            : null;
        return
            host is not null
            && HostRules.IsAddress(host)
            && (user is null || HostRules.IsUser(user))
            && (id is null || HostRules.IsId(id))
            && port != 0
            && DateTimeOffset.TryParseExact(
                Text(entry, "time"),
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var time
            )
            ? new RecentHost(new Destination(host, user, port), id, time)
            : null;
    }

    private static string? Text(JsonElement entry, string key) =>
        entry.TryGetProperty(key, out var value) ? HostEntry.Text(value) ?? "" : null;

    private static string Write(IReadOnlyList<RecentHost> hosts) =>
        HostsJson.Text(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", _version);
            writer.WriteStartArray("hosts");
            foreach (var host in hosts)
            {
                writer.WriteStartObject();
                writer.WriteString("host", host.Typed.Host);
                if (host.Typed.User is { } user)
                {
                    writer.WriteString("user", user);
                }
                if (host.Typed.Port is { } port)
                {
                    writer.WriteNumber("port", port);
                }
                if (host.HostId is { } id)
                {
                    writer.WriteString("id", id);
                }
                writer.WriteString("time", host.Time.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }) + "\n";
}
