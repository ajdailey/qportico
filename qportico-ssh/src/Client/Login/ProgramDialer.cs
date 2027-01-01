using System.ComponentModel;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Connects through a program of this computer. The user is asked once for a login, which can start it twice. One flow
/// uses it, for one login. Dispose it after the last stream it gave.
/// </summary>
/// <param name="program">What to start.</param>
/// <param name="target">The host it leads to. Its address and user stay readable in the errors.</param>
/// <param name="questions">Asks the user; the clock stands still meanwhile.</param>
/// <param name="parts">Starts the program and reads its errors.</param>
internal sealed class ProgramDialer(
    SshProgram program,
    SshTarget target,
    ISshQuestions questions,
    LoginParts parts
) : IDialer, IAsyncDisposable
{
    private bool _isAllowed;
    private ProgramRun? _run;

    /// <summary>The errors of the last run, see <see cref="SshException.ProgramErrors"/>.</summary>
    internal string Errors => _run?.Errors.Text ?? "";

    /// <inheritdoc/>
    public async Task<Dialed> DialAsync(
        string host,
        int port,
        TimeSpan left,
        CancellationToken cancel
    )
    {
        _isAllowed =
            _isAllowed || await questions.AllowProgramAsync(program, cancel).ConfigureAwait(false);
        if (!_isAllowed)
        {
            throw new SshException(
                SshFailure.ProgramNotAllowed,
                $"The user did not allow the {program}."
            );
        }
        await DisposeAsync().ConfigureAwait(false);
        _run = null;
        cancel.ThrowIfCancellationRequested();
        _run = new ProgramRun(
            Start(),
            program.ToString(),
            new ProgramMask(program.Arguments, target),
            parts
        );
        return new Dialed(
            _run.Stream,
            $"{ShownText.Of(host)} port {port} through the {program}",
            Peer: null
        );
    }

    /// <summary>Returns once the program and those it started have ended.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_run is not null)
        {
            await _run.DisposeAsync().ConfigureAwait(false);
        }
    }

    private LocalProgram Start()
    {
        try
        {
            return parts.Os.StartProgram(
                new ProgramStart(
                    program.Path,
                    program.Arguments,
                    program.Folder,
                    program.Environment
                )
            );
        }
        catch (IOException e)
        {
            // The text of the number alone: the one of the exception can have the path of the home folder.
            var reason = e.InnerException is Win32Exception system
                ? new Win32Exception(system.NativeErrorCode).Message
                : e.Message;
            throw new SshException(
                SshFailure.ProgramNotStarted,
                $"The {program} did not start: {reason}",
                e
            );
        }
    }
}
