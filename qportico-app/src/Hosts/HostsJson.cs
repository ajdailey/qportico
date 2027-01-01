using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QPortico.App.Config;

namespace QPortico.App.Hosts;

/// <summary>
/// The content of <c>hosts.json</c>. A damaged entry leaves the others usable and goes back as it was. A message names a
/// place, never a value or the name of an unknown key: either can be a secret put into the wrong line.
/// </summary>
internal static class HostsJson
{
    private const int _version = 1;
    private const int _deepest = 16;

    private static readonly JsonWriterOptions _written = new() { Indented = true, NewLine = "\n" };

    /// <summary>How a file of the program is read.</summary>
    internal static JsonDocumentOptions Options { get; } =
        new() { MaxDepth = _deepest, AllowDuplicateProperties = false };

    /// <summary>Reads the whole file.</summary>
    /// <param name="bytes">Its content.</param>
    /// <param name="user">Gets each user name, also a damaged one, before anything else can show it.</param>
    /// <exception cref="InvalidDataException">It cannot be used.</exception>
    /// <exception cref="NewerSettingsException">A newer version wrote it.</exception>
    internal static HostList Read(ReadOnlyMemory<byte> bytes, Action<string> user)
    {
        using var document = Open(bytes, _version);
        try
        {
            var groups = List(document.RootElement, "groups", HostRules.MostGroups);
            var hosts = List(document.RootElement, "hosts", HostRules.MostHosts);
            return new HostList(
                Entries(groups, (entry, id) => entry.Group(id), group => group.Id, user),
                Entries(hosts, (entry, id) => entry.Host(id), host => host.Id, user)
            )
            {
                Kept = KeptKeys.Of([
                    .. document
                        .RootElement.EnumerateObject()
                        .Where(each => each.Name is not ("version" or "groups" or "hosts")),
                ]),
            };
        }
        catch (InvalidOperationException)
        {
            // Half of a pair of UTF-16 units in the name of a key.
            throw new InvalidDataException("a key is no text");
        }
    }

    /// <summary>Opens a file of the program and checks its version.</summary>
    /// <param name="bytes">Its content.</param>
    /// <param name="version">The version that can be read.</param>
    /// <inheritdoc cref="Read" path="/exception"/>
    internal static JsonDocument Open(ReadOnlyMemory<byte> bytes, int version)
    {
        // An editor can put the mark there.
        bytes = bytes.Span.StartsWith(Encoding.UTF8.Preamble)
            ? bytes[Encoding.UTF8.Preamble.Length..]
            : bytes;
        JsonDocument document;
        try
        {
            // The parser does not look at the bytes of a value.
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(bytes.Span);
            document = JsonDocument.Parse(bytes, Options);
        }
        catch (JsonException e)
        {
            // The message of the exception quotes the file.
            throw new InvalidDataException(
                e.LineNumber is { } line ? $"line {line + 1} is damaged" : "it is damaged"
            );
        }
        catch (Exception e) when (e is DecoderFallbackException or InvalidOperationException)
        {
            throw new InvalidDataException("it is no text in UTF-8");
        }
        try
        {
            if (
                document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("version", out var stated)
                || stated.ValueKind != JsonValueKind.Number
                || !stated.TryGetInt32(out var number)
                || number < 1
            )
            {
                throw new InvalidDataException("it has no version");
            }
            return number <= version ? document : throw new NewerSettingsException();
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <summary>Returns the content of the file.</summary>
    internal static string Write(HostList list) =>
        Text(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", _version);
            writer.WriteStartArray("groups");
            foreach (var group in list.Groups)
            {
                HostEntry.Write(writer, group);
            }
            writer.WriteEndArray();
            writer.WriteStartArray("hosts");
            foreach (var host in list.Hosts)
            {
                HostEntry.Write(writer, host);
            }
            writer.WriteEndArray();
            list.Kept.Write(writer);
            writer.WriteEndObject();
        }) + "\n";

    /// <summary>Returns what a writer wrote.</summary>
    internal static string Text(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, _written))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private static IReadOnlyList<JsonElement> List(JsonElement root, string name, int most)
    {
        if (!root.TryGetProperty(name, out var list))
        {
            return [];
        }
        if (list.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"\"{name}\" is no list");
        }
        return list.GetArrayLength() <= most
            ? [.. list.EnumerateArray()]
            : throw new InvalidDataException($"\"{name}\" has more than {most} entries");
    }

    private static List<T> Entries<T>(
        IReadOnlyList<JsonElement> elements,
        Func<HostEntry, string, T> read,
        Func<T, string> id,
        Action<string> user
    )
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        List<T> entries = [];
        foreach (var element in elements)
        {
            var entry = new HostEntry(element, user);
            // One that has none, or that of an entry before it, gets the same one each time the file is read.
            var own = entry.Id ?? "";
            for (var more = 0; own.Length == 0 || !used.Add(own); more++)
            {
                own = Convert.ToHexStringLower(
                    SHA256.HashData(Encoding.UTF8.GetBytes($"{more} {element.GetRawText()}"))
                )[..16];
            }
            entries.Add(read(entry, own));
        }
        return entries;
    }
}
