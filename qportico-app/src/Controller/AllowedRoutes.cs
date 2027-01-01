using QPortico.App.Config;
using QPortico.App.Connection;

namespace QPortico.App.Controller;

/// <summary>
/// The lines of the SSH configuration without which the user connects anyway, for every host with the same lines, until
/// a file changes. UI thread only.
/// </summary>
/// <param name="saved">The hashes in the settings.</param>
/// <param name="save">Saves them.</param>
internal sealed class AllowedRoutes(RouteHashes saved, Action<RouteHashes> save)
{
    private RouteHashes _allowed = saved;

    internal bool Contains(RouteDoubt doubt) => _allowed.Contains(doubt.Key);

    internal void Add(RouteDoubt doubt)
    {
        _allowed = _allowed.With(doubt.Key);
        save(_allowed);
    }
}
