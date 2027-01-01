using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>A terminal whose pictures a test can look at.</summary>
internal sealed class PictureProbe : IPictureReceiver
{
    /// <summary>What <see cref="Show"/> writes for a color; any other is <c>?</c>.</summary>
    private static readonly Dictionary<uint, char> _names = new()
    {
        [0] = '.',
        [0xFF00_0000] = 'k',
        [0xFFFF_0000] = 'r',
        [0xFF00_FF00] = 'g',
        [0xFF00_00FF] = 'b',
        [0xFF33_CC33] = '3',
        [0xFF33_CCCC] = '5',
    };

    internal PictureProbe(int work = WorkBudget.Limit)
    {
        Screen = new TestScreen(work: work, receiver: this);
    }

    internal TestScreen Screen { get; }

    public int MostWidth { get; init; } = SixelCanvas.MostSide;

    /// <summary>The pictures received.</summary>
    internal List<DecodedPicture> Pictures { get; } = [];

    /// <summary>The only picture received.</summary>
    internal DecodedPicture Picture => Assert.Single(Pictures);

    /// <summary>The memory the picture that is being decoded has.</summary>
    internal long Taken { get; private set; }

    /// <summary>The memory a picture may have.</summary>
    internal long MostTaken { get; init; } = long.MaxValue;

    public bool TryTake(int bytes)
    {
        if (Taken + bytes > MostTaken)
        {
            return false;
        }
        Taken += bytes;
        return true;
    }

    public void Drop() => Taken = 0;

    public void Receive(DecodedPicture picture)
    {
        Assert.Equal(picture.IsMissing ? 0 : Taken, picture.Bytes);
        Taken = 0;
        Pictures.Add(picture);
    }

    /// <summary>Writes the data of a picture with its start and end.</summary>
    /// <param name="data">The data.</param>
    /// <param name="parameters">What comes before the <c>q</c>.</param>
    internal PictureProbe Send(string data, string parameters = "0;1")
    {
        Screen.Write(Encoding.Latin1.GetBytes($"\eP{parameters}q{data}\e\\"));
        return this;
    }

    /// <summary>The pixels of a picture that is the only one of its terminal.</summary>
    internal static string Decode(string data, string parameters = "0;1") =>
        Show(new PictureProbe().Send(data, parameters).Pictures.SingleOrDefault());

    /// <summary>The color of the first pixel of a picture, as six digits.</summary>
    internal static string Color(string data)
    {
        var color = Pixels(new PictureProbe().Send(data).Picture)[0];
        Assert.Equal(0xFFu, color >> 24);
        return $"{color & 0xFF_FFFF:x6}";
    }

    /// <summary>The rows of a picture joined by <c>|</c>, one letter for each pixel.</summary>
    internal static string Show(DecodedPicture? picture)
    {
        if (picture == null)
        {
            return "none";
        }
        var rows = Pixels(picture)
            .Chunk(picture.Width)
            .Select(row => string.Concat(row.Select(p => _names.GetValueOrDefault(p, '?'))));
        return string.Join('|', rows);
    }

    /// <summary>The pixels, copied over other ones, which must not stay.</summary>
    internal static uint[] Pixels(DecodedPicture picture)
    {
        var pixels = new uint[picture.Width * picture.Height];
        Array.Fill(pixels, 0x1234_5678u);
        picture.CopyTo(pixels);
        return pixels;
    }
}
