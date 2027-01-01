using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using QPortico.Core.Terminal;

namespace QPortico.Core.Util.Os;

/// <summary>
/// A program on Linux or macOS. It has a session of its own, so it cannot open the terminal that this program may have
/// been started from, and one signal reaches it with all it has started. .NET's own <c>Process</c> gives no session.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only UnixTraits calls this class."
)]
internal sealed class UnixProgram : LocalProgram
{
    private readonly Lock _lock = new();
    private readonly UnixSpawn _system;
    private readonly AnonymousPipeServerStream _input = new(PipeDirection.Out);
    private readonly AnonymousPipeServerStream _output = new(PipeDirection.In);
    private readonly AnonymousPipeServerStream _errors = new(PipeDirection.In);
    private PosixSignalRegistration? _watch;

    /// <summary>The number of the program and of its group; 0 before the start and once it has ended.</summary>
    private int _number;

    private UnixProgram(UnixSpawn system) => _system = system;

    public override Stream Input => _input;

    public override Stream Output => _output;

    public override Stream Errors => _errors;

    /// <summary>Starts a program.</summary>
    /// <exception cref="IOException">The system does not start it.</exception>
    internal static UnixProgram Start(ProgramStart start, UnixSpawn system)
    {
        start.RequireWhole();
        var program = new UnixProgram(system);
        try
        {
            program.Run(start);
            return program;
        }
        catch
        {
            program._watch?.Dispose();
            program._input.Dispose();
            program._output.Dispose();
            program._errors.Dispose();
            throw;
        }
        finally
        {
            // The program has its own. With ours open, the end of its output would never come.
            program._input.DisposeLocalCopyOfClientHandle();
            program._output.DisposeLocalCopyOfClientHandle();
            program._errors.DisposeLocalCopyOfClientHandle();
        }
    }

    public override void RequestEnd() => Send(UnixSpawn.HangUp);

    private protected override void Kill() => Send(UnixSpawn.KillNow);

    private void Send(int signal)
    {
        // Under the lock: the number belongs to this program until Look frees it.
        lock (_lock)
        {
            if (_number > 0)
            {
                _ = UnixSpawn.Signal(-_number, signal);
            }
        }
    }

    private void Run(ProgramStart start)
    {
        // Before the start, so that no end is missed.
        _watch = PosixSignalRegistration.Create(PosixSignal.SIGCHLD, _ => Look());
        lock (_lock)
        {
            _number = Spawn(start);
        }
        Look();
    }

    private int Spawn(ProgramStart start)
    {
        int[] files = [Number(_input), Number(_output), Number(_errors)];
        if (files.Any(file => file <= 2))
        {
            throw new IOException("This program has no standard input or output of its own.");
        }
        var actions = Marshal.AllocHGlobal(UnixSpawn.StructureBytes);
        var attributes = Marshal.AllocHGlobal(UnixSpawn.StructureBytes);
        nint[] arguments = [];
        nint[] environment = [];
        try
        {
            arguments = Texts([start.Path, .. start.Arguments]);
            environment = Texts(start.Environment.Select(each => $"{each.Key}={each.Value}"));
            Require(UnixSpawn.CreateActions(actions));
            Require(UnixSpawn.CreateAttributes(attributes));
            try
            {
                for (var to = 0; to < files.Length; to++)
                {
                    Require(UnixSpawn.AddFile(actions, files[to], to));
                }
                if (!_system.ClosesFiles)
                {
                    // .NET marks its own files so that a start closes them; a library need not.
                    Require(UnixSpawn.AddCloseFrom(actions, 3));
                }
                Require(UnixSpawn.AddFolder(actions, UnixCalls.Name(start.Folder)));
                // The runtime ignores SIGPIPE, and a program would inherit that.
                var signals = new byte[128];
                Require(UnixSpawn.FillSignals(signals));
                Require(UnixSpawn.SetUsualSignals(attributes, signals));
                Require(UnixSpawn.SetHeldSignals(attributes, new byte[128]));
                Require(UnixSpawn.SetFlags(attributes, _system.Flags));
                var number = 0;
                Require(
                    CoreFile.WithUsualLimit(() =>
                        UnixSpawn.Start(
                            out number,
                            UnixCalls.Name(start.Path),
                            actions,
                            attributes,
                            arguments,
                            environment
                        )
                    )
                );
                return number;
            }
            finally
            {
                _ = UnixSpawn.FreeActions(actions);
                _ = UnixSpawn.FreeAttributes(attributes);
            }
        }
        catch (EntryPointNotFoundException)
        {
            throw new IOException(
                "The C library of this system has no call for it. Linux needs glibc 2.34."
            );
        }
        finally
        {
            Free(arguments);
            Free(environment);
            Marshal.FreeHGlobal(actions);
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static int Number(AnonymousPipeServerStream pipe) =>
        (int)pipe.ClientSafePipeHandle.DangerousGetHandle();

    /// <summary>Checks for the end, whichever program the signal is about.</summary>
    private void Look()
    {
        lock (_lock)
        {
            if (_number == 0)
            {
                return;
            }
            // New each time: while the program runs, macOS leaves it as it was.
            var information = new byte[256];
            int result;
            do
            {
                result = UnixSpawn.Look(
                    UnixSpawn.OneProgram,
                    (uint)_number,
                    information,
                    UnixSpawn.HasEnded | UnixSpawn.AtOnce | _system.LeaveEnded
                );
            } while (result < 0 && Marshal.GetLastPInvokeError() == UnixCalls.Interrupted);
            if (result == 0 && BitConverter.ToInt32(information, 0) == 0)
            {
                return;
            }
            // While the ended program still holds the number of the group.
            _ = UnixSpawn.Signal(-_number, UnixSpawn.KillNow);
            // A failure means that the system frees ended programs itself and says nothing.
            var isKnown = UnixSpawn.Take(_number, out var status, UnixSpawn.AtOnce) == _number;
            _number = 0;
            Done.TrySetResult(isKnown ? Exit(status) : null);
        }
        _watch?.Dispose();
    }

    private static ProgramExit Exit(int status) =>
        (status & 0x7F) is var signal and not 0
            ? new ProgramExit(128 + signal, SignalName(signal))
            : new ProgramExit((status >> 8) & 0xFF);

    /// <summary>The signals with the same number on both systems.</summary>
    private static string SignalName(int signal) =>
        signal switch
        {
            1 => "HUP",
            2 => "INT",
            3 => "QUIT",
            4 => "ILL",
            6 => "ABRT",
            8 => "FPE",
            9 => "KILL",
            11 => "SEGV",
            13 => "PIPE",
            14 => "ALRM",
            15 => "TERM",
            _ => signal.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>Copies texts for the system, with the null at the end that it needs.</summary>
    private static nint[] Texts(IEnumerable<string> texts) =>
        [.. texts.Select(Marshal.StringToCoTaskMemUTF8), 0];

    /// <summary>Clears and frees them: one can be a password.</summary>
    private static void Free(nint[] texts)
    {
        foreach (var text in texts)
        {
            Marshal.ZeroFreeCoTaskMemUTF8(text);
        }
    }

    private static void Require(int error)
    {
        if (error != 0)
        {
            throw new IOException(
                "The system did not start the program.",
                UnixCalls.Failure(error)
            );
        }
    }
}
