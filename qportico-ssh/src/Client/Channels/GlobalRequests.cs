using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>The requests about the whole connection (RFC 4254 Sec 4): ours, and those of the host.</summary>
/// <param name="sender">Sends them and the answers.</param>
internal sealed class GlobalRequests(SendLoop sender)
{
    /// <summary>A host that ignores the keep-alives and sends other things must not make them pile up.</summary>
    internal const int MostKeepAlives = 3;

    /// <summary>Our other requests that wait for an answer.</summary>
    internal const int MostWaiting = 64;

    /// <summary>Its answer goes to nobody.</summary>
    private static readonly OwnRequest _keepAlive = new(
        "keepalive@openssh.com",
        default,
        new HostAnswer()
    );

    private readonly Lock _lock = new();

    /// <summary>Our requests without an answer. The host answers in their order.</summary>
    private readonly Queue<Waiting> _waiting = [];

    private int _keepAlives;
    private SshException? _ended;

    /// <summary>Takes the payload of the host's agreement. Called by the receive flow, before its next message.</summary>
    internal delegate void Agreement(ReadOnlySpan<byte> payload);

    /// <summary>Asks the host whether it is there. Any answer will do, and nobody waits for it.</summary>
    internal void AskForLife()
    {
        lock (_lock)
        {
            if (_keepAlives == MostKeepAlives)
            {
                return;
            }
            _keepAlives++;
            Send(_keepAlive, null);
        }
    }

    /// <summary>Asks the host for something.</summary>
    /// <param name="request">It has an <see cref="OwnRequest.Answer"/>, which the caller waits for.</param>
    /// <param name="onAgreement">Uses the answer before anything the host sends after it.</param>
    /// <exception cref="SshException">Too many wait, or the connection has ended.</exception>
    internal void Ask(OwnRequest request, Agreement onAgreement)
    {
        lock (_lock)
        {
            if (_ended is not null)
            {
                throw _ended.Copy();
            }
            if (_waiting.Count - _keepAlives >= MostWaiting)
            {
                throw new SshException(
                    SshFailure.RequestRefused,
                    "The host leaves too many requests without an answer."
                );
            }
            Send(request, onAgreement);
        }
    }

    /// <summary>Tells the host something that needs no answer.</summary>
    internal void Tell(OwnRequest request) =>
        sender.Add(new Outgoing { Type = MessageType.GlobalRequest, Request = request });

    /// <summary>The host's answer to our oldest request.</summary>
    /// <exception cref="ProtocolException">There is none, or the answer is damaged.</exception>
    internal void Answer(ReadOnlySpan<byte> payload)
    {
        Waiting waiting;
        lock (_lock)
        {
            if (!_waiting.TryPeek(out waiting))
            {
                throw new ProtocolException("The host answers a request that was not made.");
            }
        }
        if (waiting.OnAgreement is not null)
        {
            Use(payload, waiting.OnAgreement, waiting.Request.Answer!);
        }
        lock (_lock)
        {
            // Only now: when the answer breaks a rule, End still has to end the wait.
            _waiting.Dequeue();
            _keepAlives -= waiting.OnAgreement is null ? 1 : 0;
        }
    }

    private static void Use(ReadOnlySpan<byte> payload, Agreement onAgreement, HostAnswer answer)
    {
        if (payload[0] == MessageType.RequestSuccess)
        {
            onAgreement(payload);
            answer.Agree();
        }
        else
        {
            answer.Fail(new SshException(SshFailure.RequestRefused, "The host refused a request."));
        }
    }

    /// <summary>A request of the host. We agree to none.</summary>
    internal void Take(in GlobalRequest request)
    {
        if (request.WantReply)
        {
            sender.Answer(new Outgoing { Type = MessageType.RequestFailure });
        }
    }

    /// <summary>The connection has ended: every wait ends.</summary>
    internal void End(SshException reason)
    {
        lock (_lock)
        {
            _ended = reason;
            foreach (var waiting in _waiting)
            {
                if (waiting.OnAgreement is not null)
                {
                    waiting.Request.Answer!.Fail(reason.Copy());
                }
            }
        }
    }

    /// <summary>Sends inside the lock: the answers come in the order of the requests.</summary>
    private void Send(OwnRequest request, Agreement? onAgreement)
    {
        _waiting.Enqueue(new Waiting(request, onAgreement));
        Tell(request);
    }

    /// <param name="Request">The request.</param>
    /// <param name="OnAgreement">Null for a keep-alive.</param>
    private readonly record struct Waiting(OwnRequest Request, Agreement? OnAgreement);
}
