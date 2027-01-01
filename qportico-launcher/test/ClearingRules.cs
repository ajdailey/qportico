using System.Text.RegularExpressions;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on how secrets are cleared and where they never are. Each is also
/// run on <see cref="ClearingRuleSamples"/>, which breaks it.
/// </summary>
public sealed class ClearingRules
{
    /// <summary>The generator of BouncyCastle, and its costs.</summary>
    private const string _otherArgon2 = @"^Org\.BouncyCastle\..*Argon2";

    /// <summary>Calls the compiler can remove when nothing reads the memory afterwards.</summary>
    private const string _removable = @"^System\.(Array|Span`1<.*>)::Clear$";

    /// <summary>
    /// Memory that others get next with what was in it, and a text that is not encrypted outside Windows.
    /// </summary>
    private const string _unsafeHomes =
        @"^System\.(Buffers\.(ArrayPool|MemoryPool)`1<.*>|Security\.SecureString)::";

    /// <summary>
    /// The methods of the client with memory on the stack. A new name needs a review: a secret there is written
    /// inside the <c>try</c> whose <c>finally</c> clears it.
    /// </summary>
    private static readonly string[] _stackMemory =
    [
        // The salt and a counter.
        "Crypto.BcryptPbkdf#Fill",
        // The costs of Argon2 and the lengths of its input.
        "Crypto.Blake2b#Add",
        // Encrypted bytes.
        "Crypto.CbcHmacCipher#Decrypt",
        // The length of a packet.
        "Crypto.ChaChaCipher#ReadLength",
        // A secret: the key of the MAC.
        "Crypto.ChaChaCipher#StartPacket",
        // A tag.
        "Crypto.ChaChaCipher#Unprotect",
        // The number of a packet.
        "Crypto.HmacCipher#ComputeTag",
        // A tag.
        "Crypto.HmacCipher#IsAuthentic",
        // A length.
        "Crypto.KeyDerivation#AppendString",
        // A tag.
        "Crypto.KeyFileCipher#OpenChaCha",
        // Signatures.
        "Crypto.Signatures#VerifyEcdsa",
        "Crypto.Signatures#VerifyRsa",
        // A salt and the hash of a host's name.
        "HostKeys.KnownHostsName#MatchHash",
        // A length, and a counter.
        "Keys.PpkDerivation#Append",
        "Keys.PpkDerivation#Derive",
    ];

    /// <summary>
    /// Everything of the SSH module, also what clears no secret: no one has to decide which bytes count.
    /// </summary>
    [Fact]
    public void Nothing_near_secrets_is_cleared_by_a_call_the_compiler_can_remove() =>
        Assert.DoesNotContain(
            CompiledCode
                .Calls(Shipped.Ssh)
                .Concat(
                    CompiledCode
                        .Calls(Shipped.Core)
                        .Where(call =>
                            call.Type.StartsWith(
                                "QPortico.Core.Security.",
                                StringComparison.Ordinal
                            )
                        )
                ),
            call => Regex.IsMatch(call.Target, _removable)
        );

    [Fact]
    public void No_shared_buffer_and_no_SecureString_is_used() =>
        Assert.DoesNotContain(Shipped.All.SelectMany(CompiledCode.Calls), call =>
            Regex.IsMatch(call.Target, _unsafeHomes)
        );

    /// <summary>It lets its first hash go, which opens a key file without the passphrase, and sees no cancel.</summary>
    [Fact]
    public void Argon2_of_BouncyCastle_is_not_used() =>
        Assert.DoesNotContain(Shipped.All.SelectMany(CompiledCode.Calls), call =>
            Regex.IsMatch(call.Target, _otherArgon2)
        );

    [Fact]
    public void Memory_on_the_stack_is_used_only_by_the_listed_methods()
    {
        const string Client = "QPortico.Ssh.Client.";
        var found = CompiledCode
            .StackMemory(Shipped.Ssh)
            .Where(method => method.StartsWith(Client, StringComparison.Ordinal))
            .Select(method => method[Client.Length..]);

        // Equal, so the list holds only methods that still have some.
        Assert.Equal(_stackMemory, found);
    }

    [Theory]
    [InlineData(_removable, "Removable")]
    [InlineData(_unsafeHomes, "Home")]
    [InlineData(_otherArgon2, "Other")]
    public void Each_clearing_rule_finds_every_sample_that_breaks_it(string rule, string prefix) =>
        Assert.Equal(
            Samples(prefix),
            CompiledCode
                .Calls(typeof(ClearingRuleSamples).Assembly)
                .Where(call => call.Type == typeof(ClearingRuleSamples).FullName)
                .Where(call => Regex.IsMatch(call.Target, rule))
                .Select(call => call.Method)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_rule_on_the_stack_finds_every_sample_with_memory_there() =>
        Assert.Equal(
            Samples("Stack"),
            CompiledCode
                .StackMemory(typeof(ClearingRuleSamples).Assembly)
                .Where(method =>
                    method.StartsWith(
                        $"{typeof(ClearingRuleSamples).FullName}#",
                        StringComparison.Ordinal
                    )
                )
                .Select(method => method.Split('#')[1])
        );

    private static IEnumerable<string> Samples(string prefix) =>
        typeof(ClearingRuleSamples)
            .GetMethods(Shipped.Declared)
            .Select(method => method.Name)
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
}
