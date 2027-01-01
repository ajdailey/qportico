using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

public sealed class IdentificationTests
{
    [Theory]
    [InlineData("SSH-2.0-Mock_1 a comment\r\n", "SSH-2.0-Mock_1 a comment")]
    [InlineData("SSH-2.0-Mock\n", "SSH-2.0-Mock")]
    [InlineData("SSH-1.99-Mock\r\n", "SSH-1.99-Mock")]
    [InlineData("A notice\r\n\r\nSSH\r\nSSH-2.0-Mock\r\n", "SSH-2.0-Mock")]
    public async Task The_version_is_found_and_nothing_after_it_is_read(string text, string version)
    {
        var (stream, reading) = Start([.. Encoding.ASCII.GetBytes(text), 0, 0, 0, 12]);
        await using var _ = stream;

        var versions = await reading;

        Assert.Equal(version, Encoding.ASCII.GetString(versions.Host.Span));
        var rest = new byte[10];
        Assert.Equal(4, await stream.ReadAsync(rest, TestContext.Current.CancellationToken));
        Assert.Equal(12, rest[3]);
    }

    /// <summary>RFC 4253 Sec 4.2: printable ASCII, and a minus sign only between the fields.</summary>
    [Fact]
    public async Task Our_version_is_sent_first_and_well_formed()
    {
        var (near, far) = DuplexStream.Create();
        await using var _ = near;
        await using var __ = far;
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
        var reading = Identification.ExchangeAsync(near, new TestLog(), CancellationToken.None);
#pragma warning restore CA2025

        // Before the host has said anything.
        var sent = new byte[300];
        var length = await far.ReadAsync(sent, TestContext.Current.CancellationToken);
        var line = Encoding.ASCII.GetString(sent, 0, length);

        Assert.Matches(@"^SSH-2\.0-QPortico_\d+\.\d+\.\d+\r\n$", line);
        await far.WriteAsync("SSH-2.0-Mock\r\n"u8.ToArray(), CancellationToken.None);
        var versions = await reading.Bounded();
        Assert.Equal(line[..^2], Encoding.ASCII.GetString(versions.Client.Span));
    }

    [Fact]
    public async Task Ssh_1_is_named()
    {
        var failure = await FailAsync<SshException>("SSH-1.5-Mock\n");

        Assert.Equal("The host speaks SSH 1 only.", failure.Message);
        Assert.Equal(
            (SshFailure.UnsupportedVersion, "SSH-1.5-Mock"),
            (failure.Failure, failure.HostVersion)
        );
        await FailAsync<SshException>("SSH-2.1-Mock\n");
        await FailAsync<SshException>("SSH-\n");
    }

    [Fact]
    public async Task Each_bound_ends_the_attempt()
    {
        var notice = string.Concat(Enumerable.Repeat("notice\n", Identification.MostLines));
        await PassAsync(notice + "SSH-2.0-Mock\n");
        await FailAsync<ProtocolException>(notice + "notice\nSSH-2.0-Mock\n");

        var longest = "SSH-2.0-".PadRight(Identification.LongestVersion - 2, 'x');
        await PassAsync(longest + "\r\n");
        await FailAsync<ProtocolException>(longest + "x\r\n");
        // Without waiting for its end.
        await FailAsync<ProtocolException>(longest + "xx");

        var text = new string('x', Identification.MostBytes - 14);
        await PassAsync(text + "\nSSH-2.0-Mock\n");
        await FailAsync<ProtocolException>(text + "x\nSSH-2.0-Mock\n");

        await FailAsync<ProtocolException>("SSH-2.0-Mo\0ck\n");
        await FailAsync<ProtocolException>("no\0tice\n");
    }

    [Theory]
    [InlineData("")]
    [InlineData("SSH-2.0-Mock")]
    [InlineData("notice\n")]
    public async Task A_host_that_hangs_up_before_its_version_ends_the_connection(string text) =>
        await FailAsync<EndOfStreamException>(text);

    [Fact]
    public async Task A_notice_is_logged_without_its_control_characters()
    {
        var lines = new List<string>();
        var log = new TestLog { Logged = lines.Add };
        var (near, far) = DuplexStream.Create();
        await using var _ = near;
        await using var __ = far;
        await far.WriteAsync(
            "a\u001B[31m\tb\u202E\r\nSSH-2.0-Mock\n"u8.ToArray(),
            CancellationToken.None
        );

        await Identification.ExchangeAsync(near, log, CancellationToken.None).Bounded();

        Assert.EndsWith("a\uFFFD[31m\uFFFDb\uFFFD", Assert.Single(lines));
    }

    /// <summary>
    /// Random damage: a version or one of the two failures, and no wait. Each case starts a connection,
    /// so it runs a tenth of the cases.
    /// </summary>
    [Fact]
    public async Task Random_text_gives_only_the_named_failures()
    {
        var mutator = new Mutator(
            Mutator.Seed,
            [
                "SSH-2.0-Mock\r\n"u8.ToArray(),
                "notice\r\nmore\nSSH-2.0-Mock_1.2 text\r\n"u8.ToArray(),
                "SSH-1.99-Mock\n"u8.ToArray(),
            ]
        );
        var cases = Mutator.Cases / 10;
        var found = 0;
        for (var i = 0; i < cases; i++)
        {
            var bytes = mutator.Next();
            using var stream = new Script(bytes);
            try
            {
                await Identification.ExchangeAsync(stream, new Quiet(), CancellationToken.None);
                found++;
            }
            catch (Exception e)
                when (e
                        is ProtocolException
                            or EndOfStreamException
                            or SshException { Failure: SshFailure.UnsupportedVersion }
                )
            {
                // The expected end.
            }
            catch (Exception e)
            {
                Assert.Fail($"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}");
            }
        }
        Assert.InRange(found, cases / 10, cases - 1);
    }

    private static async Task PassAsync(string text)
    {
        var (stream, reading) = Start(Encoding.ASCII.GetBytes(text));
        await using var _ = stream;
        await reading;
    }

    private static async Task<T> FailAsync<T>(string text)
        where T : Exception
    {
        var (stream, reading) = Start(Encoding.ASCII.GetBytes(text));
        await using var _ = stream;
        return await Assert.ThrowsAsync<T>(() => reading);
    }

    private static (Stream Stream, Task<Versions> Reading) Start(byte[] text)
    {
        var stream = new Script(text);
        return (
            stream,
            Identification.ExchangeAsync(stream, new TestLog(), CancellationToken.None).Bounded()
        );
    }

    private sealed class Quiet : IClientLog
    {
        public void Information(string text) { }

        public void Warning(string text) { }

        public void Debug(string text) { }
    }
}
