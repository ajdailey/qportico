using System.Text;
using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

/// <summary>
/// Changed files give settings or a <see cref="ConfigException"/>, and nothing else.
/// <c>QPORTICO_FUZZ_SEED</c> and <c>QPORTICO_FUZZ_BYTES</c> give a longer run other cases.
/// </summary>
public sealed class ConfigFuzzTests
{
    private static readonly string[] _parts =
    [
        "Host ",
        "Host * !a?",
        "Match ",
        "Match all",
        "Match final host x ",
        "Match !final user me,you ",
        "Match exec \"a b\" ",
        "Match localnetwork 10.0.0.0/8,::1/128",
        "Include config ",
        "Include ~/%h/*",
        "Hostname %h.example",
        "User ${MOCK}%u",
        "Port 22",
        "IdentityFile ~/%r/%n",
        "IdentityAgent $MOCK",
        "ProxyJump a,u@b:1",
        "ProxyCommand nc %h",
        "LocalForward [::1]:1 h:2",
        "RemoteForward 0 *:1",
        "DynamicForward ",
        "SetEnv A=%d B=",
        "SendEnv M* -M*",
        "ConnectTimeout 1w2d3h4m5s",
        "UserKnownHostsFile ~/a none",
        "StrictHostKeyChecking ",
        "IgnoreUnknown *",
        "Mock ",
        "none",
        "yes",
        "=",
        "\"",
        "'",
        "\\",
        "#",
        "%",
        "${",
        "\r",
        "\t",
        " ",
        "\n",
        "\n",
        "\n",
        ",",
        "\0",
        "\uFEFF",
        "\uFFFD",
        "\u00E9",
    ];

    [Fact]
    public async Task Any_text_gives_settings_or_a_named_failure()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        var query = MockConfig.Query() with
        {
            SystemFile = MockConfig.SystemFile,
            Environment = new Dictionary<string, string> { ["MOCK"] = "a" },
        };
        var (used, refused) = (0, 0);
        for (var written = 0; written < TestSettings.FuzzBytes; )
        {
            var user = Text(random);
            var files = MockConfig.With(user);
            files.Texts[MockConfig.SystemFile] = Text(random);
            written += user.Length + files.Texts[MockConfig.SystemFile].Length;
            try
            {
                Assert.NotEmpty((await files.ReadAsync(query)).Host);
                used++;
            }
            catch (ConfigException)
            {
                refused++;
            }
            catch (Exception e)
            {
                Assert.Fail(
                    $"seed {TestSettings.FuzzSeed}, "
                        + Convert.ToBase64String(Encoding.UTF8.GetBytes(user))
                        + $": {e}"
                );
            }
        }
        // Most of the reader is behind texts that are mostly right.
        Assert.True(used > 100 && refused > 100, $"{used} used, {refused} refused");
    }

    private static string Text(SeededRandom random)
    {
        var text = new StringBuilder();
        for (var lines = random.Next(1, 12); lines > 0; lines--)
        {
            text.Append(_parts[random.Next(_parts.Length)]);
            if (random.Next(6) == 0)
            {
                text.Append((char)random.Next(0x20, 0x180));
            }
            if (random.Next(8) != 0)
            {
                text.Append('\n');
            }
        }
        return text.ToString();
    }
}
