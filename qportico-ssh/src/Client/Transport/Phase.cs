using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>How far a connection is, which decides what the host may send.</summary>
internal enum Phase
{
    /// <summary>The first key exchange, until it is known whether it is strict, or when it is not.</summary>
    FirstExchange,

    /// <summary>The first key exchange after the host's <c>KEXINIT</c> has made it strict.</summary>
    StrictExchange,

    /// <summary>Protected, before the login has succeeded.</summary>
    Login,

    /// <summary>Logged in.</summary>
    Open,

    /// <summary>A later key exchange, after the host's <c>KEXINIT</c>.</summary>
    NewExchange,
}

/// <summary>The one place that says which message a host may send when.</summary>
internal static class Phases
{
    /// <summary>
    /// Whether the host may send a message of this type now. One that is not allowed ends the
    /// connection. How often it may come is up to the code that expects it.
    /// </summary>
    /// <remarks>
    /// After the login a type no document we follow has is allowed too: it gets
    /// <c>UNIMPLEMENTED</c> as its answer (RFC 4253 Sec 11.4).
    /// </remarks>
    internal static bool Allows(this Phase phase, byte type) =>
        phase switch
        {
            Phase.FirstExchange => IsGeneric(type)
                || type
                    is MessageType.KeyExchangeInit
                        or MessageType.ExchangeReply
                        or MessageType.NewKeys,
            Phase.StrictExchange => type
                is MessageType.Disconnect
                    or MessageType.ExchangeReply
                    or MessageType.NewKeys,
            Phase.Login => IsGeneric(type)
                || type
                    is MessageType.ServiceAccept
                        or MessageType.ExtensionInfo
                        or MessageType.KeyExchangeInit
                        or MessageType.LoginFailure
                        or MessageType.LoginSuccess
                        or MessageType.Banner
                        or MessageType.PublicKeyOk
                        or MessageType.KerberosToken
                        or MessageType.KerberosError
                        or MessageType.KerberosErrorToken,
            Phase.Open => IsGeneric(type)
                || type == MessageType.KeyExchangeInit
                || IsConnection(type)
                || !IsKnown(type),
            Phase.NewExchange => IsGeneric(type)
                || type is MessageType.ExchangeReply or MessageType.NewKeys,
            _ => false,
        };

    /// <summary><c>DISCONNECT</c>, <c>IGNORE</c>, <c>UNIMPLEMENTED</c> and <c>DEBUG</c>.</summary>
    private static bool IsGeneric(byte type) =>
        type is >= MessageType.Disconnect and <= MessageType.Debug;

    private static bool IsConnection(byte type) =>
        type
            is (>= MessageType.GlobalRequest and <= MessageType.RequestFailure)
                or (>= MessageType.ChannelOpen and <= MessageType.ChannelFailure);

    /// <summary>Whether a type has a meaning, or is in the range of a key exchange (20 to 49).</summary>
    private static bool IsKnown(byte type) =>
        type
            is (>= MessageType.Disconnect and <= MessageType.ExtensionInfo)
                or (>= MessageType.KeyExchangeInit and < MessageType.LoginRequest)
                or (>= MessageType.LoginRequest and <= MessageType.Banner)
                or MessageType.PublicKeyOk
                or MessageType.QuestionResponse
                or (>= 63 and <= MessageType.KerberosMic)
        || IsConnection(type);
}
