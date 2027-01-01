using System.Collections.Concurrent;
using System.Security.Cryptography;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>A key pair of the test, which is also a signer from outside.</summary>
internal sealed class TestKey : ISshSigner, IDisposable
{
    private readonly RSA? _rsa;
    private readonly ECDsa? _ecdsa;

    private TestKey(RSA rsa)
    {
        _rsa = rsa;
        var numbers = rsa.ExportParameters(includePrivateParameters: false);
        Blob = KeyBlobs.Rsa(numbers.Exponent!, numbers.Modulus!);
    }

    private TestKey(ECDsa ecdsa)
    {
        _ecdsa = ecdsa;
        var point = ecdsa.ExportParameters(includePrivateParameters: false).Q;
        Blob = KeyBlobs.Ecdsa("nistp256", [4, .. point.X!, .. point.Y!]);
    }

    /// <summary>The public key.</summary>
    internal byte[] Blob { get; }

    public ReadOnlyMemory<byte> PublicKey => Blob;

    /// <summary>The algorithms it was asked to sign with.</summary>
    internal ConcurrentQueue<string> Requests { get; } = [];

    /// <summary>Answers in place of the key: gets the algorithm, the data and the token.</summary>
    internal Func<string, byte[], CancellationToken, Task<byte[]?>>? Answer { get; set; }

    internal static TestKey Ecdsa() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    internal static TestKey Rsa(int bits = 2048) => new(RSA.Create(bits));

    public ValueTask<byte[]?> SignAsync(
        string algorithm,
        ReadOnlyMemory<byte> data,
        CancellationToken cancel
    )
    {
        Requests.Enqueue(algorithm);
        return Answer is null
            ? ValueTask.FromResult<byte[]?>(Sign(algorithm, data.ToArray()))
            : new ValueTask<byte[]?>(Answer(algorithm, data.ToArray(), cancel));
    }

    /// <summary>Signs, in the SSH encoding.</summary>
    internal byte[] Sign(string algorithm, byte[] data)
    {
        if (_rsa is not null)
        {
            var hash = algorithm switch
            {
                "rsa-sha2-512" => HashAlgorithmName.SHA512,
                "rsa-sha2-256" => HashAlgorithmName.SHA256,
                _ => HashAlgorithmName.SHA1,
            };
            return KeyBlobs.Signature(algorithm, KeyBlobs.SignRsa(_rsa, hash, data));
        }
        var both = _ecdsa!.SignData(data, HashAlgorithmName.SHA256);
        return KeyBlobs.Signature(
            algorithm,
            [.. Wired.Number(both.AsSpan(0, 32)), .. Wired.Number(both.AsSpan(32))]
        );
    }

    public void Dispose()
    {
        _rsa?.Dispose();
        _ecdsa?.Dispose();
    }
}
