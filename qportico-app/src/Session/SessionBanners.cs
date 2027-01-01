using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.App.Session;

/// <summary>
/// Collects the banners of all hosts of one attempt. Past <see cref="HostTextLength.Banner"/> in all the rest is
/// dropped, and at most one post waits, so a host cannot flood the UI thread.
/// </summary>
/// <param name="ui">Posts to the UI thread.</param>
/// <param name="listener">Shows the banners.</param>
internal sealed class SessionBanners(IUiDispatcher ui, ISessionListener listener)
{
    private const string _gap = "\n\n";

    private readonly Lock _lock = new();
    private readonly List<HostBanner> _all = [];
    private int _length;

    /// <summary>The jump host whose banner came last; null for none, or the destination.</summary>
    private SshTarget? _last;
    private bool _posted;

    /// <summary>
    /// Adds a banner to the ones before. Behind the first jump host a mark names the host whose banner follows.
    /// </summary>
    /// <param name="text">The text; untrusted.</param>
    /// <param name="jumpHost">The jump host that sent it; null for the destination.</param>
    internal void Add(string text, SshTarget? jumpHost)
    {
        lock (_lock)
        {
            var continues = _all.Count > 0 && jumpHost == _last;
            var room = HostTextLength.Banner - _length - (continues ? _gap.Length : 0);
            var clean = room > 0 ? HostText.Clean(text, new(room, Lines: true)) : "";
            if (clean.Length == 0)
            {
                return;
            }
            _length = HostTextLength.Banner - room + clean.Length;
            if (continues)
            {
                _all[^1] = _all[^1] with { Text = _all[^1].Text + _gap + clean };
            }
            else
            {
                var mark =
                    jumpHost is not null
                        ? Messages.Format(UiText.BannerJumpHost, Destination.Of(jumpHost))
                    : _all.Count > 0 ? Messages.Get(UiText.BannerDestination)
                    : null;
                _all.Add(new HostBanner(mark, clean));
            }
            _last = jumpHost;
            if (_posted)
            {
                return;
            }
            _posted = true;
        }
        ui.Post("session-banner", () =>
        {
            HostBanner[] all;
            lock (_lock)
            {
                _posted = false;
                all = [.. _all];
            }
            listener.BannerChanged(all);
        });
    }
}
