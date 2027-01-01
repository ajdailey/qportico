using System.Collections.Concurrent;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using QPortico.App.Tests.Session;
using QPortico.Core.Terminal;
using QPortico.Ui.Platform;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>The bitmaps a terminal holds, and when they go.</summary>
public sealed class PictureCacheTests
{
    private readonly ConcurrentQueue<Bitmap> _made = [];
    private readonly PictureCache _cache;

    public PictureCacheTests() =>
        _cache = new PictureCache(picture =>
        {
            var bitmap = PictureBitmap.Create(picture);
            _made.Enqueue(bitmap);
            return bitmap;
        });

    [AvaloniaFact]
    public async Task A_picture_has_one_bitmap_in_all_frames_and_goes_after_the_last()
    {
        var picture = Picture();
        var (first, second) = (Frame(picture, picture), Frame(picture));

        await Show(first);
        await Show(second);

        var bitmap = Assert.Single(_made);
        Assert.Same(bitmap, _cache.Find(picture));
        await Prepare(Frame());
        // The frame before still shows.
        Assert.False(IsDisposed(bitmap));
        _cache.Show(Frame());
        Assert.True(IsDisposed(bitmap));
        Assert.Null(_cache.Find(picture));
    }

    /// <summary>The worst case: every frame has another picture, and none is painted twice.</summary>
    [AvaloniaFact]
    public async Task Changing_pictures_leave_no_more_than_three_frames_of_bitmaps()
    {
        var frames = Enumerable.Range(0, 20).Select(_ => Frame(Picture(), Picture())).ToList();
        await Show(frames[0]);
        for (var i = 1; i < frames.Count - 1; i++)
        {
            // The UI thread took this frame and the worker prepares the next before it shows.
            await Prepare(frames[i]);
            await Prepare(frames[i + 1]);
            Assert.InRange(_cache.Count, 2, 6);
            Assert.All(frames[i - 1].Pictures, Lives);
            _cache.Show(frames[i]);
            Assert.All(frames[i].Pictures, Lives);
            Assert.InRange(_cache.Count, 2, 4);
        }
        Assert.Equal(_cache.Count, _made.Count(bitmap => !IsDisposed(bitmap)));

        void Lives(PicturePlace place) => Assert.False(IsDisposed(_cache.Find(place.Picture!)!));
    }

    [AvaloniaFact]
    public async Task Frames_that_are_never_shown_do_not_add_up()
    {
        for (var i = 0; i < 20; i++)
        {
            await Prepare(Frame(Picture()));
        }

        Assert.Equal(2, _cache.Count);
        Assert.Equal(2, _made.Count(bitmap => !IsDisposed(bitmap)));
    }

    [AvaloniaFact]
    public async Task A_frame_of_1024_pictures_gives_all_of_them_back()
    {
        await Show(Frame([.. Enumerable.Range(0, 1024).Select(_ => Picture())]));
        Assert.Equal(1024, _cache.Count);

        await Show(Frame());

        Assert.Equal(0, _cache.Count);
        Assert.All(_made, bitmap => Assert.True(IsDisposed(bitmap)));
    }

    [AvaloniaFact]
    public async Task A_hidden_terminal_holds_nothing_and_makes_nothing_until_it_shows_again()
    {
        var frame = Frame(Picture());
        await Show(frame);
        await Prepare(Frame(Picture()));

        _cache.SetOpen(false);
        await Prepare(frame);

        Assert.Equal((0, 2), (_cache.Count, _made.Count));
        Assert.All(_made, bitmap => Assert.True(IsDisposed(bitmap)));
        _cache.SetOpen(true);
        await Show(frame);
        Assert.Equal(1, _cache.Count);
        _cache.Close();
        _cache.SetOpen(true);
        await Prepare(frame);
        Assert.Equal((0, 3), (_cache.Count, _made.Count));
    }

    /// <summary>The UI thread goes on while a bitmap is made, and one that comes too late goes at once.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_bitmap_that_is_ready_after_the_terminal_was_hidden_is_dropped(bool again)
    {
        using var copying = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var late = new FakePicture(8, 16, new CellPixels(8, 16))
        {
            Copying = () =>
            {
                copying.Set();
                Assert.True(go.Wait(TestSettings.Bound));
            },
        };
        var work = Prepare(Frame(late, Picture()));
        await Wait.Until(() => copying.IsSet);

        Assert.Null(_cache.Find(late));
        _cache.SetOpen(false);
        _cache.SetOpen(again);
        go.Set();
        await work;

        Assert.Equal(0, _cache.Count);
        Assert.True(IsDisposed(Assert.Single(_made)));
    }

    [AvaloniaFact]
    public async Task A_picture_that_fails_leaves_the_others()
    {
        var good = Picture();
        var bad = new FakePicture(8, 16, new CellPixels(8, 16))
        {
            Copying = () => throw new InvalidOperationException("mock"),
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Prepare(Frame(good, bad)));

        Assert.NotNull(_cache.Find(good));
        _cache.Close();
        Assert.True(IsDisposed(Assert.Single(_made)));
    }

    private static FakePicture Picture() =>
        new(8, 16, new CellPixels(8, 16))
        {
            Copying = () => Assert.False(Dispatcher.UIThread.CheckAccess()),
        };

    private static TerminalFrame Frame(params TerminalPicture[] pictures) =>
        Frames.Of(new TerminalSize(1, 1)) with
        {
            Pictures = [.. pictures.Select(each => new PicturePlace(each, 0, 0, 1, 1, 0, 0))],
        };

    private Task Prepare(TerminalFrame frame) => Task.Run(() => _cache.Prepare(frame));

    private async Task Show(TerminalFrame frame)
    {
        await Prepare(frame);
        _cache.Show(frame);
    }

    private static bool IsDisposed(Bitmap bitmap)
    {
        // The toolkit has no property for it.
        return Record.Exception(() => bitmap.PixelSize) is ObjectDisposedException;
    }
}
