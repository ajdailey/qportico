using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// Our side of a connection up to the login: version lines, key exchange and the request for the
/// login service. It takes the stream over.
/// </summary>
internal sealed class Attempt(Stream stream, Offers? offers = null) : IAsyncDisposable
{
    private MessageLink? _link;

    /// <summary>The connection, once <see cref="ExchangeAsync"/> has begun with the keys.</summary>
    internal MessageLink Link => _link!;

    internal TestLog Log { get; init; } = new();

    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>When new keys are due; null for the limits of the program.</summary>
    internal RekeyPolicy? Policy { get; init; }

    /// <summary>Decides on the host's key; trusts it when the test says nothing.</summary>
    internal Func<HostIdentity, CancellationToken, Task> Decide { get; init; } =
        (_, _) => Task.CompletedTask;

    internal Func<string, KeyAgreement> CreateAgreement { get; init; } = KeyAgreement.Create;

    internal byte[] Cookie { get; init; } = RandomBytes.Create(KeyExchangeInit.CookieLength);

    /// <summary>The line of ours that a recorded exchange was signed over.</summary>
    internal byte[]? OurVersion { get; init; }

    /// <summary>Ends the exchange.</summary>
    internal CancellationToken Cancel { get; init; } = CancellationToken.None;

    /// <summary>What the host said it supports, if it did.</summary>
    internal ExtensionInfo? Extensions { get; private set; }

    internal async Task<ExchangeResult> ExchangeAsync()
    {
        var versions = await Identification.ExchangeAsync(stream, Log, Cancel);
        if (OurVersion is not null)
        {
            versions = versions with { Client = OurVersion };
        }
        _link = new MessageLink(stream, versions, offers ?? new Offers(), Log, Time, Policy)
        {
            CreateAgreement = CreateAgreement,
            Cookie = Cookie,
        };
        return await _link.ExchangeAsync(Decide, Cancel);
    }

    /// <summary>Asks for the login service, encrypted, and returns the name the host accepts.</summary>
    internal async Task<string> RequestServiceAsync()
    {
        await SendRequestAsync();
        while (true)
        {
            var payload = await Link.ReadAsync(CancellationToken.None);
            if (payload.Span[0] != MessageType.ExtensionInfo)
            {
                return Service.ParseAccept(payload.Span);
            }
            Extensions = ExtensionInfo.Parse(payload.Span);
        }
    }

    private ValueTask SendRequestAsync() =>
        Link.SendAsync(
            Service.Login,
            static (ref writer, name) => Service.WriteRequest(ref writer, name),
            CancellationToken.None
        );

    public async ValueTask DisposeAsync()
    {
        _link?.Dispose();
        await stream.DisposeAsync();
    }
}
