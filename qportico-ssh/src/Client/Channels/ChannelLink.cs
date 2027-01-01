using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// A connection the host carries. Aborting it sends <c>CLOSE</c> without <c>EOF</c>, the only sign SSH has for a
/// connection that broke off.
/// </summary>
#pragma warning disable CA2000 // The link disposes its stream.
internal sealed class ChannelLink(Channel channel) : Link(new ChannelPipe(channel))
#pragma warning restore CA2000
{
    /// <summary>The data the host can send ahead of the other side of the tunnel.</summary>
    internal const int Window = 2 * 1024 * 1024;

    internal override void Accept() => channel.Accept();

    internal override void RefuseAsFull() => channel.Refuse(ChannelOpenFailure.ResourceShortage);

    internal override void EndWriting() => channel.CloseInput();

    private sealed class ChannelPipe(Channel channel) : PipeStream
    {
        private readonly ChannelStream _stream = new(channel);

        /// <summary>Reads data. Error text has no meaning here and is dropped.</summary>
        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            while (true)
            {
                var (count, isError) = await _stream
                    .ReadAsync(buffer, cancellationToken)
                    .ConfigureAwait(false);
                if (!isError)
                {
                    return count;
                }
            }
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => _stream.WriteAheadAsync(buffer, cancellationToken);

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            _stream.FlushAsync(cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                channel.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
