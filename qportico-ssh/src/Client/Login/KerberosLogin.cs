using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Kerberos;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The user's Kerberos ticket (RFC 4462 Sec 3). The token is made before the host is asked, so that a user
/// without a ticket loses no attempt. Each side sends one token.
/// </summary>
/// <param name="host">The host as the user named it.</param>
/// <param name="dialog">Sends the requests.</param>
/// <param name="sessionId">The identifier of the connection.</param>
/// <param name="questions">Stops the clock and watches the connection during the wait.</param>
/// <param name="parts">Has the tickets, runs the work and learns why there is no login.</param>
/// <param name="cancel">Ends the login.</param>
internal sealed class KerberosLogin(
    string host,
    LoginDialog dialog,
    ReadOnlyMemory<byte> sessionId,
    LoginQuestions questions,
    LoginParts parts,
    CancellationToken cancel
) : ILoginMethod
{
    /// <summary>The longest wait for the realm's server.</summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private bool _hasError;
    private bool _hasErrorToken;

    public string Name => LoginRequests.Kerberos;

    public bool Spent { get; private set; }

    /// <summary>
    /// Asks for no ticket, because of the route: the system's library asks the local DNS for the host, also without a
    /// ticket, and the realm's server.
    /// </summary>
    internal bool IsOff { get; init; }

    public async Task<bool> TryAsync()
    {
        Spent = true;
        if (HostService.NameOf(host) is not { } name)
        {
            parts.Log.Information("Kerberos is not used: the host has no name for a service");
            return false;
        }
        if (IsOff)
        {
            dialog.HasSkippedKerberos = true;
            parts.Log.Information(
                "Kerberos is not used: it would show the host's name past the route"
            );
            return false;
        }
        using var context = await OpenAsync(name).ConfigureAwait(false);
        if (context is null)
        {
            return false;
        }
        var answer = await dialog
            .RequestAsync(
                dialog.User,
                static (ref writer, user) => LoginRequests.WriteKerberos(ref writer, user),
                continues: true
            )
            .ConfigureAwait(false);
        if (answer.Result == LoginResult.Continues)
        {
            KerberosResponse.Check(answer.Payload.Span);
            answer = await dialog
                .RequestAsync(
                    context.Token,
                    static (ref writer, token) =>
                        LoginRequests.WriteKerberosToken(ref writer, token.Span),
                    continues: true,
                    next: MessageType.KerberosToken,
                    note: Take
                )
                .ConfigureAwait(false);
        }
        if (answer.Result == LoginResult.Continues)
        {
            // The next request ends this method for the host, too.
            using var mic = Finish(context, KerberosToken.Parse(answer.Payload.Span));
            if (mic is null)
            {
                return false;
            }
            answer = await dialog
                .RequestAsync(
                    mic,
                    static (ref writer, code) =>
                        LoginRequests.WriteKerberosMic(ref writer, code.Span),
                    note: Take
                )
                .ConfigureAwait(false);
        }
        return answer.Result == LoginResult.Accepted;
    }

    private Secret? Finish(IKerberosContext context, ReadOnlySpan<byte> token)
    {
        var buffer = new byte[WireLimits.Packet];
        var writer = new WireWriter(buffer);
        LoginRequests.WriteKerberosBinding(ref writer, sessionId.Span, dialog.User);
        try
        {
            return context.Finish(token, writer.Written);
        }
        catch (Exception e)
        {
            // It has the trusted key and not the realm's: a wrong setting of the host, or an attack.
            parts.Log.Warning(
                $"The host did not prove its name by Kerberos: {ShownText.Of(e.Message)}"
            );
            return null;
        }
    }

    /// <summary>Takes the host's reasons, which come before its refusal, each at most once.</summary>
    private bool Take(ReadOnlyMemory<byte> payload)
    {
        switch (payload.Span[0])
        {
            case MessageType.KerberosError when !_hasError:
                _hasError = true;
                var error = KerberosError.Parse(payload.Span);
                parts.Log.Information(
                    $"The host does not take the ticket ({error.Major}, {error.Minor}): "
                        + ShownText.Of(error.Text)
                );
                return true;
            case MessageType.KerberosErrorToken when !_hasErrorToken:
                // Only the library could read it, and the login by this ticket is over.
                _hasErrorToken = true;
                return true;
            default:
                return false;
        }
    }

    private async Task<IKerberosContext?> OpenAsync(string name)
    {
        using var late = new CancellationTokenSource(Bound, parts.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(late.Token, cancel);
        try
        {
            return await questions
                .WaitAsync(_ => RunAsync(name), either.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (late.IsCancellationRequested && !questions.IsOver)
        {
            parts.Log.Warning($"Kerberos is not used: no answer within {Bound.TotalSeconds} s");
        }
        catch (Exception e) when (!questions.IsOver)
        {
            parts.Log.Information($"Kerberos is not used: {ShownText.Of(e.Message)}");
        }
        return null;
    }

    /// <summary>
    /// Runs the system's library on a worker, as it blocks and cannot be stopped. It can end long after the
    /// login; whoever waits here then disposes the result.
    /// </summary>
    private Task<IKerberosContext> RunAsync(string name)
    {
        var done = new TaskCompletionSource<IKerberosContext>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var started = parts.Workers.TryStart("kerberos", closing =>
        {
            try
            {
#pragma warning disable CA2000 // Whoever waits for it owns it.
                done.SetResult(parts.Kerberos.Open(name));
#pragma warning restore CA2000
            }
            catch (Exception e)
            {
                done.SetException(e);
                // Nobody may be left to look at it.
                _ = done.Task.Exception;
            }
            return Task.CompletedTask;
        });
        return started
            ? done.Task
            : throw new OperationCanceledException("The program is closing.");
    }
}
