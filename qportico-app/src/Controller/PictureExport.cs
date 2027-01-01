using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.IO;
using QPortico.Core.Logging;
using QPortico.Core.Terminal;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>
/// Copies a picture of a terminal to the clipboard, or saves it as a PNG file. Runs on the UI thread and does
/// the work on a worker, one picture at a time, because each takes up to some hundred megabytes. Only the
/// user's commands start it.
/// </summary>
/// <param name="view">The main window.</param>
/// <param name="services">The shared services.</param>
/// <param name="work">Shows the busy cursor meanwhile.</param>
/// <param name="ifOpen">Drops what it is given once the window has closed.</param>
/// <param name="clock">Gives the time for the name, and measures <see cref="Delay"/>.</param>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "Each job is disposed when it ends."
)]
internal sealed class PictureExport(
    IMainView view,
    AppServices services,
    BusyWork work,
    Action<Action> ifOpen,
    TimeProvider clock
)
{
    /// <summary>The time after which the tab says what goes on and offers to cancel it.</summary>
    internal static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private readonly ILogger _log = services.Logs.CreateLogger<PictureExport>();
    private Job? _job;

    /// <summary>How the work ended.</summary>
    private enum Result
    {
        Done,
        Canceled,
        DriveFull,
        NotAllowed,
        NoFolder,
        Failed,
    }

    /// <summary>Copies the picture <see cref="ISessionView.Picture"/> names now.</summary>
    /// <param name="session">The tab that shows it.</param>
    internal void Copy(SessionController session)
    {
        if (Begin(session, UiText.PictureCopying) is not { } job)
        {
            return;
        }
        IClipboardPicture? prepared = null;
        Run(
            job,
            stop => prepared = view.PreparePicture(job.Picture, stop),
            result =>
            {
                if (result == Result.Done && !job.IsCanceled)
                {
                    view.CopyPicture(prepared!, () => Tell(UiText.NoticeNotCopied));
                    return;
                }
                prepared?.Dispose();
                Tell(job.IsCanceled ? UiText.NoticePictureNotCopied : UiText.NoticeNotCopied);
            }
        );
    }

    /// <summary>
    /// Asks for a file and saves the picture <see cref="ISessionView.Picture"/> names now. The dialog asks
    /// before it returns a file that exists.
    /// </summary>
    /// <param name="session">The tab that shows it.</param>
    internal void Save(SessionController session)
    {
        if (Begin(session, UiText.PictureSaving) is not { } job)
        {
            return;
        }
        // The same digits in every culture, as a name of ours and without anything from the host.
        var time = clock.GetLocalNow().ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        view.AskPictureFile(
            Messages.Format(UiText.PictureFileName, time),
            path =>
            {
                if (path is null || job.IsCanceled)
                {
                    End(job);
                    if (path is not null)
                    {
                        Tell(UiText.NoticePictureNotSaved);
                    }
                    return;
                }
                Run(job, stop => Write(job.Picture, path, stop), result => Report(result, path));
            },
            () =>
            {
                End(job);
                Tell(UiText.NoticePictureFailed);
            }
        );
    }

    /// <summary>Cancels the work for a tab; the user learns that nothing was saved or copied.</summary>
    /// <param name="session">The tab.</param>
    internal void Cancel(SessionController session)
    {
        if (_job?.Session == session)
        {
            _job.Cancel();
        }
    }

    private Job? Begin(SessionController session, UiText text)
    {
        if (session.View.Picture is not { } picture)
        {
            return null;
        }
        if (_job is not null)
        {
            Tell(UiText.NoticePictureBusy);
            return null;
        }
        return _job = new Job(session, picture, text);
    }

    /// <summary>Does the work on a worker and takes its result on the UI thread.</summary>
    private void Run(Job job, Action<CancellationToken> action, Action<Result> done)
    {
        var started = work.Start(
            "picture",
            stop =>
            {
                using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, job.Stop);
                return Try(action, either.Token);
            },
            result =>
            {
                End(job);
                done(result);
            }
        );
        if (!started)
        {
            End(job);
            return;
        }
        services.Workers.TryStart("picture-notice", stop => TellLaterAsync(job, stop));
    }

    private Result Try(Action<CancellationToken> action, CancellationToken stop)
    {
        try
        {
            action(stop);
            return Result.Done;
        }
        catch (OperationCanceledException)
        {
            // The result tells the user; no failure to log.
            return Result.Canceled;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without the message, which has the path.
            _log.LogWarning(FailureText.Quiet(e), "Cannot copy or save a picture");
            return e switch
            {
                UnauthorizedAccessException => Result.NotAllowed,
                DirectoryNotFoundException => Result.NoFolder,
                _ when services.Os.IsDiskFull(e) => Result.DriveFull,
                _ => Result.Failed,
            };
        }
        catch (Exception e)
        {
            // Such as a lack of memory. Without a result the next command would be refused for good.
            _log.LogError(FailureText.Quiet(e), "Copying or saving a picture failed");
            return Result.Failed;
        }
    }

    private void Write(TerminalPicture picture, string path, CancellationToken stop)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new IOException("The dialog returned no full path.");
        }
        var target = ConfiguredPath.Resolve(
            path,
            Path.GetPathRoot(path)!,
            PathKind.FileOrMissing,
            services.Os
        );
        AtomicFile.WriteWithFolderAccess(
            target,
            stream => PngWriter.Write(picture, stream, stop),
            services.Os,
            stop
        );
    }

    private void Report(Result result, string path)
    {
        if (result == Result.Done)
        {
            var shown = HostText.Clean(path, new(HostTextLength.Question));
            ifOpen(() => view.ShowNotice(Messages.Format(UiText.NoticePictureSaved, shown)));
            return;
        }
        Tell(
            result switch
            {
                Result.Canceled => UiText.NoticePictureNotSaved,
                Result.DriveFull => UiText.NoticePictureDriveFull,
                Result.NotAllowed => UiText.NoticePictureNotAllowed,
                Result.NoFolder => UiText.NoticePictureNoFolder,
                _ => UiText.NoticePictureFailed,
            }
        );
    }

    private async Task TellLaterAsync(Job job, CancellationToken stop)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, job.Stop);
        try
        {
            await Task.Delay(Delay, clock, either.Token);
        }
        catch (OperationCanceledException)
        {
            // The work ended first, or the program ends.
            return;
        }
        services.Ui.Post("picture-notice", () =>
        {
            if (_job == job)
            {
                job.Session.ShowWork(
                    new SessionMessage(
                        Messages.Get(job.Text),
                        MessageSeverity.Information,
                        [MessageAction.CancelPicture]
                    )
                );
            }
        });
    }

    private void End(Job job)
    {
        _job = null;
        ifOpen(() => job.Session.ShowWork(null));
        job.Dispose();
    }

    private void Tell(UiText text) => ifOpen(() => view.ShowNotice(Messages.Get(text)));

    /// <summary>One command from the user's choice to its result.</summary>
    private sealed class Job : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        internal Job(SessionController session, TerminalPicture picture, UiText text)
        {
            (Session, Picture, Text) = (session, picture, text);
            Stop = _stop.Token;
        }

        internal SessionController Session { get; }

        /// <summary>The picture as it was when the user chose it; it does not change.</summary>
        internal TerminalPicture Picture { get; }

        /// <summary>Says what goes on.</summary>
        internal UiText Text { get; }

        /// <summary>Canceled by the user, by a closed tab and at the end. Valid after the end too.</summary>
        internal CancellationToken Stop { get; }

        internal bool IsCanceled { get; private set; }

        internal void Cancel()
        {
            IsCanceled = true;
            _stop.Cancel();
        }

        /// <summary>Ends the wait of the notice too.</summary>
        public void Dispose()
        {
            _stop.Cancel();
            _stop.Dispose();
        }
    }
}
