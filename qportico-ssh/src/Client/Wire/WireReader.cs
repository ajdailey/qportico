using System.Buffers.Binary;
using System.Text;
using QPortico.Core.Util;

namespace QPortico.Ssh.Client.Wire;

/// <summary>
/// Reads the SSH types (RFC 4251 Sec 5) from untrusted bytes. Each read checks its bound before it
/// takes anything, and throws <see cref="ProtocolException"/>.
/// </summary>
internal ref struct WireReader(ReadOnlySpan<byte> data)
{
    /// <summary>Takes the place of an unsafe character.</summary>
    private const char _unsafe = '\uFFFD';

    private ReadOnlySpan<byte> _rest = data;

    internal readonly int Remaining => _rest.Length;

    internal byte ReadByte() => ReadBytes(1)[0];

    /// <summary>Every value but 0 is true.</summary>
    internal bool ReadBoolean() => ReadByte() != 0;

    internal uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(sizeof(uint)));

    internal ulong ReadUInt64() => BinaryPrimitives.ReadUInt64BigEndian(ReadBytes(sizeof(ulong)));

    internal ReadOnlySpan<byte> ReadBytes(int count)
    {
        if (count > _rest.Length)
        {
            throw new ProtocolException("A message ends too early.");
        }
        var value = _rest[..count];
        _rest = _rest[count..];
        return value;
    }

    /// <summary>Takes everything that is left.</summary>
    internal ReadOnlySpan<byte> ReadRest() => ReadBytes(_rest.Length);

    /// <summary>Reads a string of bytes; the result points into the message.</summary>
    /// <param name="limit">The most bytes it can have.</param>
    internal ReadOnlySpan<byte> ReadString(int limit = WireLimits.Packet)
    {
        var length = ReadUInt32();
        return length > (uint)limit
            ? throw new ProtocolException($"A string has {length} bytes, more than {limit}.")
            : ReadBytes((int)length);
    }

    /// <summary>Reads an algorithm, method or request name.</summary>
    internal string ReadName() => Name(ReadString(WireLimits.Name));

    /// <summary>Reads names separated by commas; an empty list is allowed, an empty name is not.</summary>
    internal string[] ReadNameList() => NameList(ReadString(WireLimits.NameList));

    /// <summary>Reads text for a person: cleaned, and cut after a number of characters.</summary>
    internal string ReadText(int keep = WireLimits.Text) => Clean(ReadString(), keep);

    /// <summary>Skips a language tag.</summary>
    internal void SkipLanguage() => ReadString();

    /// <summary>Reads a number that is not negative, in its shortest form.</summary>
    /// <returns>Its bytes without the zero byte in front; empty for zero.</returns>
    internal ReadOnlySpan<byte> ReadNumber() => Number(ReadString(WireLimits.Number));

    /// <summary>Requires that nothing is left.</summary>
    internal readonly void End()
    {
        if (!_rest.IsEmpty)
        {
            throw new ProtocolException($"{_rest.Length} bytes follow the end of a message.");
        }
    }

    /// <summary>Cleans text of several lines from the host; tabs and line ends stay.</summary>
    /// <param name="value">UTF-8; what is not becomes U+FFFD, as do unsafe characters.</param>
    /// <param name="keep">The most characters to return.</param>
    internal static string Clean(ReadOnlySpan<byte> value, int keep)
    {
        // A character has at most four bytes, so the rest cannot be part of the result.
        value = value[..(int)Math.Min(value.Length, 4L * keep)];
        return HostText.Clean(
            Encoding.UTF8.GetString(value),
            new(keep, Lines: true, Replacement: _unsafe)
        );
    }

    /// <summary>Cleans text for one line of a log; tabs and line ends are replaced too.</summary>
    internal static string CleanLine(string value, int keep) =>
        HostText.Clean(value, new(keep, Replacement: _unsafe));

    /// <summary>Reads the contents of a name list, for one inside another value.</summary>
    internal static string[] NameList(ReadOnlySpan<byte> value)
    {
        if (value.Length > WireLimits.NameList)
        {
            throw new ProtocolException("A list of names is too long.");
        }
        if (value.IsEmpty)
        {
            return [];
        }
        var count = value.Count((byte)',') + 1;
        if (count > WireLimits.NamesInList)
        {
            throw new ProtocolException($"A list has {count} names.");
        }
        var names = new string[count];
        var next = 0;
        foreach (var range in value.Split((byte)','))
        {
            names[next++] = Name(value[range]);
        }
        return names;
    }

    /// <summary>Checks the contents of an <c>mpint</c> and removes the zero byte in front.</summary>
    internal static ReadOnlySpan<byte> Number(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty)
        {
            return value;
        }
        if (value[0] >= 0x80)
        {
            throw new ProtocolException("A number is negative.");
        }
        if (value[0] != 0)
        {
            return value;
        }
        return value.Length > 1 && value[1] >= 0x80
            ? value[1..]
            : throw new ProtocolException("A number is not in its shortest form.");
    }

    private static string Name(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty || value.Length > WireLimits.Name)
        {
            throw new ProtocolException($"A name has {value.Length} characters.");
        }
        return value.ContainsAnyExceptInRange((byte)'!', (byte)'~') || value.Contains((byte)',')
            ? throw new ProtocolException("A name has a character that is not allowed.")
            : Encoding.ASCII.GetString(value);
    }
}
