namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// The most work a key file can demand. A file is checked against them before the user is asked for its
/// passphrase and before memory is taken.
/// </summary>
internal static class DerivationLimits
{
    /// <summary><c>ssh-keygen</c> writes 16 to 32 unless told otherwise.</summary>
    internal const int BcryptRounds = 1_024;

    /// <summary>PBKDF2.</summary>
    internal const int Iterations = 5_000_000;

    /// <summary>
    /// The older derivations of PKCS #5 and PKCS #12: a second or two of work. The programs that write such files
    /// use 2,048 to 600,000.
    /// </summary>
    internal const int OlderIterations = 1_000_000;

    internal const int LeastSalt = 8;

    internal const int MostSalt = 64;

    /// <summary>The most bytes of a derived key.</summary>
    internal const int MostOutput = 64;

    /// <summary>Argon2: 256 MB. <c>puttygen</c> takes 8 MB unless told otherwise.</summary>
    internal const int ArgonKilobytes = 256 * 1_024;

    /// <summary>Argon2: the memory times the passes over it, 2 GB.</summary>
    internal const long ArgonWork = 2 * 1_024 * 1_024;

    internal const int ArgonThreads = 64;

    /// <summary>Checks one count of a file.</summary>
    /// <param name="what">Names the count in the message.</param>
    /// <param name="count">The count.</param>
    /// <param name="limit">The most it can be.</param>
    /// <exception cref="TooMuchWorkException">It is above the limit.</exception>
    /// <exception cref="InvalidDataException">It is not above 0.</exception>
    internal static void Check(string what, long count, long limit)
    {
        if (count > limit)
        {
            throw new TooMuchWorkException(what, count, limit);
        }
        if (count < 1)
        {
            throw new InvalidDataException("Its key derivation is damaged.");
        }
    }
}

/// <summary>A key file demands more work to unlock it than we do. No passphrase would help.</summary>
internal sealed class TooMuchWorkException(string what, long count, long limit)
    : NotSupportedException($"It asks for {count} {what}, and the limit is {limit}.");
