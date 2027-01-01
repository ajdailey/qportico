using System.Formats.Asn1;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Kerberos;

/// <summary>Builds the clear part of a Kerberos token, with a mock in place of what is encrypted.</summary>
internal static class ServiceToken
{
    /// <summary>A token as MIT Kerberos 1.22 made it for <c>host/host.mock.test</c>, in a mock realm.</summary>
    internal static byte[] Recorded { get; } =
        Convert.FromHexString(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "kerberos-token.txt"))
                .Trim()
        );

    internal static byte[] For(params string[] service) =>
        Create(LoginRequests.KerberosMechanism, 1, service);

    internal static byte[] Create(ReadOnlySpan<byte> mechanism, byte number, string[] service)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence(Application(14)))
        using (writer.PushSequence())
        {
            Integer(writer, 0, 5);
            Integer(writer, 1, 14);
            using (writer.PushSequence(Field(2)))
            {
                writer.WriteBitString(new byte[4]);
            }
            using (writer.PushSequence(Field(3)))
            using (writer.PushSequence(Application(1)))
            using (writer.PushSequence())
            {
                WriteTicket(writer, service);
            }
            using (writer.PushSequence(Field(4)))
            {
                writer.WriteOctetString("mock"u8);
            }
        }
        var request = writer.Encode();
        var body = new byte[mechanism.Length + 2 + request.Length];
        mechanism.CopyTo(body);
        body[mechanism.Length] = number;
        request.CopyTo(body, mechanism.Length + 2);
        // AsnWriter cannot write contents that are no ASN.1.
        return [0x60, 0x82, (byte)(body.Length >> 8), (byte)body.Length, .. body];
    }

    private static void WriteTicket(AsnWriter writer, string[] service)
    {
        Integer(writer, 0, 5);
        using (writer.PushSequence(Field(1)))
        {
            Text(writer, "MOCK.TEST");
        }
        using (writer.PushSequence(Field(2)))
        using (writer.PushSequence())
        {
            Integer(writer, 0, 3);
            using (writer.PushSequence(Field(1)))
            using (writer.PushSequence())
            {
                foreach (var part in service)
                {
                    Text(writer, part);
                }
            }
        }
    }

    private static void Text(AsnWriter writer, string text)
    {
        // GeneralString, which AsnWriter does not have.
        byte[] bytes = [.. text.Select(each => (byte)each)];
        byte[] length =
            bytes.Length < 128
                ? [(byte)bytes.Length]
                : [0x82, (byte)(bytes.Length >> 8), (byte)bytes.Length];
        writer.WriteEncodedValue([0x1B, .. length, .. bytes]);
    }

    private static void Integer(AsnWriter writer, int field, int value)
    {
        using (writer.PushSequence(Field(field)))
        {
            writer.WriteInteger(value);
        }
    }

    private static Asn1Tag Application(int number) => new(TagClass.Application, number, true);

    private static Asn1Tag Field(int number) => new(TagClass.ContextSpecific, number, true);
}
