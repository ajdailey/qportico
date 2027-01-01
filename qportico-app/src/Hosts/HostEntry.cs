using System.Text.Json;
using QPortico.App.Connection;

namespace QPortico.App.Hosts;

/// <summary>
/// One entry of <c>hosts.json</c>. A value of the wrong type or over a limit gives a flaw and leaves the rest readable.
/// </summary>
/// <param name="element">The entry.</param>
/// <param name="user">Gets its user name, also a damaged one.</param>
internal sealed class HostEntry(JsonElement element, Action<string> user)
{
    private const string _ssh = "ssh";

    private HostFlaws _flaws;

    /// <summary>The id; null when it is missing or refused.</summary>
    internal string? Id { get; } =
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("id", out var id)
        && Text(id) is { } text
        && HostRules.IsId(text)
            ? text
            : null;

    /// <summary>Reads a host.</summary>
    /// <param name="id">The id it gets.</param>
    internal SavedHost Host(string id)
    {
        var (name, address, kind, group) = ("", "", _ssh, (string?)null);
        var isFavorite = false;
        var settings = new HostSettings();
        List<JsonProperty> kept = [];
        foreach (var each in Properties())
        {
            switch (each.Name)
            {
                case "id":
                    break;
                case "kind":
                    kind = Text(each.Value) ?? "";
                    break;
                case "name":
                    name = Text(each.Value) ?? "";
                    break;
                case "address":
                    address = Text(each.Value) ?? "";
                    break;
                case "group":
                    group = Text(each.Value) is { } text && HostRules.IsId(text) ? text : null;
                    Require(group is not null, HostFlaws.Group);
                    break;
                case "favorite":
                    isFavorite = each.Value.ValueKind == JsonValueKind.True;
                    Require(
                        each.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                        HostFlaws.Other
                    );
                    break;
                case "settings":
                    settings = Settings(each.Value);
                    break;
                default:
                    kept.Add(each);
                    break;
            }
        }
        Require(kind == _ssh, HostFlaws.Kind);
        Require(HostRules.CheckName(name) == NameProblem.None, HostFlaws.Name);
        Require(HostRules.IsAddress(address), HostFlaws.Address);
        return new SavedHost(id, name, address)
        {
            GroupId = group,
            IsFavorite = isFavorite,
            Settings = settings,
            Flaws = _flaws,
            Kept = KeptKeys.Of(kept),
            Entry = _flaws == HostFlaws.None ? null : element.GetRawText(),
        };
    }

    /// <summary>Reads a group.</summary>
    /// <param name="id">The id it gets.</param>
    internal HostGroup Group(string id)
    {
        var name = "";
        var settings = new HostSettings();
        List<JsonProperty> kept = [];
        foreach (var each in Properties())
        {
            switch (each.Name)
            {
                case "id":
                    break;
                case "name":
                    name = Text(each.Value) ?? "";
                    break;
                case "settings":
                    settings = Settings(each.Value);
                    break;
                default:
                    kept.Add(each);
                    break;
            }
        }
        Require(HostRules.CheckName(name) == NameProblem.None, HostFlaws.Name);
        return new HostGroup(id, name)
        {
            Settings = settings,
            Flaws = _flaws,
            Kept = KeptKeys.Of(kept),
            Entry = _flaws == HostFlaws.None ? null : element.GetRawText(),
        };
    }

    /// <summary>Writes a host.</summary>
    internal static void Write(Utf8JsonWriter writer, SavedHost host)
    {
        if (host.Entry is { } entry)
        {
            writer.WriteRawValue(entry);
            return;
        }
        writer.WriteStartObject();
        writer.WriteString("id", host.Id);
        writer.WriteString("kind", _ssh);
        writer.WriteString("name", host.Name);
        writer.WriteString("address", host.Address);
        if (host.GroupId is { } group)
        {
            writer.WriteString("group", group);
        }
        if (host.IsFavorite)
        {
            writer.WriteBoolean("favorite", true);
        }
        Write(writer, host.Settings);
        host.Kept.Write(writer);
        writer.WriteEndObject();
    }

    /// <summary>Writes a group.</summary>
    internal static void Write(Utf8JsonWriter writer, HostGroup group)
    {
        if (group.Entry is { } entry)
        {
            writer.WriteRawValue(entry);
            return;
        }
        writer.WriteStartObject();
        writer.WriteString("id", group.Id);
        writer.WriteString("name", group.Name);
        Write(writer, group.Settings);
        group.Kept.Write(writer);
        writer.WriteEndObject();
    }

    /// <summary>Returns a text; null for another value, or one that is no text in UTF-16.</summary>
    internal static string? Text(JsonElement value)
    {
        try
        {
            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (InvalidOperationException)
        {
            // Half of a pair of UTF-16 units. The caller marks the value as damaged.
            return null;
        }
    }

    /// <summary>Returns a port; null for another value.</summary>
    internal static int? Port(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var port)
        && Destination.IsPort(port)
            ? port
            : null;

    private static void Write(Utf8JsonWriter writer, HostSettings settings)
    {
        if (settings == new HostSettings())
        {
            return;
        }
        writer.WriteStartObject("settings");
        if (settings.User is { } user)
        {
            writer.WriteString("user", user);
        }
        if (settings.Port is { } port)
        {
            writer.WriteNumber("port", port);
        }
        settings.Kept.Write(writer);
        writer.WriteEndObject();
    }

    private HostSettings Settings(JsonElement value)
    {
        List<JsonProperty> kept = [];
        string? name = null;
        int? port = null;
        foreach (var each in Properties(value))
        {
            switch (each.Name)
            {
                case "user":
                    name = Text(each.Value) ?? "";
                    user(name);
                    Require(HostRules.IsUser(name), HostFlaws.User);
                    break;
                case "port":
                    port = Port(each.Value);
                    Require(port is not null, HostFlaws.Port);
                    break;
                default:
                    kept.Add(each);
                    break;
            }
        }
        return new HostSettings(name, port) { Kept = KeptKeys.Of(kept) };
    }

    private JsonProperty[] Properties() => Properties(element);

    private JsonProperty[] Properties(JsonElement value)
    {
        Require(value.ValueKind == JsonValueKind.Object, HostFlaws.Other);
        return value.ValueKind == JsonValueKind.Object ? [.. value.EnumerateObject()] : [];
    }

    private void Require(bool isRight, HostFlaws flaw) => _flaws |= isRight ? HostFlaws.None : flaw;
}
