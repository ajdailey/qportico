namespace QPortico.App.View;

/// <summary>
/// A picture in the form the clipboard takes, made by <see cref="IMainView.PreparePicture"/>. Dispose one that
/// does not go to <see cref="IMainView.CopyPicture"/>: it can hold native memory.
/// </summary>
public interface IClipboardPicture : IDisposable;
