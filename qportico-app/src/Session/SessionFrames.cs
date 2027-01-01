using Microsoft.Extensions.Logging;
using QPortico.App.View;
using QPortico.Core.Logging;
using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>
/// The frames of a session on their way to the view. At most one waits for the UI thread. A frame keeps the
/// memory of its pictures, so a terminal that does not show gets frames without them. Members belong to the
/// session's worker unless they say otherwise.
/// </summary>
/// <param name="pictures">Makes the pictures of a frame ready before the frame is published.</param>
/// <param name="log">Receives a failure of that.</param>
internal sealed class SessionFrames(IPictureCache pictures, ILogger log)
{
    private TerminalFrame? _waiting;
    private TerminalFrame? _latest;
    private bool _changed = true;
    private bool _unpublished = true;
    private bool _isShown = true;
    private bool _hasFailed;

    /// <summary>True when the view needs a new frame and took the one before.</summary>
    internal bool IsWanted => _unpublished && Volatile.Read(ref _waiting) is null;

    /// <summary>Notes that the emulator may show something else.</summary>
    internal void Touch()
    {
        _changed = true;
        _unpublished = true;
    }

    /// <summary>Returns what the emulator shows.</summary>
    /// <param name="emulator">The emulator.</param>
    internal TerminalFrame Latest(ITerminalEmulator emulator)
    {
        if (_changed || _latest is null)
        {
            var frame = emulator.Capture();
            _latest = _isShown ? frame : frame.WithoutPictures();
            _changed = false;
        }
        return _latest;
    }

    /// <summary>Captures a frame and leaves it for <see cref="Take"/>.</summary>
    /// <param name="emulator">The emulator.</param>
    internal void Publish(ITerminalEmulator emulator)
    {
        var frame = Latest(emulator);
        Prepare(frame);
        _unpublished = false;
        Volatile.Write(ref _waiting, frame);
    }

    /// <summary>Returns the frame that waits, or null. Any thread can call it.</summary>
    internal TerminalFrame? Take() => Interlocked.Exchange(ref _waiting, null);

    /// <summary>Captures later frames with their pictures or without.</summary>
    /// <param name="shown">True while the terminal shows.</param>
    internal void SetShown(bool shown)
    {
        _isShown = shown;
        Touch();
        if (!shown)
        {
            Forget();
        }
    }

    /// <summary>
    /// Takes the pictures out of the frame that waits. Any thread can call it, also after the worker ended.
    /// </summary>
    internal void DropPictures()
    {
        if (Volatile.Read(ref _waiting) is { } waiting)
        {
            // A frame that replaced it since then is from the worker, which knows whether the terminal shows.
            Interlocked.CompareExchange(ref _waiting, waiting.WithoutPictures(), waiting);
        }
    }

    /// <summary>Forgets the last capture; the frame that waits stays.</summary>
    internal void Forget()
    {
        _latest = null;
        if (!_isShown)
        {
            DropPictures();
        }
    }

    /// <summary>A picture that cannot be drawn shows as an empty frame and does not end the session.</summary>
    private void Prepare(TerminalFrame frame)
    {
        try
        {
            pictures.Prepare(frame);
        }
        catch (Exception e)
        {
            if (!_hasFailed)
            {
                // Once, because each later frame can fail too.
                _hasFailed = true;
                log.LogWarning(FailureText.Quiet(e), "A picture in the terminal cannot be drawn");
            }
        }
    }
}
