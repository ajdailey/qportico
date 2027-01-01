using QPortico.Core.Util;

namespace QPortico.Core.Logging;

/// <summary>
/// The user names of hosts that have a colon: each can be <c>name:password</c>. <see cref="LogHub"/> and
/// <see cref="UnhandledErrors"/> hide them in everything they write. Callable from any thread.
/// </summary>
public sealed class SecretNames
{
    /// <summary>The number of names kept. The oldest one goes first.</summary>
    public const int Most = 100;

    /// <summary>What a cut leaves, see <see cref="HostText.Line"/>, and what stands for a name.</summary>
    private const string _cut = "...";

    private const string _scheme = "ssh://";

    /// <summary>The shortest password that is also hidden where the name is not in front of it.</summary>
    private const int _shortest = 4;

    private readonly Lock _lock = new();

    /// <summary>The names, the oldest first.</summary>
    private readonly List<string> _names = [];

    /// <summary>What to look for, the longest first. Replaced as a whole.</summary>
    private volatile IReadOnlyList<string> _secrets = [];

    /// <summary>Hides a name from now on when something follows its first colon. One that is known counts as new.</summary>
    public void Add(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0 || colon == name.Length - 1)
        {
            return;
        }
        lock (_lock)
        {
            var isKnown = _names.Remove(name);
            _names.Add(name);
            if (isKnown)
            {
                return;
            }
            if (_names.Count > Most)
            {
                _names.RemoveAt(0);
            }
            _secrets =
            [
                .. _names
                    .SelectMany(Parts)
                    .SelectMany(Forms)
                    .Distinct()
                    .OrderByDescending(each => each.Length),
            ];
        }
    }

    /// <summary>
    /// Hides the user of <c>[ssh://][user@]host</c>. Call it before reading the text: the rest can be damaged.
    /// </summary>
    public void AddDestination(string text)
    {
        var start = text.StartsWith(_scheme, StringComparison.OrdinalIgnoreCase)
            ? _scheme.Length
            : 0;
        var end = text.LastIndexOf('@');
        if (end > start)
        {
            Add(text[start..end]);
        }
    }

    /// <summary>Returns a text without the names. Mask before a cleaning, and after a cut that leaves <c>...</c>.</summary>
    public string Apply(string text)
    {
        foreach (var secret in _secrets)
        {
            text = HideStart(text.Replace(secret, _cut, StringComparison.Ordinal), secret);
        }
        return text;
    }

    /// <summary>A text as it is, and as it is after a cleaning for the log or for a window.</summary>
    private static IEnumerable<string> Forms(string text) =>
        new[] { text, HostText.Line(text, int.MaxValue), HostText.Clean(text, new(int.MaxValue)) }
            .Where(each => each.Length > 0)
            .Distinct();

    private static IEnumerable<string> Parts(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return name.Length - colon > _shortest ? [name, name[(colon + 1)..]] : [name];
    }

    /// <summary>Hides the first part of a name that a cut has left.</summary>
    private static string HideStart(string text, string name)
    {
        for (
            var at = text.IndexOf(_cut, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(_cut, at + _cut.Length, StringComparison.Ordinal)
        )
        {
            for (var length = Math.Min(at, name.Length - 1); length > 0; length--)
            {
                if (text.AsSpan(0, at).EndsWith(name.AsSpan(0, length), StringComparison.Ordinal))
                {
                    text = text.Remove(at - length, length);
                    at -= length;
                    break;
                }
            }
        }
        return text;
    }
}
