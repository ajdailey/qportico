using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Connects through a jump host: logs in there, and has it connect to the host, whose name it looks up. The login is
/// made once and serves a second connection too. One flow uses it, for one login. Dispose it after the last stream it
/// gave.
/// </summary>
/// <param name="jump">The jump host.</param>
/// <param name="questions">The user's questions for the host behind it.</param>
/// <param name="timer">The clock of the login on the host behind it. It stands still during the login here.</param>
/// <param name="parts">What a login needs from the program.</param>
internal sealed class JumpDialer(
    SshTarget jump,
    ISshQuestions questions,
    LoginTimer timer,
    LoginParts parts
) : IDialer, IAsyncDisposable
{
    private Connection? _connection;
    private Channel? _channel;

    /// <inheritdoc/>
    public async Task<Dialed> DialAsync(
        string host,
        int port,
        TimeSpan left,
        CancellationToken cancel
    )
    {
        try
        {
            _connection ??= await timer.StandStillAsync(LogInAsync).ConfigureAwait(false);
            _channel = await _connection.OpenWayAsync(host, port, cancel).ConfigureAwait(false);
        }
        catch (SshException e)
        {
            throw e.At(jump);
        }
        catch (OperationCanceledException e) when (timer.Expired)
        {
            // Of the host behind: the login on the jump host has succeeded.
            throw new SshException(
                SshFailure.TimedOut,
                $"The jump host {jump.Address} had no connection to {host} port {port} in time.",
                e
            )
            {
                Limit = timer.Limit,
            };
        }
        return new Dialed(
            new JumpStream(_channel, jump),
            $"{ShownText.Of(host)} port {port} through {ShownText.Of(jump.Address)}",
            Peer: null
        );
    }

    /// <summary>
    /// Ends the connection to the jump host once the channel is closed there. A jump host that takes nothing delays it
    /// by <see cref="Connection.GoodbyeLimit"/> twice.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_connection is null)
        {
            return;
        }
        if (_channel is { } channel)
        {
            channel.Dispose();
            await channel
                .Left.WaitAsync(Connection.GoodbyeLimit, parts.Time)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        await _connection.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<Connection> LogInAsync()
    {
        // No program runs there, so nothing there may use the agent.
        var target = jump with { AgentForwarding = null };
        var log = new JumpLog(parts.Log, jump);
        var asked = questions.ForJump(jump);
        var login = await new LoginAttempt(target, asked, parts with { Log = log })
            .RunAsync(timer.Token)
            .ConfigureAwait(false);
        // Kept before anything else can fail.
        _connection = Connection.Start(login, target, log, parts.Workers, parts.Time);
        var protection = login.Protection;
        var exchange = protection.KeyExchange;
        if (protection.Level == KeyExchangeProtection.Classical || protection.Weak.Count > 0)
        {
            asked.WarnJumpProtection(protection);
        }
        if (protection.Level == KeyExchangeProtection.Classical)
        {
            log.Warning($"Its key exchange has no post-quantum protection: {exchange}");
        }
        return _connection;
    }
}
