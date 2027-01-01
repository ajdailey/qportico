using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>Reading and sending at once, for long enough that every order comes up.</summary>
public sealed class TwoFlowsTests
{
    /// <summary>
    /// Both flows at work, with new keys all the time that either side asks for. The stream refuses
    /// two reads or two writes at once, and a cipher used by two flows opens nothing on the other
    /// side.
    /// </summary>
    [Theory]
    [MemberData(nameof(NewKeysTests.Ciphers), MemberType = typeof(NewKeysTests))]
    public async Task Two_flows_never_use_a_direction_at_once(string cipher, bool strict)
    {
        const int many = 400;
        for (var seed = 0; seed < 5; seed++)
        {
            await using var open = await OpenLink.CreateAsync(
                policy: new RekeyPolicy(TimeProvider.System) { MostPackets = 7 },
                strict: strict,
                cipher: cipher,
                room: 2
            );
            var random = new SeededRandom(seed);
            var asks = Enumerable.Range(0, 9).Select(_ => random.Next(many)).ToHashSet();

            var closed = false;

            // The first flow to run waits soon, so all three run side by side.
            var reading = ReadManyAsync();
            var playing = PlayAsync();
            var sending = SendManyAsync();
            await Extensions.Together(
                $"Seed {seed}",
                ("client reads", reading),
                ("host", playing),
                ("client sends", sending),
                ("close", CloseAsync())
            );
            Assert.Equal(many, await reading);

            async Task CloseAsync()
            {
                await Task.WhenAll(playing, sending);
                Volatile.Write(ref closed, true);
                open.Link.Close();
            }

            async Task PlayAsync()
            {
                var received = 0;
                for (var i = 0; i < many; i++)
                {
                    if (asks.Contains(i))
                    {
                        await open.Host.SendInitAsync();
                        await ReadToInitAsync();
                        await open.Host.ReplyAsync();
                        await open.Host.NewKeysAsync();
                    }
                    await open.Host.SendAsync(OpenLink.Data(i));
                    await ReadOneAsync();
                }
                while (received < many)
                {
                    await ReadOneAsync();
                }

                async Task ReadToInitAsync()
                {
                    var message = await open.Host.ReadAnyAsync();
                    while (message[0] != MessageType.KeyExchangeInit)
                    {
                        Assert.Equal(received++, OpenLink.Number(message));
                        message = await open.Host.ReadAnyAsync();
                    }
                    open.Host.TakeInit(message);
                }

                async Task ReadOneAsync()
                {
                    if (received == many)
                    {
                        return;
                    }
                    var message = await open.Host.ReadAnyAsync();
                    if (message[0] == MessageType.KeyExchangeInit)
                    {
                        open.Host.TakeInit(message);
                        await open.Host.SendInitAsync();
                        await open.Host.ReplyAsync();
                        await open.Host.NewKeysAsync();
                        return;
                    }
                    Assert.Equal(received++, OpenLink.Number(message));
                }
            }

            async Task SendManyAsync()
            {
                for (var i = 0; i < many; i++)
                {
                    await open.SendAsync(i);
                }
            }

            // The last messages of the other flow can need another exchange, so it reads to the end.
            async Task<int> ReadManyAsync()
            {
                var count = 0;
                while (true)
                {
                    try
                    {
                        Assert.Equal(count, await open.ReadAsync());
                        count++;
                    }
                    catch (IOException) when (Volatile.Read(ref closed))
                    {
                        return count;
                    }
                }
            }
        }
    }
}
