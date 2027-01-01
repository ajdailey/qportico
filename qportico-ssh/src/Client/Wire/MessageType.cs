namespace QPortico.Ssh.Client.Wire;

/// <summary>The first byte of each message (RFC 4250 Sec 4.1.2 and the later documents).</summary>
internal static class MessageType
{
    internal const byte Disconnect = 1;
    internal const byte Ignore = 2;
    internal const byte Unimplemented = 3;
    internal const byte Debug = 4;
    internal const byte ServiceRequest = 5;
    internal const byte ServiceAccept = 6;
    internal const byte ExtensionInfo = 7;
    internal const byte KeyExchangeInit = 20;
    internal const byte NewKeys = 21;

    /// <summary>Our public value: the same number and form for every key exchange we offer.</summary>
    internal const byte ExchangeInit = 30;

    internal const byte ExchangeReply = 31;
    internal const byte LoginRequest = 50;
    internal const byte LoginFailure = 51;
    internal const byte LoginSuccess = 52;
    internal const byte Banner = 53;

    /// <summary>60 has four meanings; the login method in progress decides which.</summary>
    internal const byte PublicKeyOk = 60;

    internal const byte PasswordChangeRequest = 60;
    internal const byte QuestionRequest = 60;
    internal const byte QuestionResponse = 61;

    /// <summary>The host's choice of a mechanism (RFC 4462 Sec 5).</summary>
    internal const byte KerberosResponse = 60;

    internal const byte KerberosToken = 61;
    internal const byte KerberosError = 64;
    internal const byte KerberosErrorToken = 65;
    internal const byte KerberosMic = 66;
    internal const byte GlobalRequest = 80;
    internal const byte RequestSuccess = 81;
    internal const byte RequestFailure = 82;
    internal const byte ChannelOpen = 90;
    internal const byte ChannelOpenConfirmation = 91;
    internal const byte ChannelOpenFailure = 92;
    internal const byte WindowAdjust = 93;
    internal const byte ChannelData = 94;
    internal const byte ChannelExtendedData = 95;
    internal const byte ChannelEof = 96;
    internal const byte ChannelClose = 97;
    internal const byte ChannelRequest = 98;
    internal const byte ChannelSuccess = 99;
    internal const byte ChannelFailure = 100;
}
