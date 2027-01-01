namespace QPortico.Terminal.Tests;

/// <summary>Measures the managed memory of the process that is in use.</summary>
internal static class LiveMemory
{
    /// <summary>
    /// Frees and compacts all there is, and returns the rest. <c>GC.GetTotalMemory</c> counted large arrays on macOS
    /// (arm64, .NET 10.0.16) twice.
    /// </summary>
    internal static long Measure()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        var info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        return info.HeapSizeBytes - info.FragmentedBytes;
    }
}
