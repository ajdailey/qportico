using Avalonia.Platform.Storage;

namespace QPortico.Ui.Tests;

/// <summary>A save dialog that answers at once and records what it was asked.</summary>
internal sealed class FakeStorage : IStorageProvider
{
    /// <summary>The path the user chooses.</summary>
    internal string? Answer { get; set; }

    /// <summary>What the user chooses instead of a path.</summary>
    internal Uri? Place { get; set; }

    internal bool Throws { get; set; }

    internal FilePickerSaveOptions? Options { get; private set; }

    public bool CanOpen => false;

    public bool CanSave => true;

    public bool CanPickFolder => false;

    public Task<IStorageFile?> SaveFilePickerAsync(FilePickerSaveOptions options)
    {
        Options = options;
        if (Throws)
        {
            throw new InvalidOperationException("mock dialog");
        }
        var place = Answer is null ? Place : new Uri(Answer);
        return Task.FromResult<IStorageFile?>(place is null ? null : new Chosen(place));
    }

    public async Task<SaveFilePickerResult> SaveFilePickerWithResultAsync(
        FilePickerSaveOptions options
    ) => new() { File = await SaveFilePickerAsync(options) };

    public Task<IReadOnlyList<IStorageFile>> OpenFilePickerAsync(FilePickerOpenOptions options) =>
        throw new NotSupportedException();

    public Task<OpenFilePickerResult> OpenFilePickerWithResultAsync(
        FilePickerOpenOptions options
    ) => throw new NotSupportedException();

    public Task<IReadOnlyList<IStorageFolder>> OpenFolderPickerAsync(
        FolderPickerOpenOptions options
    ) => throw new NotSupportedException();

    public Task<IStorageBookmarkFile?> OpenFileBookmarkAsync(string bookmark) =>
        throw new NotSupportedException();

    public Task<IStorageBookmarkFolder?> OpenFolderBookmarkAsync(string bookmark) =>
        throw new NotSupportedException();

    public Task<IStorageFile?> TryGetFileFromPathAsync(Uri filePath) =>
        throw new NotSupportedException();

    public Task<IStorageFolder?> TryGetFolderFromPathAsync(Uri folderPath) =>
        throw new NotSupportedException();

    public Task<IStorageFolder?> TryGetWellKnownFolderAsync(WellKnownFolder wellKnownFolder) =>
        throw new NotSupportedException();

    /// <summary>A file the user chose. The program uses only its path.</summary>
    private sealed class Chosen(Uri place) : IStorageFile
    {
        public string Name => place.Segments[^1];

        public Uri Path => place;

        public bool CanBookmark => false;

        public void Dispose() { }

        public Task<Stream> OpenReadAsync() => throw new NotSupportedException();

        public Task<Stream> OpenWriteAsync() => throw new NotSupportedException();

        public Task<StorageItemProperties> GetBasicPropertiesAsync() =>
            throw new NotSupportedException();

        public Task<string?> SaveBookmarkAsync() => throw new NotSupportedException();

        public Task<IStorageFolder?> GetParentAsync() => throw new NotSupportedException();

        public Task DeleteAsync() => throw new NotSupportedException();

        public Task<IStorageItem?> MoveAsync(IStorageFolder destination) =>
            throw new NotSupportedException();
    }
}
