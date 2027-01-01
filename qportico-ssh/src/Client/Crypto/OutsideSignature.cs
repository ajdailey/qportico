using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>Checks a signature that another program made for us, before it goes to the host.</summary>
internal static class OutsideSignature
{
    /// <summary>
    /// Verifies a signature and gives its numbers the form the host requires: programs put zero bytes in
    /// front of them, or drop the ones an RSA signature needs.
    /// </summary>
    /// <param name="key">
    /// The key; null for a type we cannot verify. Then only the name and the size are checked.
    /// </param>
    /// <param name="algorithm">The algorithm that was asked for.</param>
    /// <param name="data">What is signed.</param>
    /// <param name="signature">What the program returned.</param>
    /// <param name="allowSha1">See <see cref="Signatures.Verify"/>.</param>
    /// <exception cref="ProtocolException">The signature is not the one asked for.</exception>
    internal static byte[] Take(
        PublicKey? key,
        string algorithm,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> signature,
        bool allowSha1
    )
    {
        if (signature.Length > WireLimits.Signature)
        {
            throw new ProtocolException($"A signature has {signature.Length} bytes.");
        }
        var reader = new WireReader(signature);
        var name = reader.ReadName();
        if (name != algorithm)
        {
            throw new ProtocolException($"A signature is {name} instead of {algorithm}.");
        }
        if (key is null)
        {
            return signature.ToArray();
        }
        var value = reader.ReadString();
        reader.End();
        // The longest value is an RSA signature, which gets as many zeros as it lacks.
        var writer = new WireWriter(new byte[2 * WireLimits.Signature]);
        writer.Text(algorithm);
        writer.String(
            key.Rsa is { } rsa ? WithLength(value, rsa.Modulus!.Length)
            : key.Curve is not null ? ShortestNumbers(value)
            : value
        );
        Signatures.Verify(key, algorithm, data, writer.Written, allowSha1);
        return writer.Written.ToArray();
    }

    private static ReadOnlySpan<byte> WithLength(ReadOnlySpan<byte> value, int length)
    {
        value = value.TrimStart((byte)0);
        if (value.Length >= length)
        {
            return value;
        }
        var padded = new byte[length];
        value.CopyTo(padded.AsSpan(length - value.Length));
        return padded;
    }

    private static ReadOnlySpan<byte> ShortestNumbers(ReadOnlySpan<byte> value)
    {
        var reader = new WireReader(value);
        var writer = new WireWriter(new byte[value.Length + 2]);
        // As strings: a number whose zero in front is missing is taken too.
        writer.Number(reader.ReadString());
        writer.Number(reader.ReadString());
        reader.End();
        return writer.Written;
    }
}
