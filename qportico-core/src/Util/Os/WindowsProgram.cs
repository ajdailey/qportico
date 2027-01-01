using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using QPortico.Core.Terminal;

namespace QPortico.Core.Util.Os;

/// <summary>
/// A program on Windows, without a window. It is in a <see cref="WindowsJob"/> with all it starts. A program that it
/// starts before it is in the job is not found.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only WindowsTraits calls this class."
)]
internal sealed class WindowsProgram : LocalProgram
{
    private readonly Process _process;
    private readonly WindowsJob _job;

    private WindowsProgram(Process process, WindowsJob job) => (_process, _job) = (process, job);

    public override Stream Input => _process.StandardInput.BaseStream;

    public override Stream Output => _process.StandardOutput.BaseStream;

    public override Stream Errors => _process.StandardError.BaseStream;

    /// <summary>Starts a program.</summary>
    /// <exception cref="IOException">The system does not start it.</exception>
    internal static WindowsProgram Start(ProgramStart start)
    {
        start.RequireWhole();
        WindowsJob? job = null;
        Process? process = null;
        try
        {
#pragma warning disable CA2000 // The program owns it, or the catch below disposes it.
            job = new WindowsJob();
#pragma warning restore CA2000
            var information = new ProcessStartInfo(start.Path, start.Arguments)
            {
                WorkingDirectory = start.Folder,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            information.Environment.Clear();
            foreach (var (name, value) in start.Environment)
            {
                information.Environment[name] = value;
            }
            process = Process.Start(information)!;
            var isInJob = job.TryAdd(process.SafeHandle);
            var error = Marshal.GetLastPInvokeError();
            if (!isInJob && !process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                throw new Win32Exception(error);
            }
            var program = new WindowsProgram(process, job);
            _ = program.WatchAsync();
            return program;
        }
        catch (Exception e)
        {
            process?.Dispose();
            job?.Dispose();
            if (e is Win32Exception or InvalidOperationException)
            {
                throw new IOException("The system did not start the program.", e);
            }
            throw;
        }
    }

    public override void RequestEnd() => Kill();

    private protected override void Kill() => _job.End();

    private protected override void Free()
    {
        _job.Dispose();
        if (Ended.IsCompleted)
        {
            _process.Dispose();
        }
    }

    /// <summary>Waits for the end, then ends what the program has started.</summary>
    private async Task WatchAsync()
    {
        ProgramExit? exit = null;
        try
        {
            await _process.WaitForExitAsync().ConfigureAwait(false);
            exit = new ProgramExit(_process.ExitCode);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // The system does not say how it ended.
        }
        finally
        {
            Kill();
            await _job.EndedAsync(Patience).ConfigureAwait(false);
            Done.TrySetResult(exit);
        }
    }
}
