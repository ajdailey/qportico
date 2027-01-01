namespace QPortico.Ssh.Client.Wire;

/// <summary>Bounds on what a host can send in one value.</summary>
internal static class WireLimits
{
    /// <summary>The most a <c>packet_length</c> can be.</summary>
    internal const int Packet = 65_536;

    /// <summary>A name (RFC 4251 Sec 6).</summary>
    internal const int Name = 64;

    internal const int NameList = 16_384;

    internal const int NamesInList = 256;

    /// <summary>A number: 16,384 bits and the zero byte that keeps it positive.</summary>
    internal const int Number = 2_049;

    internal const int PublicKey = 4_096;

    internal const int Signature = 4_096;

    /// <summary>A certificate, with the keys and the signature in it.</summary>
    internal const int Certificate = 32_768;

    /// <summary>Text shown to the user or logged; the rest is cut.</summary>
    internal const int Text = 1_024;

    internal const int Banner = 16_384;

    internal const int Questions = 32;

    /// <summary>One question, or the text above the questions.</summary>
    internal const int Question = 4_096;
}
