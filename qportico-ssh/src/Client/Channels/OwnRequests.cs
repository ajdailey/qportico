using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>A request of ours: about a channel, for a new one, or about the whole connection.</summary>
/// <param name="Type">Its name.</param>
/// <param name="Data">What follows the name, encoded.</param>
/// <param name="Answer">The wait for the host's answer; null when none is wanted.</param>
internal sealed record OwnRequest(string Type, ReadOnlyMemory<byte> Data, HostAnswer? Answer = null)
{
    /// <summary>The name only: a command or a variable can hold a secret.</summary>
    public override string ToString() => Type;

    /// <summary>Encodes <see cref="Data"/>.</summary>
    internal static byte[] Encode<T>(T state, MessageWriter<T> write)
    {
        var buffer = new byte[WireLimits.Packet];
        try
        {
            var writer = new WireWriter(buffer);
            write(ref writer, state);
            return buffer[..writer.Length];
        }
        finally
        {
            // It can hold a secret, and is long enough to stay in memory for a while.
            Secret.Clear(buffer);
        }
    }
}

/// <summary>The wait of one caller for one answer of the host.</summary>
internal sealed class HostAnswer
{
    /// <summary>The longest wait.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);

    private readonly TaskCompletionSource<IOException?> _done = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Whether the host has answered, or no answer can come. The end of a wait changes nothing here.</summary>
    internal bool HasCome => _done.Task.IsCompleted;

    /// <summary>The host agrees.</summary>
    internal void Agree() => _done.TrySetResult(null);

    /// <summary>The host refuses, or no answer can come.</summary>
    /// <param name="reason">Is thrown to the caller, so it belongs to this wait alone.</param>
    internal void Fail(IOException reason) => _done.TrySetResult(reason);

    /// <summary>Waits until the host agrees.</summary>
    /// <exception cref="IOException">The host refused, gave no answer, or the channel has ended.</exception>
    internal async Task WaitAsync(TimeProvider time, CancellationToken cancel)
    {
        IOException? failure;
        try
        {
            failure = await _done.Task.WaitAsync(Limit, time, cancel).ConfigureAwait(false);
        }
        catch (TimeoutException e)
        {
            throw new SshException(
                SshFailure.TimedOut,
                $"The host gave no answer for {Limit.TotalSeconds} s.",
                e
            )
            {
                Limit = Limit,
            };
        }
        if (failure is not null)
        {
            throw failure;
        }
    }
}

/// <summary>The requests of ours about one channel, up to their answers. The channel guards it.</summary>
internal sealed class OwnRequests
{
    /// <summary>Those that are not sent yet.</summary>
    private readonly Queue<OwnRequest> _waiting = [];

    /// <summary>The answers to those that are sent, in their order.</summary>
    private readonly Queue<HostAnswer> _unanswered = [];

    /// <summary>The size of the screen: only the latest one counts, so none pile up.</summary>
    private OwnRequest? _latest;

    /// <summary>Whether one is to be sent.</summary>
    internal bool HasWork => _waiting.Count > 0 || _latest is not null;

    internal void Add(OwnRequest request) => _waiting.Enqueue(request);

    /// <summary>Adds a request without an answer in place of the last one, when that is still here.</summary>
    internal void Replace(OwnRequest request) => _latest = request;

    /// <summary>Takes the next one to send. There must be <see cref="HasWork"/>.</summary>
    internal OwnRequest Take()
    {
        if (!_waiting.TryDequeue(out var request))
        {
            request = _latest!;
            _latest = null;
        }
        if (request.Answer is { } answer)
        {
            _unanswered.Enqueue(answer);
        }
        return request;
    }

    /// <summary>The host answers the oldest one.</summary>
    /// <exception cref="ProtocolException">It has answered all.</exception>
    internal void Answer(bool agrees)
    {
        if (!_unanswered.TryDequeue(out var answer))
        {
            throw new ProtocolException("The host answers a request that was not made.");
        }
        if (agrees)
        {
            answer.Agree();
        }
        else
        {
            answer.Fail(new SshException(SshFailure.RequestRefused, "The host refused a request."));
        }
    }

    /// <summary>Ends every wait and drops what is not sent.</summary>
    /// <param name="fail">Makes an exception for each.</param>
    internal void GiveUp(Func<IOException> fail)
    {
        foreach (var answer in _unanswered)
        {
            // Its place stays: the host can still send the answer.
            answer.Fail(fail());
        }
        while (_waiting.TryDequeue(out var request))
        {
            request.Answer?.Fail(fail());
        }
        _latest = null;
    }
}
