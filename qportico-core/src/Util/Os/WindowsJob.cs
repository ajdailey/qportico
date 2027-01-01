using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QPortico.Core.Util.Os;

/// <summary>
/// Programs that Windows ends together, also when this program crashes: the job ends with its last handle. Callable from
/// any thread.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only WindowsTraits calls this class."
)]
internal sealed class WindowsJob : IDisposable
{
    // JobObjectExtendedLimitInformation; its size and the place of its flags on 64 bits; JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE.
    private const int _limits = 9;
    private const int _limitBytes = 144;
    private const int _flagsAt = 16;
    private const int _endWithHandle = 0x2000;

    // JobObjectBasicProcessIdList: how many there are, how many follow, and their numbers of 64 bits.
    private const int _members = 3;
    private const int _countAt = 4;
    private const int _membersAt = 8;

    /// <summary>The most programs whose end is waited for.</summary>
    private const int _mostMembers = 1024;

    /// <summary>Between two looks at a program that is ending, which takes some milliseconds.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(5);

    /// <summary>SYNCHRONIZE and PROCESS_QUERY_LIMITED_INFORMATION.</summary>
    private const uint _wait = 0x0010_1000;

    /// <summary>WAIT_TIMEOUT: the program has not let go of everything.</summary>
    private const uint _runs = 0x102;

    private readonly SafeFileHandle _job;
    private readonly Lock _lock = new();
    private readonly List<SafeProcessHandle> _ending = [];

    /// <exception cref="Win32Exception">The system makes none.</exception>
    internal WindowsJob()
    {
        _job = CreateJob(0, 0);
        var limits = new byte[_limitBytes];
        BitConverter.TryWriteBytes(limits.AsSpan(_flagsAt), _endWithHandle);
        if (_job.IsInvalid || !SetJob(_job, _limits, limits, limits.Length))
        {
            var error = Marshal.GetLastPInvokeError();
            _job.Dispose();
            throw new Win32Exception(error);
        }
    }

    /// <summary>Takes a program, and with it all it starts from now on.</summary>
    /// <returns>False when the system refuses it; the last error says why.</returns>
    internal bool TryAdd(SafeProcessHandle process) => AddToJob(_job, process);

    /// <summary>Kills every program in it. Returns at once; <see cref="EndedAsync"/> waits.</summary>
    internal void End()
    {
        lock (_lock)
        {
            try
            {
                // Before, because the system can drop a program from the list before it has let go of its files. After,
                // for one that was started in between.
                Watch();
                _ = EndJob(_job, 1);
                Watch();
            }
            catch (ObjectDisposedException)
            {
                // The end of the handle has ended the job.
            }
        }
    }

    /// <summary>Waits until the programs that <see cref="End"/> has killed hold nothing any more.</summary>
    /// <param name="bound">The longest wait: the system cannot end one that waits for a network drive.</param>
    internal async Task EndedAsync(TimeSpan bound)
    {
        SafeProcessHandle[] ending;
        lock (_lock)
        {
            ending = [.. _ending];
            _ending.Clear();
        }
        var start = Stopwatch.GetTimestamp();
        foreach (var each in ending)
        {
            using (each)
            {
                while (Look(each, 0) == _runs && Stopwatch.GetElapsedTime(start) < bound)
                {
                    await Task.Delay(_pause).ConfigureAwait(false);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _job.Dispose();
            _ending.ForEach(each => each.Dispose());
            _ending.Clear();
        }
    }

    /// <summary>Opens the programs that are in the job now.</summary>
    private void Watch()
    {
        var list = new byte[_membersAt + (_mostMembers * sizeof(long))];
        // It fails when there are more, and still gives those that fit.
        _ = ReadJob(_job, _members, list, list.Length, 0);
        var count = Math.Min(BitConverter.ToInt32(list, _countAt), _mostMembers);
        for (var i = 0; i < count; i++)
        {
            var number = (uint)BitConverter.ToInt64(list, _membersAt + (i * sizeof(long)));
            var process = OpenProcess(_wait, false, number);
            // The number can belong to another program by now.
            if (process.IsInvalid || !IsInJob(process, _job, out var isMember) || !isMember)
            {
                process.Dispose();
                continue;
            }
            _ending.Add(process);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateJob(nint access, nint name);

    [DllImport("kernel32.dll", EntryPoint = "SetInformationJobObject", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetJob(SafeFileHandle job, int kind, byte[] limits, int length);

    [DllImport("kernel32.dll", EntryPoint = "QueryInformationJobObject")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadJob(
        SafeFileHandle job,
        int kind,
        [Out] byte[] information,
        int length,
        nint written
    );

    [DllImport("kernel32.dll", EntryPoint = "AssignProcessToJobObject", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddToJob(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll", EntryPoint = "TerminateJobObject")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndJob(SafeFileHandle job, uint status);

    [DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeProcessHandle OpenProcess(
        uint access,
        [MarshalAs(UnmanagedType.Bool)] bool inherit,
        uint number
    );

    [DllImport("kernel32.dll", EntryPoint = "IsProcessInJob")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsInJob(
        SafeProcessHandle process,
        SafeFileHandle job,
        [MarshalAs(UnmanagedType.Bool)] out bool isMember
    );

    /// <summary>Called with no time to wait, so it never blocks.</summary>
    [DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint Look(SafeProcessHandle process, uint milliseconds);
}
