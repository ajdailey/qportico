namespace QPortico.Core.Tests;

/// <summary>Shared test settings.</summary>
internal static class TestSettings
{
    /// <summary>
    /// The longest wait for an event, which costs nothing when the test passes. The variable
    /// <c>QPORTICO_TEST_WAIT_SECONDS</c> raises it on a slow host.
    /// </summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(
        int.TryParse(
            Environment.GetEnvironmentVariable("QPORTICO_TEST_WAIT_SECONDS"),
            out var seconds
        )
            ? seconds
            : 30
    );
}
