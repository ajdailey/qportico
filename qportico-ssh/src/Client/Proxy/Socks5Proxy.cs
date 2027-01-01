using System.Buffers.Binary;
using System.Text;
using QPortico.Core.Security;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>Asks a SOCKS 5 proxy for a connection (RFC 1928), with a password where it wants one (RFC 1929).</summary>
internal static class Socks5Proxy
{
    private const byte _version = 5;
    private const byte _noLogin = 0;
    private const byte _byPassword = 2;
    private const byte _none = 0xFF;
    private const byte _connect = 1;
    private const byte _version4 = 1;
    private const byte _name = 3;
    private const byte _version6 = 4;

    /// <summary>The most bytes of a password; it has at least one.</summary>
    internal const int LongestPassword = 255;

    /// <inheritdoc cref="HttpProxy.ConnectAsync"/>
    /// <exception cref="ProtocolException">The answer is not one of SOCKS 5.</exception>
    internal static async Task<ProxyReply> ConnectAsync(
        ProxyStream stream,
        ProxyDestination host,
        string? user,
        SecretText? password
    )
    {
        byte[] greeting = user is null
            ? [_version, 1, _noLogin]
            : [_version, 2, _noLogin, _byPassword];
        await stream.SendAsync(greeting).ConfigureAwait(false);
        var chosen = await stream.ReadAsync(2).ConfigureAwait(false);
        Require(chosen[0] == _version);
        switch (chosen[1])
        {
            case _noLogin:
                break;
            case _byPassword when user is not null:
                if (
                    password is null
                    || !await LogInAsync(stream, user, password).ConfigureAwait(false)
                )
                {
                    return new(ProxyResult.WantsPassword);
                }
                break;
            case _none:
                // Without a user name it was not told that there can be a password.
                return new(
                    user is null ? ProxyResult.WantsPassword : ProxyResult.WantsOtherLogin,
                    _none
                );
            default:
                throw new ProtocolException("The proxy chose a login that was not offered.");
        }
        await stream.SendAsync(Write(host)).ConfigureAwait(false);
        var reply = await stream.ReadAsync(2).ConfigureAwait(false);
        Require(reply[0] == _version);
        if (reply[1] != 0)
        {
            return new(ProxyResult.Refused, reply[1]);
        }
        // The address the proxy uses: of no interest, and in front of what the host sends.
        var kind = (await stream.ReadAsync(2).ConfigureAwait(false))[1];
        var length = kind switch
        {
            _version4 => 4,
            _version6 => 16,
            _name => (await stream.ReadAsync(1).ConfigureAwait(false))[0],
            _ => throw new ProtocolException("The proxy's address is of an unknown kind."),
        };
        await stream.ReadAsync(length + 2).ConfigureAwait(false);
        return new(ProxyResult.Connected);
    }

    private static async Task<bool> LogInAsync(ProxyStream stream, string user, SecretText password)
    {
        var length = Encoding.UTF8.GetByteCount(password.Span);
        if (length is 0 or > LongestPassword)
        {
            throw new ArgumentException("The password is empty or too long.", nameof(password));
        }
        var name = Encoding.UTF8.GetBytes(user);
        using var request = new Secret(3 + name.Length + length);
        request.Span[0] = 1;
        request.Span[1] = (byte)name.Length;
        name.CopyTo(request.Span[2..]);
        request.Span[2 + name.Length] = (byte)length;
        Encoding.UTF8.GetBytes(password.Span, request.Span[(3 + name.Length)..]);
        await stream.SendAsync(request.Array).ConfigureAwait(false);
        var answer = await stream.ReadAsync(2).ConfigureAwait(false);
        Require(answer[0] == 1);
        return answer[1] == 0;
    }

    private static byte[] Write(ProxyDestination host)
    {
        var port = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(port, (ushort)host.Port);
        byte[] address = host.Address is { } known
            ? [host.IsVersion6 ? _version6 : _version4, .. known.GetAddressBytes()]
            : [_name, (byte)host.Name.Length, .. Encoding.ASCII.GetBytes(host.Name)];
        return [_version, _connect, 0, .. address, .. port];
    }

    private static void Require(bool isRight)
    {
        if (!isRight)
        {
            throw new ProtocolException("The proxy's answer is not one of SOCKS 5.");
        }
    }
}
