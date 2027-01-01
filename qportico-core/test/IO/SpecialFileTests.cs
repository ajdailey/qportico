using System.IO.Pipes;
using QPortico.Core.IO;

namespace QPortico.Core.Tests.IO;

/// <summary>
/// A pipe, a socket or a device at a path. An open would wait for a writer forever, where no time limit
/// and no cancel reaches it.
/// </summary>
public sealed class SpecialFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("pipe")]
    [InlineData("socket")]
    [InlineData("device")]
    public async Task A_read_fails_at_once(string kind)
    {
        SpecialFiles.SkipOnWindows();
        var path = _folder.File("special");
        using var socket = kind == "socket" ? SpecialFiles.MakeSocket(path) : null;
        if (kind == "pipe")
        {
            await SpecialFiles.MakePipeAsync(path);
        }
        else if (kind == "device")
        {
            Links.ToFile(path, "/dev/zero");
        }

        await RefuseAsync(path);
    }

    /// <summary>By their full names, which <see cref="ConfiguredPath"/> refuses before.</summary>
    [Fact]
    public async Task On_Windows_a_pipe_and_a_device_are_refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these names.");
        var name = $"qportico-mock-{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(name);

        await RefuseAsync($@"\\.\pipe\{name}");
        await RefuseAsync(@"\\.\NUL");
    }

    /// <summary>One try only: waiting does not make a file of it.</summary>
    private static async Task RefuseAsync(string path)
    {
        var os = new CountingTraits();

        // On another thread, which a blocked open would not give back.
        await Assert.ThrowsAsync<NotAFileException>(() =>
            Task.Run(
                    () => new SteadyFile(path, 1 << 20, os).ReadAsync(CancellationToken.None),
                    TestContext.Current.CancellationToken
                )
                .Bounded()
        );

        Assert.Equal(1, os.Opened);
    }

    private sealed class CountingTraits : PassThroughTraits
    {
        internal int Opened { get; private set; }

        public override FileStream OpenExisting(string path, FileAccess access, FileShare share)
        {
            Opened++;
            return base.OpenExisting(path, access, share);
        }
    }
}
