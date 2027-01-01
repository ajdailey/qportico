using QPortico.Core.Util.Os;

namespace QPortico.App.Tests;

/// <summary>The running system, where a test says who else can write a file.</summary>
internal sealed class WritersTraits : PassThroughTraits
{
    /// <summary>The answer; null when the rights cannot be read.</summary>
    internal OtherWriters? Writers { get; set; } = OtherWriters.None;

    public override OtherWriters WritersOf(FileStream file) =>
        Writers ?? throw new IOException("mock rights");
}
