namespace QPortico.Terminal.Engine;

/// <summary>
/// Decodes a Sixel picture while its data arrives and hands it over at the end. Every picture starts
/// with the same registers.
/// </summary>
/// <param name="budget">Counts the work.</param>
/// <param name="modes">Tells whether pictures show.</param>
/// <param name="receiver">Gives memory and takes the pictures.</param>
/// <param name="mostData">The bytes of data a picture may have.</param>
internal sealed class PictureCommand(
    WorkBudget budget,
    ModeSet modes,
    IPictureReceiver receiver,
    long mostData = PictureCommand.MostData
)
{
    /// <summary>The bytes of data, unless a test allows fewer. A longer picture is dropped.</summary>
    internal const long MostData = 64 * 1024 * 1024;

    /// <summary>
    /// True between the start and the end of a picture, also when its data was too long. False for one that is
    /// ignored because pictures are off.
    /// </summary>
    internal bool IsReceiving { get; private set; }

    private const int KeepsBackground = 1;

    private SixelCanvas? _canvas;
    private SixelColors? _colors;
    private SixelReader? _reader;
    private long _read;

    /// <summary>The colors whose memory was taken.</summary>
    private int _taken;

    /// <summary>Starts a picture.</summary>
    /// <param name="parameters">Of these only the second acts: 1 fills nothing.</param>
    internal void Begin(Parameters parameters)
    {
        if (!modes.ShowsPictures)
        {
            return;
        }
        IsReceiving = true;
        budget.Add(WorkBudget.Picture);
        _read = _taken = 0;
        _colors = new SixelColors();
        _canvas = new SixelCanvas(receiver, budget);
        _reader = new SixelReader(_canvas, _colors, parameters.Number(1) != KeepsBackground);
    }

    /// <summary>Takes the next part of the data.</summary>
    /// <param name="data">The bytes, as received.</param>
    internal void Read(ReadOnlySpan<byte> data)
    {
        if (!IsReceiving)
        {
            return;
        }
        _read += data.Length;
        if (_read > mostData)
        {
            Drop();
            receiver.Drop();
        }
        _reader?.Read(data);
        TakeColors();
    }

    /// <summary>Ends the picture.</summary>
    /// <param name="complete">False drops it.</param>
    internal void End(bool complete)
    {
        IsReceiving = false;
        var picture = complete && _colors != null ? _canvas?.Finish(_colors) : null;
        Drop();
        if (picture == null)
        {
            receiver.Drop();
        }
        else
        {
            receiver.Receive(picture);
        }
    }

    /// <summary>Takes memory for the colors that are new.</summary>
    private void TakeColors()
    {
        if (_canvas is not { IsMissing: false } canvas || _colors == null)
        {
            return;
        }
        var count = _colors.Table.Count;
        if (!receiver.TryTake((count - _taken) * sizeof(uint)))
        {
            canvas.GiveUp();
        }
        _taken = count;
    }

    private void Drop()
    {
        _canvas = null;
        _colors = null;
        _reader = null;
    }
}
