using QPortico.App.Config;
using QPortico.App.Connection;

namespace QPortico.App.Controller;

/// <summary>
/// The lines of the SSH configuration without which the user connects anyway, for every host with the same lines, until
/// a file changes. UI thread only.
/// </summary>
/// <param name="saved">The hashes in the settings.</param>
/// <param name="save">Saves a change of them. It gets the saved ones, which another program can have changed.</param>
internal sealed class AllowedRoutes(RouteHashes saved, Action<Func<RouteHashes, RouteHashes>> save)
{
    private RouteHashes _allowed = saved;

    internal bool Contains(RouteDoubt doubt) => _allowed.Contains(doubt.Key);

    internal void Add(RouteDoubt doubt)
    {
        _allowed = _allowed.With(doubt.Key);
        save(now => now.With(doubt.Key));
    }
}
