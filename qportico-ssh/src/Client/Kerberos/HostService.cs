using System.Buffers;
using System.Formats.Asn1;
using System.Net;
using System.Text;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Kerberos;

/// <summary>
/// The Kerberos service of an SSH host, <c>host/name</c>, and the check that a token is for it. The system's
/// library can take the name from an unprotected DNS answer, which RFC 4462 Sec 7.1 forbids, and it does not
/// say so. The name is in the clear part of the ticket.
/// </summary>
internal static class HostService
{
    private const string _service = "host";

    private const int _longestName = 253;

    /// <summary>The longest name in a ticket that is read; only its first part would be shown.</summary>
    private const int _longestPart = 1_024;

    private const int _nameParts = 2;

    private static readonly SearchValues<char> _allowed = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_."
    );

    /// <summary>The number of a Kerberos request, behind the mechanism (RFC 4121 Sec 4.1).</summary>
    private static ReadOnlySpan<byte> RequestNumber => [0x01, 0x00];

    /// <summary>Returns the name for the service; null for an address, or a name no service can have.</summary>
    /// <param name="host">The host as the user named it.</param>
    internal static string? NameOf(string host)
    {
        var name = host.EndsWith('.') ? host[..^1] : host;
        return
            name.Length is > 0 and <= _longestName
            && !name.AsSpan().ContainsAnyExcept(_allowed)
            && !IPAddress.TryParse(name, out _)
            ? name
            : null;
    }

    /// <summary>The service's name as .NET takes it on every system.</summary>
    internal static string TargetOf(string name) => $"{_service}/{name}";

    /// <summary>Requires that a token is a Kerberos request with a ticket for the host's service.</summary>
    /// <param name="token">The initial token.</param>
    /// <param name="name">The host, from <see cref="NameOf"/>.</param>
    /// <exception cref="IOException">It is for another service, or nothing that can be read.</exception>
    internal static void Check(ReadOnlySpan<byte> token, string name)
    {
        string service;
        try
        {
            service = Read(token);
        }
        catch (AsnContentException e)
        {
            throw new IOException("The system's Kerberos token cannot be read.", e);
        }
        if (!service.Equals(TargetOf(name), StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(
                $"The ticket is for {ShownText.Of(service)} and not for {TargetOf(name)}. The system can take"
                    + " the name from DNS. Use the host's full name, or set dns_canonicalize_hostname = false"
                    + " in krb5.conf"
            );
        }
    }

    /// <summary>Reads the service in the ticket (RFC 4120 Sec 5.3, 5.5.1).</summary>
    private static string Read(ReadOnlySpan<byte> token)
    {
        var request = Open(token, Application(0));
        var mechanism = LoginRequests.KerberosMechanism;
        if (
            !request.StartsWith(mechanism) || !request[mechanism.Length..].StartsWith(RequestNumber)
        )
        {
            throw new AsnContentException("It is no Kerberos request.");
        }
        request = request[(mechanism.Length + RequestNumber.Length)..];
        var fields = Open(Open(request, Application(14)), Asn1Tag.Sequence);
        // The version, the type of message and the options.
        for (var i = 0; i < 3; i++)
        {
            Take(ref fields, Field(i));
        }
        var ticket = Open(Open(Take(ref fields, Field(3)), Application(1)), Asn1Tag.Sequence);
        // The version and the realm.
        Take(ref ticket, Field(0));
        Take(ref ticket, Field(1));
        var service = Open(Take(ref ticket, Field(2)), Asn1Tag.Sequence);
        Take(ref service, Field(0));
        var parts = Open(Take(ref service, Field(1)), Asn1Tag.Sequence);
        var names = new string[_nameParts];
        for (var i = 0; i < names.Length; i++)
        {
            var part = Take(ref parts, new Asn1Tag(UniversalTagNumber.GeneralString));
            // More than ASCII becomes a question mark, which no name of ours has.
            names[i] =
                part.Length <= _longestPart && !part.Contains((byte)'/')
                    ? Encoding.ASCII.GetString(part)
                    : throw new AsnContentException("A part of the service's name is not allowed.");
        }
        return parts.IsEmpty
            ? string.Join('/', names)
            : throw new AsnContentException("The service's name has too many parts.");
    }

    private static Asn1Tag Application(int number) => new(TagClass.Application, number, true);

    private static Asn1Tag Field(int number) => new(TagClass.ContextSpecific, number, true);

    /// <summary>Returns the contents of the one value that is there.</summary>
    private static ReadOnlySpan<byte> Open(ReadOnlySpan<byte> value, Asn1Tag tag)
    {
        var contents = Take(ref value, tag);
        return value.IsEmpty
            ? contents
            : throw new AsnContentException("Something follows the end of a value.");
    }

    /// <summary>Returns the contents of the first value and moves behind it.</summary>
    private static ReadOnlySpan<byte> Take(scoped ref ReadOnlySpan<byte> values, Asn1Tag expected)
    {
        var found = AsnDecoder.ReadEncodedValue(
            values,
            AsnEncodingRules.BER,
            out var offset,
            out var length,
            out var consumed
        );
        if (found != expected)
        {
            throw new AsnContentException($"It has {found} in place of {expected}.");
        }
        var contents = values.Slice(offset, length);
        values = values[consumed..];
        return contents;
    }
}
