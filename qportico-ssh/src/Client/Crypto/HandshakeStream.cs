namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// The connection under a TLS handshake. A failed write does not end the handshake: a proxy can close as soon as it
/// has shown its certificate, and what is wrong with the certificate matters more. <c>SslStream</c> checks the
/// certificate before or after its last message, and sends an alert when it refuses one.
/// </summary>
/// <param name="inner">The connection. This object owns it.</param>
internal sealed class HandshakeStream(Stream inner) : Stream
{
    private IOException? _lost;
    private bool _isOver;

    public override bool CanRead => inner.CanRead;

    public override bool CanWrite => inner.CanWrite;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Ends the handshake. From here on every failure is the caller's.</summary>
    /// <exception cref="IOException">A write of the handshake has failed.</exception>
    internal void End()
    {
        if (_lost is not null)
        {
            throw new IOException(_lost.Message, _lost);
        }
        _isOver = true;
    }

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => inner.ReadAsync(buffer, cancellationToken);

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e) when (!_isOver)
        {
            _lost = e;
        }
    }

    /// <summary>On Windows <c>SslStream</c> sends an alert this way. It has a few bytes, so it does not wait.</summary>
    public override void Write(byte[] buffer, int offset, int count)
    {
        try
        {
            inner.Write(buffer, offset, count);
        }
        catch (IOException e) when (!_isOver)
        {
            _lost = e;
        }
    }

    public override Task FlushAsync(CancellationToken cancellationToken) =>
        inner.FlushAsync(cancellationToken);

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) =>
        inner.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }
        base.Dispose(disposing);
    }
}
