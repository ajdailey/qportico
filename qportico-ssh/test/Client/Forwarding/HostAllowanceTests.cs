using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

public sealed class HostAllowanceTests
{
    [Fact]
    public void It_ends_and_comes_back_one_by_one_and_never_above_the_most()
    {
        var time = new ManualTime();
        var each = TimeSpan.FromSeconds(1);
        var allowance = new HostAllowance(3, each, time);

        Assert.Equal(3, Take());
        time.Advance(each - TimeSpan.FromTicks(1));
        Assert.Equal(0, Take());
        time.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, Take());
        // The half that is left counts for the next one.
        time.Advance(each * 1.5);
        Assert.Equal(1, Take());
        time.Advance(each * 0.5);
        Assert.Equal(1, Take());
        time.Advance(each * 100);
        Assert.Equal(3, Take());
        time.Advance(each * 3);

        Assert.Equal(2, Take(spared: 1));
        Assert.Equal(1, Take());
        time.Advance(each);
        Assert.Equal(0, Take(spared: 1));
        Assert.Equal(1, Take());

        int Take(int spared = 0)
        {
            var count = 0;
            while (allowance.TryTake(spared))
            {
                count++;
            }
            return count;
        }
    }
}
