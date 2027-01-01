using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Crypto;

public sealed class HandshakeStreamTests : IDisposable
{
    private readonly DuplexStream _near;
    private readonly DuplexStream _far;
    private readonly HandshakeStream _stream;

    public HandshakeStreamTests()
    {
        (_near, _far) = DuplexStream.Create();
        _stream = new HandshakeStream(_near);
    }

    public void Dispose()
    {
        _stream.Dispose();
        _far.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task During_the_handshake_a_lost_write_shows_at_its_end(bool isAlert)
    {
        await _far.WriteAsync(new byte[] { 7 }, CancellationToken.None);
        _far.Dispose();

        await WriteAsync(isAlert);

        // What had come is still read.
        Assert.Equal(
            1,
            await _stream.ReadAsync(new byte[2], CancellationToken.None).AsTask().Bounded()
        );
        Assert.Throws<IOException>(_stream.End);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_the_handshake_a_lost_write_fails_at_once(bool isAlert)
    {
        await WriteAsync(isAlert);
        Assert.Equal(
            1,
            await _far.ReadAsync(new byte[2], CancellationToken.None).AsTask().Bounded()
        );
        _stream.End();
        _far.Dispose();

        await Assert.ThrowsAsync<IOException>(() => WriteAsync(isAlert));
    }

    [Fact]
    public async Task Its_end_closes_the_connection()
    {
        _stream.Dispose();

        Assert.Equal(
            0,
            await _far.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded()
        );
    }

    private async Task WriteAsync(bool isAlert)
    {
        if (isAlert)
        {
#pragma warning disable CA1849 // The kind of write is what the test is about.
            _stream.Write([1], 0, 1);
#pragma warning restore CA1849
        }
        else
        {
            await _stream.WriteAsync(new byte[] { 1 }, CancellationToken.None);
        }
    }
}
