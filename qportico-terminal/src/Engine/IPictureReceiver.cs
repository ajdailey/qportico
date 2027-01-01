namespace QPortico.Terminal.Engine;

/// <summary>Places pictures on the screen and gives them memory. One picture at a time.</summary>
internal interface IPictureReceiver
{
    /// <summary>
    /// The room for a picture that starts now, in pixels up to the right edge: 1 to
    /// <see cref="SixelCanvas.MostSide"/>.
    /// </summary>
    int MostWidth { get; }

    /// <summary>Asks for memory for the picture that is being decoded.</summary>
    /// <param name="bytes">The bytes, added to those it has.</param>
    /// <returns>False when there is none left.</returns>
    bool TryTake(int bytes);

    /// <summary>Takes back all memory of the picture that is being decoded.</summary>
    void Drop();

    /// <summary>
    /// Takes a picture when its data has ended. The memory taken for it is
    /// <see cref="DecodedPicture.Bytes"/>.
    /// </summary>
    /// <param name="picture">The picture.</param>
    void Receive(DecodedPicture picture);
}
