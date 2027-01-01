using System.Diagnostics.CodeAnalysis;
using QPortico.Core.Logging;

namespace QPortico.Core.Ssh;

/// <summary>
/// Hides the user names of hosts in lines of the log. In a path, <c>%r</c> and <c>%j</c> stand where the configuration
/// file had them. A name with a colon can be <c>name:password</c> and is hidden everywhere. Callable from any thread.
/// </summary>
/// <param name="log">
/// The names that the log hides itself: this mask then adds to them and changes paths alone. Null, the default, for a
/// log that hides nothing.
/// </param>
public sealed class UserNameMask(SecretNames? log = null)
{
    private readonly Lock _lock = new();
    private readonly SecretNames _names = log ?? new SecretNames();
    private readonly HashSet<string> _knownPaths = [];
    private volatile IReadOnlyList<MaskedPath> _paths = [];

    /// <inheritdoc cref="SecretNames.Add"/>
    public void AddUser(string user) => _names.Add(user);

    /// <inheritdoc cref="SecretNames.AddDestination"/>
    public void AddDestination(string text) => _names.AddDestination(text);

    /// <summary>Hides the names in a path, also in that of a file beside it or of its folder.</summary>
    /// <param name="path">The path.</param>
    /// <param name="marked">The path with a <see cref="NameMark"/> in place of each name.</param>
    /// <param name="marks">The marks with their names.</param>
    internal void AddPath(string path, string marked, IReadOnlyList<NameMark> marks)
    {
        if (marked == path)
        {
            return;
        }
        lock (_lock)
        {
            if (_knownPaths.Add(path))
            {
                _paths = [.. _paths, .. MaskedPath.Create(path, marked, marks)];
            }
        }
    }

    /// <summary>Returns a text for the log.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public string? Apply(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }
        text = MaskedPath.Apply(_paths, text);
        return log is null ? _names.Apply(text) : text;
    }
}

/// <summary>A character that stands for a name while a path is filled in. No path of a user has it.</summary>
/// <param name="Character">The character.</param>
/// <param name="Name">The name.</param>
/// <param name="Token">What the log shows.</param>
internal readonly record struct NameMark(char Character, string Name, string Token);
