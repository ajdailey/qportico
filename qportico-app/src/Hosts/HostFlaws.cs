namespace QPortico.App.Hosts;

/// <summary>What keeps an entry of <c>hosts.json</c> from being used. The edit window marks these fields.</summary>
[Flags]
public enum HostFlaws
{
    /// <summary>It can be used.</summary>
    None = 0,

    /// <summary>The name is missing or refused, see <see cref="HostRules.CheckName"/>.</summary>
    Name = 1,

    /// <summary>The address is missing or no host.</summary>
    Address = 2,

    /// <summary>The group is missing, damaged or no id: it could have had settings that the host needs.</summary>
    Group = 4,

    /// <summary>The user name is none.</summary>
    User = 8,

    /// <summary>The port is none.</summary>
    Port = 16,

    /// <summary>Another value has the wrong type.</summary>
    Other = 32,

    /// <summary>A kind of connection that a newer version of the program makes.</summary>
    Kind = 64,
}
