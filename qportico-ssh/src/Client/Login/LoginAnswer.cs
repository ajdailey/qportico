namespace QPortico.Ssh.Client.Login;

/// <summary>What a host says to a login request.</summary>
internal enum LoginResult
{
    /// <summary>The user is logged in.</summary>
    Accepted,

    /// <summary>The credential is right, and the host wants another one too.</summary>
    Partial,

    Refused,

    /// <summary>The method goes on with the message of the answer.</summary>
    Continues,
}

/// <summary>The answer to a login request.</summary>
/// <param name="Result">What it says.</param>
/// <param name="Payload">
/// The message, for <see cref="LoginResult.Continues"/>; valid until the next request.
/// </param>
internal readonly record struct LoginAnswer(LoginResult Result, ReadOnlyMemory<byte> Payload);
