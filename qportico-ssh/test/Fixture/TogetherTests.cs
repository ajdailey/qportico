namespace QPortico.Ssh.Tests.Fixture;

/// <summary>What <see cref="Extensions"/> reports when flows that need each other fail.</summary>
public sealed class TogetherTests
{
    /// <summary>
    /// The flow that fails is often the one that waited in vain; the one that stalled is the cause.
    /// </summary>
    [Fact]
    public async Task A_failure_names_the_flows_that_have_not_ended()
    {
        var stalled = new TaskCompletionSource();
        try
        {
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Extensions.Together(
                    "Mock",
                    ("host", Task.FromException(new TimeoutException("no answer"))),
                    ("client sends", stalled.Task),
                    ("client reads", Task.CompletedTask)
                )
            );

            Assert.Equal("Mock, host: no answer; no end of client sends", e.Message);
        }
        finally
        {
            stalled.SetResult();
        }
    }
}
