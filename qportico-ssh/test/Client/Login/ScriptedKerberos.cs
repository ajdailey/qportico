using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Kerberos;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Tickets the test plays. No test reads those of the user.</summary>
/// <param name="open">Runs before the token is made; it can block or throw.</param>
internal sealed class ScriptedKerberos(Action open) : IKerberos
{
    internal static readonly byte[] Token = [1, 2, 3];

    /// <summary>What the host must answer.</summary>
    internal static readonly byte[] Answer = [6, 7];

    internal static readonly byte[] Mic = [4, 5];

    private readonly TaskCompletionSource<IKerberosContext> _opened = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    internal ScriptedKerberos()
        : this(() => { }) { }

    /// <summary>The hosts it was asked for.</summary>
    internal List<string> Hosts { get; } = [];

    /// <summary>What the integrity code was to cover.</summary>
    internal byte[] Message { get; private set; } = [];

    /// <summary>The first login it started. The client owns it.</summary>
    internal Task<IKerberosContext> Opened => _opened.Task;

    public IKerberosContext Open(string host)
    {
        Hosts.Add(host);
        open();
        var context = new Context(this);
        _opened.TrySetResult(context);
        return context;
    }

    private sealed class Context(ScriptedKerberos owner) : IKerberosContext
    {
        public Secret Token { get; } = new(ScriptedKerberos.Token);

        public Secret Finish(ReadOnlySpan<byte> answer, ReadOnlySpan<byte> message)
        {
            if (!answer.SequenceEqual(Answer))
            {
                throw new IOException("mock reason");
            }
            owner.Message = message.ToArray();
            return new Secret(Mic);
        }

        public void Dispose() => Token.Dispose();
    }
}
