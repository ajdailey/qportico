using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The connection to a host over a channel of a jump host. When the connection to the jump host is lost, the failure
/// names it. A channel that the jump host closes ends the stream like a connection that was closed: which of the two
/// hosts did it cannot be told.
/// </summary>
/// <param name="channel">The open channel. The stream closes it.</param>
/// <param name="jump">The jump host.</param>
internal sealed class JumpStream(Channel channel, SshTarget jump) : PipeStream
{
    private readonly ChannelLink _link = new(channel);

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await _link.Stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (SshException e)
        {
            throw e.At(jump);
        }
    }

    /// <summary>Returns while the data is on its way. <see cref="FlushAsync"/> waits until it is out.</summary>
    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await _link.Stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (SshException e)
        {
            throw e.At(jump);
        }
    }

    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _link.Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SshException e)
        {
            throw e.At(jump);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _link.Dispose();
        }
        base.Dispose(disposing);
    }
}
