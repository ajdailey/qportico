namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// The form of a packet before the first keys (RFC 4253 Sec 6): blocks of 8 bytes, nothing
/// encrypted and nothing authenticated.
/// </summary>
internal sealed class PlainCipher() : PacketCipher(blockSize: 8, tagSize: 0, lengthApart: false)
{
    protected internal override void Protect(uint sequence, Span<byte> packet) { }

    protected override void Unprotect(uint sequence, Span<byte> packet) { }

    public override void Dispose() { }
}
