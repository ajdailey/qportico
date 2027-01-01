using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Wire;

/// <summary>The types of RFC 4251 Sec 5, with its examples.</summary>
public sealed class WireTypesTests
{
    [Theory]
    [InlineData("", "00000000")]
    [InlineData("09a378f9b2e332a7", "0000000809a378f9b2e332a7")]
    [InlineData("80", "000000020080")]
    [InlineData("7f", "000000017f")]
    public void A_number_has_the_encoding_of_the_document(string value, string encoded)
    {
        var number = Vectors.Bytes(value);
        var bytes = Vectors.Bytes(encoded);

        Assert.Equal(bytes, Wired.Number(number));
        Assert.Equal(bytes, Wired.Number([0, 0, .. number]));
        var reader = new WireReader(bytes);
        Assert.Equal(number, reader.ReadNumber().ToArray());
        reader.End();
    }

    [Theory]
    [InlineData("00000002edcc")] // -1234 in the document.
    [InlineData("0000000100")]
    [InlineData("000000020001")]
    [InlineData("0000000200")]
    public void A_number_that_is_negative_or_not_the_shortest_is_refused(string encoded) =>
        Refused(encoded, (ref reader) => reader.ReadNumber());

    [Fact]
    public void A_number_has_at_most_16384_bits()
    {
        Assert.Equal(2_048, Read(2_048));
        Assert.Throws<ProtocolException>(() => Read(2_049));

        static int Read(int size)
        {
            byte[] value = [0x80, .. new byte[size - 1]];
            return new WireReader(Wired.Number(value)).ReadNumber().Length;
        }
    }

    [Theory]
    [InlineData("00000000")]
    [InlineData("000000047a6c6962", "zlib")]
    [InlineData("000000097a6c69622c6e6f6e65", "zlib", "none")]
    public void A_name_list_has_the_encoding_of_the_document(string encoded, params string[] names)
    {
        var bytes = Vectors.Bytes(encoded);

        Assert.Equal(bytes, Wired.Bytes((ref writer) => writer.NameList(names)));
        Assert.Equal(names, new WireReader(bytes).ReadNameList());
    }

    [Theory]
    [InlineData(",")]
    [InlineData("a,")]
    [InlineData(",a")]
    [InlineData("a,,b")]
    [InlineData("a b")]
    [InlineData("a\n")]
    [InlineData("a\0")]
    [InlineData("a\u007F")]
    [InlineData("a\u00E9")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void A_list_with_a_name_that_is_not_one_is_refused(string list) =>
        Assert.Throws<ProtocolException>(() =>
            new WireReader(Wired.Bytes((ref writer) => writer.Text(list))).ReadNameList()
        );

    [Theory]
    [InlineData("")]
    [InlineData("a,b")]
    [InlineData("a b")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void A_name_is_printable_and_has_1_to_64_characters(string name) =>
        Assert.Throws<ProtocolException>(() =>
            new WireReader(Wired.Bytes((ref writer) => writer.Text(name))).ReadName()
        );

    [Fact]
    public void A_name_list_has_at_most_256_names_and_16384_bytes()
    {
        Assert.Equal(256, Read(256, 2));
        Assert.Throws<ProtocolException>(() => Read(257, 2));
        // 252 names of 64 characters are 16,379 bytes; 253 are 16,444.
        Assert.Equal(252, Read(252, 64));
        Assert.Throws<ProtocolException>(() => Read(253, 64));
        // The same inside another value, where no string limit has cut it.
        var names = string.Join(',', Enumerable.Repeat(new string('a', 64), 253));
        var bytes = System.Text.Encoding.ASCII.GetBytes(names);
        Assert.Throws<ProtocolException>(() => WireReader.NameList(bytes));

        static int Read(int count, int size)
        {
            var names = Enumerable.Repeat(new string('a', size), count).ToArray();
            var bytes = Wired.Bytes((ref writer) => writer.NameList(names));
            return new WireReader(bytes).ReadNameList().Length;
        }
    }

    [Fact]
    public void Numbers_and_booleans_have_the_encoding_of_the_document()
    {
        var bytes = Wired.Bytes(
            (ref writer) =>
            {
                writer.UInt32(699_921_578);
                writer.Boolean(true);
                writer.Boolean(false);
                writer.Byte(7);
            }
        );
        Assert.Equal(Vectors.Bytes("29b7f4aa010007"), bytes);

        var reader = new WireReader([.. bytes, 0xFF]);
        Assert.Equal(699_921_578u, reader.ReadUInt32());
        Assert.True(reader.ReadBoolean());
        Assert.False(reader.ReadBoolean());
        Assert.Equal(7, reader.ReadByte());
        Assert.True(reader.ReadBoolean()); // Every value but 0.
        reader.End();
    }

    [Theory]
    [InlineData("")]
    [InlineData("000000")]
    [InlineData("00000001")]
    [InlineData("0000000561626364")]
    [InlineData("7fffffff61")]
    [InlineData("8000000061")]
    [InlineData("ffffffff61")]
    public void A_string_that_ends_early_is_refused(string encoded) =>
        Refused(encoded, (ref reader) => reader.ReadString());

    [Fact]
    public void A_string_over_its_bound_is_refused_although_it_is_there()
    {
        var bytes = Wired.Strings(new byte[11]);
        Assert.Equal(11, new WireReader(bytes).ReadString(11).Length);
        Assert.Throws<ProtocolException>(() => new WireReader(bytes).ReadString(10));
    }

    [Fact]
    public void Bytes_after_the_end_are_refused() => Refused("0001", (ref reader) =>
        {
            reader.ReadByte();
            reader.End();
        });

    [Fact]
    public void A_writer_stays_inside_its_buffer()
    {
        var buffer = new byte[20];
        Assert.Throws<ArgumentException>(() => new WireWriter(buffer.AsSpan(0, 7)).Text("four"));
        Assert.Throws<ArgumentException>(() => new WireWriter(buffer.AsSpan(0, 3)).UInt32(1));
        Assert.All(buffer[8..], each => Assert.Equal(0, each));
        var writer = new WireWriter(buffer.AsSpan(0, 8));
        writer.Text("four");
        Assert.Equal(8, writer.Length);
    }

    [Fact]
    public void Text_is_utf8() =>
        Assert.Equal(
            Vectors.Bytes("00000005 c3a9 e282ac"),
            Wired.Bytes((ref writer) => writer.Text("\u00E9\u20AC"))
        );

    private delegate void Reading(ref WireReader reader);

    private static void Refused(string encoded, Reading read) =>
        Assert.Throws<ProtocolException>(() =>
        {
            var reader = new WireReader(Vectors.Bytes(encoded));
            read(ref reader);
        });
}
