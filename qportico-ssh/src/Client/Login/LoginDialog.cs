using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The requests of one login and the host's answers (RFC 4252). One flow uses it. It counts what a host
/// could send without an end.
/// </summary>
/// <param name="link">The connection, after the first key exchange.</param>
/// <param name="user">The user to log in.</param>
/// <param name="questions">Shows the host's banners.</param>
/// <param name="log">Learns how many banners were left out.</param>
/// <param name="cancel">Ends the login.</param>
internal sealed class LoginDialog(
    MessageLink link,
    string user,
    ISshQuestions questions,
    IClientLog log,
    CancellationToken cancel
)
{
    /// <summary>The requests a host can refuse, or take as a part. Most hosts end it earlier.</summary>
    internal const int MostAttempts = 64;

    internal const int MostBanners = 8;

    /// <summary>One after the keys, one before the end of the login, and one to spare.</summary>
    internal const int MostExtensions = 3;

    private int _attempts;
    private int _banners;
    private int _extensions;

    internal string User => user;

    /// <summary>The methods in the host's last list.</summary>
    internal IReadOnlyList<string> Methods { get; private set; } = [];

    /// <summary>The signature algorithms the host takes; null when it does not say.</summary>
    internal IReadOnlyList<string>? SignatureAlgorithms { get; private set; }

    /// <summary>Whether the host takes the login that names its key.</summary>
    internal bool TakesHostBound { get; private set; }

    /// <summary>Whether the host has refused a credential.</summary>
    internal bool HasRefused { get; private set; }

    /// <summary>Whether Kerberos was left out because of the route; a refused login says so.</summary>
    internal bool HasSkippedKerberos { get; set; }

    /// <summary>Asks for the login service, and then for the methods the host takes.</summary>
    /// <returns>Whether the host lets the user in without a credential.</returns>
    internal async Task<bool> StartAsync()
    {
        await link.SendAsync(
                Service.Login,
                static (ref writer, name) => Service.WriteRequest(ref writer, name),
                cancel
            )
            .ConfigureAwait(false);
        var accepted = Service.ParseAccept((await ReadAsync().ConfigureAwait(false)).Span);
        if (accepted != Service.Login)
        {
            throw new ProtocolException($"The host accepts {accepted}, which was not asked for.");
        }
        var answer = await RequestAsync(user, static (ref writer, name) =>
                LoginRequests.WriteNone(ref writer, name)
            )
            .ConfigureAwait(false);
        // It was a question and no attempt.
        _attempts = 0;
        HasRefused = false;
        return answer.Result == LoginResult.Accepted;
    }

    /// <summary>Sends a request and reads the answer.</summary>
    /// <param name="state">What the request is made from.</param>
    /// <param name="write">Writes it.</param>
    /// <param name="continues">
    /// Whether the method goes on with a message of its own; without it that message ends the login.
    /// </param>
    /// <param name="secret">Whether the size of the packet must not show that of the request.</param>
    /// <param name="next">The type of that message.</param>
    /// <param name="note">
    /// Takes a message of the method that can come before the answer; false when it is none.
    /// </param>
    /// <exception cref="ProtocolException">The host broke a rule.</exception>
    /// <exception cref="SshException">The host ended the login, or refuses without an end.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task<LoginAnswer> RequestAsync<T>(
        T state,
        MessageWriter<T> write,
        bool continues = false,
        bool secret = false,
        byte next = MessageType.PublicKeyOk,
        Func<ReadOnlyMemory<byte>, bool>? note = null
    )
    {
        await link.SendAsync(state, write, cancel, secret ? PacketCipher.LargestMultiple : 0)
            .ConfigureAwait(false);
        ReadOnlyMemory<byte> payload;
        do
        {
            payload = await ReadAsync().ConfigureAwait(false);
        } while (note?.Invoke(payload) == true);
        switch (payload.Span[0])
        {
            case MessageType.LoginSuccess:
                Payload.Empty(payload.Span, MessageType.LoginSuccess);
                return new LoginAnswer(LoginResult.Accepted, default);
            case MessageType.LoginFailure:
                return new LoginAnswer(Take(LoginFailure.Parse(payload.Span)), default);
            // 60, the usual one, has a meaning for each method.
            case var type when continues && type == next:
                return new LoginAnswer(LoginResult.Continues, payload);
            default:
                throw new ProtocolException($"Message {payload.Span[0]} is no answer to a login.");
        }
    }

    /// <summary>The end of a login without a credential left.</summary>
    /// <param name="mismatch">Set when only SHA-1 would do.</param>
    internal SshException Refusal(SshMismatch? mismatch = null) =>
        new(
            SshFailure.LoginRefused,
            "The host did not accept the login. It takes: "
                + string.Join(", ", Methods.Take(Transport.Negotiation.MostNames))
        )
        {
            Mismatch = mismatch,
            HasSkippedKerberos = HasSkippedKerberos,
        };

    /// <summary>
    /// Finds the host's own reason for the end of the connection. It can have arrived unread: during a
    /// question nothing is read, and a request to a closed connection fails first.
    /// </summary>
    /// <param name="failure">What ended the login.</param>
    /// <returns>The host's reason, or <paramref name="failure"/>.</returns>
    internal async Task<Exception> ExplainAsync(Exception failure)
    {
        if (failure is IOException and not SshException)
        {
            try
            {
                while (true)
                {
                    await link.ReadAsync(cancel).ConfigureAwait(false);
                }
            }
            catch (SshException e)
            {
                failure = e;
            }
            catch (Exception)
            {
                // There is no reason to read, and the first failure says enough.
            }
        }
        // Hosts end the connection after too many wrong passwords.
        return
            HasRefused
            && failure is SshException { Failure: SshFailure.ConnectionLost, JumpHost: null }
            ? new SshException(SshFailure.LoginRefused, failure.Message, failure)
            {
                HasSkippedKerberos = HasSkippedKerberos,
            }
            : failure;
    }

    private LoginResult Take(LoginFailure failure)
    {
        Methods = failure.Methods;
        HasRefused |= !failure.PartialSuccess;
        if (++_attempts >= MostAttempts)
        {
            throw Refusal();
        }
        return failure.PartialSuccess ? LoginResult.Partial : LoginResult.Refused;
    }

    /// <summary>Reads the next message that is an answer.</summary>
    private async Task<ReadOnlyMemory<byte>> ReadAsync()
    {
        while (true)
        {
            var payload = await link.ReadAsync(cancel).ConfigureAwait(false);
            switch (payload.Span[0])
            {
                case MessageType.Banner:
                    Show(Banner.Parse(payload.Span));
                    break;
                case MessageType.ExtensionInfo:
                    if (++_extensions > MostExtensions)
                    {
                        throw new ProtocolException("The host sends its extensions too often.");
                    }
                    var extensions = ExtensionInfo.Parse(payload.Span);
                    SignatureAlgorithms = extensions.SignatureAlgorithms;
                    TakesHostBound = extensions.HostBoundLogin;
                    break;
                default:
                    return payload;
            }
        }
    }

    private void Show(Banner banner)
    {
        if (++_banners <= MostBanners)
        {
            questions.ShowBanner(banner.Text);
        }
        else if (_banners == MostBanners + 1)
        {
            log.Information(
                $"The host sends more than {MostBanners} banners; the rest is not shown"
            );
        }
    }
}
