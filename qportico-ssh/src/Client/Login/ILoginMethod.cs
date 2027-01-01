namespace QPortico.Ssh.Client.Login;

/// <summary>One credential in one login.</summary>
internal interface ILoginMethod
{
    /// <summary>The SSH name of the method; it is tried only while the host's last list has it.</summary>
    string Name { get; }

    /// <summary>Whether nothing is left to try. The end of a partial login counts as used too.</summary>
    bool Spent { get; }

    /// <summary>Makes one attempt.</summary>
    /// <returns>Whether the host has let the user in.</returns>
    Task<bool> TryAsync();
}
