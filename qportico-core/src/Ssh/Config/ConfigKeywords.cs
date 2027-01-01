using System.Collections.Frozen;

namespace QPortico.Core.Ssh.Config;

/// <summary>What the program does with a keyword.</summary>
internal enum ConfigUse
{
    /// <summary>The first value counts.</summary>
    First,

    /// <summary>Every line adds to the list.</summary>
    Adds,

    /// <summary>Not used, and the user has to know.</summary>
    Note,

    /// <summary>Not used, and only the log says so: nothing gets weaker.</summary>
    Log,

    /// <summary>Not used, and nobody misses it.</summary>
    Ignored,
}

/// <summary>A keyword.</summary>
/// <param name="Name">The name of ssh_config(5).</param>
/// <param name="Use">What becomes of it.</param>
/// <param name="Harmless">Values that change nothing here, so that no note is due.</param>
internal sealed record ConfigKeyword(string Name, ConfigUse Use, params string[] Harmless);

/// <summary>Every keyword of ssh_config(5) in OpenSSH 9.6 and 10.6, with older names.</summary>
internal static class ConfigKeywords
{
    private static readonly string[] _first =
    [
        "AddressFamily",
        "ClearAllForwardings",
        "ConnectTimeout",
        "GlobalKnownHostsFile",
        "HashKnownHosts",
        "HostKeyAlias",
        "Hostname",
        "IdentitiesOnly",
        "IdentityAgent",
        "IgnoreUnknown",
        "KbdInteractiveAuthentication",
        "PasswordAuthentication",
        "Port",
        "PreferredAuthentications",
        "ProxyCommand",
        "ProxyJump",
        "ProxyUseFdpass",
        "PubkeyAuthentication",
        "RefuseConnection",
        "RemoteCommand",
        "RevokedHostKeys",
        "ServerAliveInterval",
        "SetEnv",
        "StrictHostKeyChecking",
        "Tag",
        "User",
        "UserKnownHostsFile",
    ];

    private static readonly string[] _adds =
    [
        "CertificateFile",
        "DynamicForward",
        "IdentityFile",
        "LocalForward",
        "RemoteForward",
        "SendEnv",
    ];

    /// <summary>Each narrows or changes something that is different here without it.</summary>
    private static readonly ConfigKeyword[] _notes =
    [
        new("BindAddress", ConfigUse.Note),
        new("BindInterface", ConfigUse.Note),
        new(CanonicalizeHostname, ConfigUse.Note, "no", "false", "none"),
        new("CASignatureAlgorithms", ConfigUse.Note),
        new("ChannelTimeout", ConfigUse.Note, "none"),
        new("CheckHostIP", ConfigUse.Note, "no", "false"),
        new("Ciphers", ConfigUse.Note),
        new("ExitOnForwardFailure", ConfigUse.Note, "no", "false"),
        new("ForwardAgent", ConfigUse.Note, "no", "false"),
        new("ForwardX11", ConfigUse.Note, "no", "false"),
        new("GatewayPorts", ConfigUse.Note, "no", "false"),
        new(GssapiAuthentication, ConfigUse.Note, "no", "false"),
        new("GSSAPIDelegateCredentials", ConfigUse.Note, "no", "false"),
        new("HostKeyAlgorithms", ConfigUse.Note),
        new("KexAlgorithms", ConfigUse.Note),
        new("KnownHostsCommand", ConfigUse.Note, "none"),
        new("MACs", ConfigUse.Note),
        new("ObscureKeystrokeTiming", ConfigUse.Note, "no", "false"),
        new("PermitLocalCommand", ConfigUse.Note, "no", "false"),
        new("PermitRemoteOpen", ConfigUse.Note, "any"),
        new("PKCS11Provider", ConfigUse.Note, "none"),
        new("PubkeyAcceptedAlgorithms", ConfigUse.Note),
        new("RekeyLimit", ConfigUse.Note, "default", "default none"),
        new("RequiredRSASize", ConfigUse.Note),
        new("SecurityKeyProvider", ConfigUse.Note, "internal"),
        new("SessionType", ConfigUse.Note, "default"),
        new("Tunnel", ConfigUse.Note, "no", "false"),
        new("AddKeysToAgent", ConfigUse.Log, "no", "false"),
        new("BatchMode", ConfigUse.Log, "no", "false"),
        new("NoHostAuthenticationForLocalhost", ConfigUse.Log, "no", "false"),
        new("UpdateHostKeys", ConfigUse.Log, "no", "false"),
        new("VerifyHostKeyDNS", ConfigUse.Log, "no", "false"),
        new("WarnWeakCrypto", ConfigUse.Log, "yes", "true"),
    ];

