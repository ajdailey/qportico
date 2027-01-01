using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Decides on the channels the host opens: only for something the user has turned on, and only while it is. A new
/// type gets a case in <see cref="Take"/> and a part of its own that decides, as <see cref="HostListeners"/> does.
/// </summary>
/// <param name="sender">Sends the refusals.</param>
/// <param name="channels">Knows the new channels.</param>
/// <param name="listeners">The remote tunnels.</param>
/// <param name="agent">Lets the host use the user's agent; null when it may not.</param>
internal sealed class ChannelOpeners(
    SendLoop sender,
    ChannelTable channels,
    HostListeners listeners,
    ForwardedAgent? agent
)
{
    internal void Take(in ChannelOpen open)
    {
        // Here, where a host that takes no answers ends the connection. The answer can come much later.
        sender.CountAnswer();
        switch (open.Type)
        {
            case "forwarded-tcpip":
                TakeForwarded(open);
                break;
            case ForwardedAgent.ChannelType when agent is not null:
                TakeAgent(agent, open);
                break;
            default:
                Refuse(open, ChannelOpenFailure.UnknownType);
                break;
        }
    }

    private void TakeForwarded(in ChannelOpen open)
    {
        var connection = ForwardedConnection.Parse(open.Data);
        if (listeners.Find(connection.Host, connection.Port) is not { } listener)
        {
            Refuse(open, ChannelOpenFailure.Prohibited);
        }
        else if (channels.HeldTooMany(listener.Channels) is { } held)
        {
            listener.WarnBlocked(TunnelBlockedException.Reason(held));
            Refuse(open, ChannelOpenFailure.ResourceShortage);
        }
        else if (channels.HasAskedTooMany(listener.Channels))
        {
            listener.WarnBlocked($"{ChannelTable.MostAsked} wait for the target to answer");
            Refuse(open, ChannelOpenFailure.ResourceShortage);
        }
        else if (channels.Ask(open, ChannelLink.Window, listener.Channels) is { } channel)
        {
            listener.Offer(channel);
        }
        else
        {
            Refuse(open, ChannelOpenFailure.ResourceShortage);
        }
    }

    private void TakeAgent(ForwardedAgent forwarded, in ChannelOpen open)
    {
        if (!forwarded.IsWanted)
        {
            Refuse(open, ChannelOpenFailure.Prohibited);
        }
        else if (
            forwarded.IsFull || channels.Ask(open, ForwardedAgent.Window, null) is not { } channel
        )
        {
            Refuse(open, ChannelOpenFailure.ResourceShortage);
        }
        else
        {
            forwarded.Serve(channel);
        }
    }

    private void Refuse(in ChannelOpen open, uint reason) =>
        sender.Add(Outgoing.Refuse(open.Sender, reason));
}
