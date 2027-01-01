using QPortico.Core.Util.Os;

namespace QPortico.Core.IO;

/// <summary>What <see cref="SharedFile"/> read.</summary>
/// <param name="Bytes">The content.</param>
/// <param name="Writers">Who else could have written it; null when the system does not say.</param>
/// <param name="Doubt">Why the system does not say, or null.</param>
public sealed record SharedContent(
    ReadOnlyMemory<byte> Bytes,
    OtherWriters? Writers,
    string? Doubt = null
)
{
    /// <summary>Whether nobody else could have written it.</summary>
    public bool IsOwn => Writers == OtherWriters.None;

    /// <summary>Reads the content as text: UTF-8, unless it starts with another mark.</summary>
    public string ToText()
    {
        using var reader = new StreamReader(new MemoryStream(Bytes.ToArray()));
        return reader.ReadToEnd();
    }
}
