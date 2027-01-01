namespace QPortico.Core.Ssh.Config;

/// <summary>
/// The names that the <c>Host</c> lines of the user's file state, for a list to choose from. It evaluates no block, so it
/// is quick for a file with many hosts.
/// </summary>
/// <param name="Names">The names in the order of the files, each once.</param>
/// <param name="Left">How many more names there are that cannot be a host, or are over the bound.</param>
public sealed record ConfigNames(IReadOnlyList<string> Names, int Left)
{
    /// <summary>The most names.</summary>
    public const int Most = 5_000;

    /// <summary>
    /// Reads the user's file and its includes. An include inside a block for some hosts only is left out, and so is one
    /// whose path depends on the host. Patterns are no names.
    /// </summary>
    /// <param name="query">This computer and the user's file; its host does not count.</param>
    /// <param name="files">Has the files. Finding the files of an include blocks.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="ConfigException">A file cannot be used, so no host of it could connect.</exception>
    public static async Task<ConfigNames> ReadAsync(
        ConfigQuery query,
        IConfigFiles files,
        CancellationToken cancel
    )
    {
        var reader = new Reader(query, files);
        await reader.WalkAsync(query.UserFile, 0, cancel).ConfigureAwait(false);
        return new ConfigNames(reader.Names, reader.Left);
    }

    private sealed class Reader(ConfigQuery query, IConfigFiles files)
    {
        /// <summary>The tokens that differ by host.</summary>
        private const string _ofHost = "Chjknpr";

        // Without the mask: no path with a name of a host or user gets here.
        private readonly ConfigTokens _tokens = new(
            query with
            {
                LogMask = null,
            },
            "",
            "",
            SshTarget.DefaultPort
        );
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<ConfigLine>> _read = [];
        private int _text;
        private int _lines;

        internal List<string> Names { get; } = [];

        internal int Left { get; private set; }

        internal async Task WalkAsync(string path, int depth, CancellationToken cancel)
        {
            var forAll = true;
            foreach (var line in await LinesAsync(path, cancel).ConfigureAwait(false))
            {
                cancel.ThrowIfCancellationRequested();
                if (++_lines > ConfigReader.MostLines)
                {
                    throw TooMuch(path, line.Number, "there are too many lines");
                }
                switch (line.Keyword.ToUpperInvariant())
                {
                    case "HOST":
                        var patterns = Words(path, line);
                        forAll = patterns is ["*"];
                        foreach (var pattern in patterns)
                        {
                            Add(pattern);
                        }
                        break;
                    case "MATCH":
                        forAll =
                            Words(path, line) is [var only]
                            && only.Equals("all", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "INCLUDE" when forAll:
                        await IncludeAsync(path, line, depth, cancel).ConfigureAwait(false);
                        break;
                }
            }
        }

        private async Task IncludeAsync(
            string path,
            ConfigLine line,
            int depth,
            CancellationToken cancel
        )
        {
            var folder = Path.GetDirectoryName(query.UserFile);
            foreach (var word in Words(path, line).Where(word => !DependsOnHost(word)))
            {
                if (
                    _tokens.ExpandPath(word, folder, out var pattern) != ConfigExpansion.Done
                    || IncludePattern.Parse(pattern) is null
                )
                {
                    throw Damaged(path, line.Number, "the path of an include is not supported");
                }
                if (depth == ConfigReader.Deepest)
                {
                    throw TooMuch(path, line.Number, "files include each other too deep");
                }
                foreach (var found in files.Find(pattern, cancel))
                {
                    await WalkAsync(found, depth + 1, cancel).ConfigureAwait(false);
                }
            }
        }

        private static bool DependsOnHost(string word)
        {
            for (var at = 0; at < word.Length - 1; at++)
            {
                // Both characters at once: a %% is a percent sign, and what follows it is no token.
                if (word[at] == '%' && _ofHost.Contains(word[++at], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void Add(string pattern)
        {
            if (pattern.AsSpan().ContainsAny('*', '?', '!') || !_seen.Add(pattern))
            {
                return;
            }
            if (Names.Count < Most && HostName.IsHost(pattern))
            {
                Names.Add(pattern);
            }
            else
            {
                Left++;
            }
        }

        private async Task<IReadOnlyList<ConfigLine>> LinesAsync(
            string path,
            CancellationToken cancel
        )
        {
            if (_read.TryGetValue(path, out var known))
            {
                return known;
            }
            if (_read.Count == ConfigReader.MostFiles)
            {
                throw TooMuch(path, 0, "there are too many files");
            }
            var text = await files.ReadAsync(path, cancel).ConfigureAwait(false) ?? "";
            _text += text.Length;
            if (_text > ConfigReader.MostText)
            {
                throw TooMuch(path, 0, "the files are too long");
            }
            return _read[path] = ConfigText.Lines(path, text);
        }

        private static IReadOnlyList<string> Words(string path, ConfigLine line) =>
            ConfigText.Words(line.Value) is { Count: > 0 } words
                ? words
                : throw Damaged(path, line.Number, "a value is missing or damaged");

        private static ConfigException Damaged(string path, int line, string reason) =>
            new(ConfigProblem.Damaged, path, line, reason);

        private static ConfigException TooMuch(string path, int line, string reason) =>
            new(ConfigProblem.TooMuch, path, line, reason);
    }
}
