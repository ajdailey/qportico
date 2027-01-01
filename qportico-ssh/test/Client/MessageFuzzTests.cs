using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Wire;

namespace QPortico.Ssh.Tests.Client;

/// <summary>
/// Random damage for every parser: only <see cref="ProtocolException"/> may come out, and no message
/// may reserve much more memory than it brings.
/// </summary>
public sealed class MessageFuzzTests
{
    /// <summary>A failed case costs most of this: the exception and its trace.</summary>
    private const long _memory = 256 * 1_024;

    public static TheoryData<string> Messages =>
        new(HostMessage.All.Select(message => message.Name));

    [Theory]
    [MemberData(nameof(Messages))]
    public void A_damaged_message_gives_only_the_protocol_error(string name)
    {
        var message = HostMessage.All.Single(each => each.Name == name);
        var mutator = new Mutator(Mutator.Seed, [message.Bytes]);
        // The first call of a library loads its tables.
        Record.Exception(() => message.Parse(message.Bytes));
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var bytes = mutator.Next();
            var before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                message.Parse(bytes);
            }
            catch (ProtocolException)
            {
                // The expected end.
            }
            catch (Exception e)
            {
                Assert.Fail($"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}");
            }
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(used < _memory, $"Case {i} of seed {Mutator.Seed} took {used} bytes.");
        }
    }
}
