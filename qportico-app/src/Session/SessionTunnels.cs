using System.Net;
using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util;

namespace QPortico.App.Session;

/// <summary>What became of a tunnel.</summary>
/// <param name="Forward">The tunnel.</param>
/// <param name="Listening">Where it listens, see <see cref="ISshTunnel.Listening"/>; null when it did not open.</param>
internal sealed record TunnelResult(ConfigForward Forward, IReadOnlyList<EndPoint>? Listening)
{
    /// <summary>
    /// Whether other computers can reach it. Of a remote one only the request is known: the host can listen for itself
    /// alone, without a word.
    /// </summary>
    internal bool IsForOthers => Listening?.Any(each => !IsLoopback(each)) == true;

    private static bool IsLoopback(EndPoint listening) =>
        listening switch
        {
            IPEndPoint here => IPAddress.IsLoopback(here.Address),
            DnsEndPoint { Host: var host } => host.Equals(
                SshListen.Local,
                StringComparison.OrdinalIgnoreCase
            ) || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address)),
            _ => false,
        };
}

/// <summary>
/// Opens the tunnels of the configuration file on a connection, one after the other. One that fails leaves the session
/// and the others alone.
/// </summary>
/// <param name="connection">The connection.</param>
/// <param name="report">Gets the result of each. Called from any thread.</param>
/// <param name="log">Gets the addresses of each, or the reason of its failure.</param>
internal sealed class SessionTunnels(
    ISshConnection connection,
    Action<TunnelResult> report,
    ILogger log
) : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly List<ISshTunnel> _open = [];
    private Task _opening = Task.CompletedTask;

    /// <summary>Starts to open them and returns, so that a slow host does not hold up the shell. Call it once.</summary>
    internal void Open(IReadOnlyList<ConfigValue<ConfigForward>> tunnels) =>
        _opening = OpenAsync(tunnels);

    /// <summary>Stops opening, and closes those that are open.</summary>
    public async ValueTask DisposeAsync()
    {
        await _cancel.CancelAsync();
        await _opening;
        foreach (var tunnel in _open)
        {
            await tunnel.DisposeAsync();
        }
        _cancel.Dispose();
    }

    private async Task OpenAsync(IReadOnlyList<ConfigValue<ConfigForward>> tunnels)
    {
        foreach (var (forward, source) in tunnels)
        {
            try
            {
                var tunnel = await OpenAsync(forward);
                _open.Add(tunnel);
                log.LogInformation(
                    "The tunnel of line {Line} listens at {Addresses}",
                    source.Line,
                    HostText.Clean(
                        string.Join(", ", tunnel.Listening),
                        new(HostTextLength.Question)
                    )
                );
                report(new(forward, tunnel.Listening));
            }
            catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
            {
                // The session ends, and nobody waits for the rest.
                return;
            }
            catch (Exception e)
            {
                log.LogWarning(
                    "The tunnel of line {Line} did not open: {Reason}",
                    source.Line,
                    HostText.Clean(e.Message, new(HostTextLength.Name))
                );
                report(new(forward, null));
            }
        }
    }

    private Task<ISshTunnel> OpenAsync(ConfigForward forward)
    {
        var listen = new DnsEndPoint(forward.Bind ?? SshListen.Local, forward.Port);
        if (forward.Kind == ConfigForwardKind.Dynamic)
        {
            return connection.OpenProxyTunnelAsync(listen, _cancel.Token);
        }
        var target = new DnsEndPoint(forward.Host!, forward.HostPort);
        return forward.Kind == ConfigForwardKind.Local
            ? connection.OpenLocalTunnelAsync(listen, target, _cancel.Token)
            : connection.OpenRemoteTunnelAsync(listen, target, _cancel.Token);
    }
}
