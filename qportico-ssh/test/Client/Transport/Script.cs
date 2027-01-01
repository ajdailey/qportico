namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>A connection on which the host's bytes are given; what we write is kept.</summary>
/// <param name="received">What the host sends before it hangs up.</param>
/// <param name="chunk">The most bytes one read returns.</param>
internal sealed class Script(byte[] received, int chunk = int.MaxValue) : MemoryStream(received)
{
    /// <summary>What was written.</summary>
    internal MemoryStream Sent { get; } = new();

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => Sent.WriteAsync(buffer, cancellationToken);
}