    private static readonly string[] _ignored =
    [
        "CanonicalDomains",
        "CanonicalizeFallbackLocal",
        "CanonicalizeMaxDots",
        "CanonicalizePermittedCNAMEs",
        "Compression",
        "ConnectionAttempts",
        "ControlMaster",
        "ControlPath",
        "ControlPersist",
        "EnableEscapeCommandline",
        "EnableSSHKeysign",
        "EscapeChar",
        "FingerprintHash",
        "ForkAfterAuthentication",
        "ForwardX11Timeout",
        "ForwardX11Trusted",
        "GSSAPIClientIdentity",
        "GSSAPIKeyExchange",
        "GSSAPIKexAlgorithms",
        "GSSAPIRenewalForcesRekey",
        "GSSAPIServerIdentity",
        "GSSAPITrustDns",
        "HostbasedAcceptedAlgorithms",
        "HostbasedAuthentication",
        "IPQoS",
        "KbdInteractiveDevices",
        "LocalCommand",
        "LogLevel",
        "LogVerbose",
        "NumberOfPasswordPrompts",
        "RequestTTY",
        "ServerAliveCountMax",
        "StdinNull",
        "StreamLocalBindMask",
        "StreamLocalBindUnlink",
        "SyslogFacility",
        "TCPKeepAlive",
        "TunnelDevice",
        "VersionAddendum",
        "VisualHostKey",
        "XAuthLocation",
        // Names that OpenSSH still takes and does nothing with.
        "AFSTokenPassing",
        "Cipher",
        "CompressionLevel",
        "FallBackToRsh",
        "GlobalKnownHostsFile2",
        "HostbasedKeyTypes",
        "KeepAlive",
        "KerberosAuthentication",
        "KerberosTgtPassing",
        "Protocol",
        "RhostsAuthentication",
        "RhostsRSAAuthentication",
        "RSAAuthentication",
        "UseBlacklistedKeys",
        "UsePrivilegedPort",
        "UseRoaming",
        "UseRsh",
        "UserKnownHostsFile2",
        // Apple's.
        "UseKeychain",
    ];

    private static readonly (string Older, string Name)[] _olderNames =
    [
        ("ChallengeResponseAuthentication", "KbdInteractiveAuthentication"),
        ("DSAAuthentication", "PubkeyAuthentication"),
        ("IdentityFile2", "IdentityFile"),
        ("ProtocolKeepAlives", "ServerAliveInterval"),
        ("PubkeyAcceptedKeyTypes", "PubkeyAcceptedAlgorithms"),
        ("SetupTimeOut", "ServerAliveInterval"),
        ("SkeyAuthentication", "KbdInteractiveAuthentication"),
        ("SmartcardDevice", "PKCS11Provider"),
        ("TISAuthentication", "KbdInteractiveAuthentication"),
    ];

    internal const string CanonicalizeHostname = "CanonicalizeHostname";

    internal const string GssapiAuthentication = "GSSAPIAuthentication";

    private static readonly FrozenDictionary<string, ConfigKeyword> _all = All();

    /// <summary>Finds a keyword in any case; null for one that is not known.</summary>
    internal static ConfigKeyword? Find(string word) => _all.GetValueOrDefault(word);

    private static FrozenDictionary<string, ConfigKeyword> All()
    {
        var names = _first
            .Select(name => new ConfigKeyword(name, ConfigUse.First))
            .Concat(_adds.Select(name => new ConfigKeyword(name, ConfigUse.Adds)))
            .Concat(_notes)
            .Concat(_ignored.Select(name => new ConfigKeyword(name, ConfigUse.Ignored)))
            .ToDictionary(keyword => keyword.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (older, name) in _olderNames)
        {
            names.Add(older, names[name]);
        }
        return names.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
