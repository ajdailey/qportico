using System.Text.Json;
using QPortico.Ssh.Client.Keys;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Files by <c>puttygen</c> 0.81: each key type in both versions, and each form of Argon2.</summary>
public sealed class PuttygenFileTests : IDisposable
{
    private static readonly IReadOnlyList<JsonElement> _files = Vectors.Load("ppk_files");

    private readonly TemporaryFolder _folder = new();

    public static TheoryData<string> Names => new(_files.Select(file => file.Text("name")));

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Names))]
    public async Task A_file_by_puttygen_is_read(string name)
    {
        var file = _files.Single(each => each.Text("name") == name);
        var passphrase = file.Text("passphrase");
        using var text = await KeyFiles.ReadTextAsync(_folder, file.Text("file"));

        var (open, locked) = KeyReader.Read(text);

        Assert.Equal(passphrase.Length > 0, locked is not null);
        using var key = open ?? KeyFiles.Unlock(locked!, passphrase);
        Assert.StartsWith(key.PublicKey.Line + " ", file.Text("publicKey"));
        Assert.True(KeyFiles.Signs(key));
        if (locked is not null)
        {
            Assert.Throws<WrongPassphraseException>(() => KeyFiles.Unlock(locked, "wrong"));
        }
    }
}
