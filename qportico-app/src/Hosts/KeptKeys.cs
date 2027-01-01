using System.Text.Json;

namespace QPortico.App.Hosts;

/// <summary>
/// The keys of an object of <c>hosts.json</c> that this version does not know, as JSON. They have no effect and go back
/// into the file, so that an older version takes nothing from a newer one.
/// </summary>
/// <param name="Json">An object, or null without such keys.</param>
internal readonly record struct KeptKeys(string? Json)
{
    /// <summary>Makes it from the properties of an object.</summary>
    internal static KeptKeys Of(IReadOnlyCollection<JsonProperty> properties) =>
        properties.Count == 0
            ? default
            : new KeptKeys(
                HostsJson.Text(writer =>
                {
                    writer.WriteStartObject();
                    Write(writer, properties);
                    writer.WriteEndObject();
                })
            );

    /// <summary>The number of keys.</summary>
    internal int Count
    {
        get
        {
            if (Json is null)
            {
                return 0;
            }
            using var document = Parse(Json);
            return document.RootElement.GetPropertyCount();
        }
    }

    /// <summary>Returns these keys and those of a group that are not among them.</summary>
    internal KeptKeys Over(KeptKeys group)
    {
        if (Json is null || group.Json is null)
        {
            return Json is null ? group : this;
        }
        using var own = Parse(Json);
        using var others = Parse(group.Json);
        return Of([
            .. own.RootElement.EnumerateObject(),
            .. others
                .RootElement.EnumerateObject()
                .Where(other => !own.RootElement.TryGetProperty(other.Name, out _)),
        ]);
    }

    /// <summary>Writes the keys into the object that is open.</summary>
    internal void Write(Utf8JsonWriter writer)
    {
        if (Json is null)
        {
            return;
        }
        using var document = Parse(Json);
        Write(writer, [.. document.RootElement.EnumerateObject()]);
    }

    private static void Write(Utf8JsonWriter writer, IReadOnlyCollection<JsonProperty> properties)
    {
        foreach (var property in properties)
        {
            property.WriteTo(writer);
        }
    }

    private static JsonDocument Parse(string json) => JsonDocument.Parse(json, HostsJson.Options);
}
