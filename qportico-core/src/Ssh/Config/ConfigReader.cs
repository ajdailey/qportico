namespace QPortico.Core.Ssh.Config;

/// <summary>
/// Collects the lines that count for a host, from the user's file and then the computer's. A line is looked
/// at in its order, so a condition sees what stands above it.
/// </summary>
/// <param name="query">The host and this computer.</param>
/// <param name="files">Has the files.</param>
internal sealed class ConfigReader(ConfigQuery query, IConfigFiles files)
{
    /// <summary>How deep an include can be inside others, as in OpenSSH.</summary>
    internal const int Deepest = 16;

    /// <summary>The most different files.</summary>
    internal const int MostFiles = 64;

    /// <summary>The most characters of all of them.</summary>
    internal const int MostText = 4 * 1_024 * 1_024;

    /// <summary>
    /// The most lines looked at in one reading of the files. One that is included twice counts twice.
    /// </summary>
    internal const int MostLines = 50_000;

    /// <summary>The most notes kept; the rest is counted.</summary>
    internal const int MostNotes = 100;

    /// <summary>The most values of a keyword whose lines add up.</summary>
    internal const int MostValues = 100;

    private readonly ConfigMatch _match = new(query);
    private readonly Dictionary<string, FileText?> _read = [];
    private readonly HashSet<ConfigSource> _seen = [];
    private int _text;
    private int _lines;
    private bool _isFinal;
    private bool _wantsFinal;

    private sealed record FileText(
        string Path,
        bool IsSystem,
        string Stamp,
        IReadOnlyList<ConfigLine> Lines
    );

    /// <summary>The lines that count, in the order in which they were found, for each keyword.</summary>
    internal Dictionary<string, List<ConfigEntry>> Entries { get; } = [];

    /// <summary>Every line that counts, in the order in which they were found.</summary>
    internal List<ConfigEntry> Order { get; } = [];

    /// <summary>The first notes.</summary>
    internal List<ConfigNote> Notes { get; } = [];

    /// <summary>How many more there are.</summary>
    internal int MoreNotes { get; private set; }

    /// <summary>How many of those can change the route.</summary>
    internal int MoreRouteNotes { get; private set; }

    /// <summary>Reads the files, and once more when a <c>Match final</c> asks for it.</summary>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="ConfigException">A file cannot be used.</exception>
    internal async Task ReadAsync(CancellationToken cancel)
    {
        await ReadOnceAsync(cancel).ConfigureAwait(false);
        if (_wantsFinal)
        {
            _isFinal = true;
            await ReadOnceAsync(cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Returns the first line with a keyword; null when there is none.</summary>
    internal ConfigEntry? First(string keyword) =>
        Entries.TryGetValue(keyword, out var found) ? found[0] : null;

    /// <summary>Adds a note, up to the bound.</summary>
    internal void Add(ConfigNote note)
    {
        if (Notes.Count < MostNotes)
        {
            Notes.Add(note);
            return;
        }
        MoreNotes++;
        MoreRouteNotes += note.MayChangeRoute ? 1 : 0;
    }

    /// <summary>Returns a text that changes with the name or the content of any file that was read.</summary>
    internal string Stamp() =>
        ConfigNote.Hash(
            string.Join(
                '\n',
                _read
                    .Values.OfType<FileText>()
                    .OrderBy(file => file.Path, StringComparer.Ordinal)
                    // With the length, no name can look like two files.
                    .Select(file => $"{file.Stamp} {file.Path.Length} {file.Path}")
            )
        );

    /// <summary>Compares a text with a pattern, within the bound of the whole reading.</summary>
    /// <exception cref="ConfigException">The bound is reached.</exception>
    internal bool Matches(string pattern, string text, ConfigEntry entry)
    {
        var matches = _match.List(pattern, text, exactCase: true);
        Check(entry.Source);
        return matches;
    }

    private async Task ReadOnceAsync(CancellationToken cancel)
    {
        _lines = 0;
        await WalkAsync(query.UserFile, isSystem: false, applies: true, 0, cancel)
            .ConfigureAwait(false);
        if (query.SystemFile is { } system)
        {
            await WalkAsync(system, isSystem: true, applies: true, 0, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Looks at the lines of a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="isSystem">Whether it belongs to the computer's file.</param>
    /// <param name="applies">False to look for a <c>Match final</c> only.</param>
    /// <param name="depth">How many files include it.</param>
    /// <param name="cancel">Ends the reading.</param>
    private async Task WalkAsync(
        string path,
        bool isSystem,
        bool applies,
        int depth,
        CancellationToken cancel
    )
    {
        if (await OpenAsync(path, isSystem, cancel).ConfigureAwait(false) is not { } file)
        {
            return;
        }
        var counts = applies;
        foreach (var line in file.Lines)
        {
            cancel.ThrowIfCancellationRequested();
            var source = new ConfigSource(path, line.Number, isSystem);
            if (++_lines > MostLines)
            {
                throw TooMuch(source, "there are too many lines");
            }
            switch (line.Keyword.ToUpperInvariant())
            {
                case "HOST":
                    counts =
                        _match.Host(Words(line, source), CurrentHost(isFinal: _isFinal)) && applies;
                    Check(source);
                    break;
                case "MATCH":
                    counts = Matches(line, source, file.Stamp, applies);
                    break;
                // The files of a block that does not count can still ask for the second reading, as in OpenSSH.
                case "INCLUDE" when counts || !_isFinal:
                    foreach (var name in Included(line, source, cancel))
                    {
                        if (depth == Deepest)
                        {
                            throw TooMuch(source, "files include each other too deep");
                        }
                        await WalkAsync(name, isSystem, counts, depth + 1, cancel)
                            .ConfigureAwait(false);
                    }
                    break;
                case "INCLUDE":
                    // Its files do not matter any more, but a damaged line is a damaged file.
                    Words(line, source);
                    break;
                default:
                    if (counts)
                    {
                        Take(line, source, file.Stamp);
                    }
                    break;
            }
        }
    }

    private async Task<FileText?> OpenAsync(string path, bool isSystem, CancellationToken cancel)
    {
        if (_read.TryGetValue(path, out var known) && (known is null || known.IsSystem == isSystem))
        {
            return known;
        }
        if (known is null && _read.Count == MostFiles)
        {
            throw new ConfigException(ConfigProblem.TooMuch, path, 0, "there are too many files");
        }
        var text = await files.ReadAsync(path, cancel).ConfigureAwait(false);
        _text += text?.Length ?? 0;
        if (_text > MostText)
        {
            throw new ConfigException(ConfigProblem.TooMuch, path, 0, "the files are too long");
        }
        return _read[path] = text is null
            ? null
            : new FileText(path, isSystem, ConfigNote.Hash(text), ConfigText.Lines(path, text));
    }

    private bool Matches(ConfigLine line, ConfigSource source, string stamp, bool applies)
    {
        var state = new ConfigState(
            CurrentHost(isFinal: true),
            CurrentUser(),
            First("Tag")?.Word() ?? "",
            _isFinal
        );
        if (_match.Match(Words(line, source), state) is not { } result)
        {
            throw Damaged(source, "the conditions are not understood");
        }
        Check(source);
        _wantsFinal |= result.WantsFinal;
        if (applies && result.Skipped is { } kind && _seen.Add(source))
        {
            Add(ConfigNote.About(kind, "Match", source, stamp));
        }
        return applies && result.Applies;
    }

    private void Take(ConfigLine line, ConfigSource source, string stamp)
    {
        // The second reading finds the same lines again, and a file can be included twice.
        if (!_seen.Add(source))
        {
            return;
        }
        if (ConfigKeywords.Find(line.Keyword) is not { } keyword)
        {
            var isExpected =
                First("IgnoreUnknown") is { } ignored
                && _match.List(ignored.Word(), line.Keyword, exactCase: false);
            Check(source);
            if (!isExpected)
            {
                Add(ConfigNote.About(ConfigNoteKind.Unknown, line.Keyword, source, stamp));
            }
            return;
        }
        // The first reading settles the host, as in OpenSSH: the second one is about that name.
        if (keyword.Use == ConfigUse.Ignored || (_isFinal && keyword.Name == "Hostname"))
        {
            return;
        }
        if (!Entries.TryGetValue(keyword.Name, out var found))
        {
            Entries[keyword.Name] = found = [];
        }
        else if (keyword.Use != ConfigUse.Adds)
        {
            return;
        }
        if (found.Count == MostValues)
        {
            throw TooMuch(source, "too many lines add to one list");
        }
        var entry = new ConfigEntry(keyword, line.Value, source, stamp);
        Learn(entry);
        found.Add(entry);
        Order.Add(entry);
    }

    /// <summary>
    /// Tells the log mask the names in a line. The tokens in them are not filled in yet, and a failure can come before
    /// they are.
    /// </summary>
    private void Learn(ConfigEntry entry)
    {
        if (query.LogMask is not { } mask || entry.Keyword.Name is not ("User" or "ProxyJump"))
        {
            return;
        }
        foreach (var word in ConfigText.Words(entry.Value) ?? [entry.Value])
        {
            if (entry.Keyword.Name == "User")
            {
                mask.AddUser(word);
                continue;
            }
            foreach (var host in word.Split(','))
            {
                mask.AddDestination(host);
            }
        }
    }

    private IEnumerable<string> Included(
        ConfigLine line,
        ConfigSource source,
        CancellationToken cancel
    )
    {
        var start = source.IsSystem ? query.SystemFile! : query.UserFile;
        var tokens = new ConfigTokens(
            query,
            CurrentHost(isFinal: true),
            CurrentUser(),
            query.Port ?? ConfigValues.Port(First("Port")) ?? SshTarget.DefaultPort
        );
        var folder = Path.GetDirectoryName(start);
        foreach (var word in Words(line, source))
        {
            if (tokens.ExpandPath(word, folder, out var pattern) != ConfigExpansion.Done)
            {
                throw Damaged(source, "the path of an include cannot be filled in");
            }
            if (IncludePattern.Parse(pattern) is null)
            {
                throw Damaged(source, "the pattern of an include is not supported");
            }
            foreach (var path in files.Find(pattern, cancel))
            {
                tokens.Found(word, folder, pattern, path);
                yield return path;
            }
        }
    }

    /// <summary>
    /// The host as the conditions see it: <c>Match host</c> always the one to connect to, <c>Host</c> only in
    /// the second reading, and then in lower case, as OpenSSH has it.
    /// </summary>
    private string CurrentHost(bool isFinal) =>
        !isFinal ? query.Host
        : First("Hostname") is { } entry ? ConfigValues.Host(entry, query)
        : ConfigValues.Lower(query.Host);

    private string CurrentUser() => query.User ?? First("User")?.Word() ?? query.LocalUser;

    private static IReadOnlyList<string> Words(ConfigLine line, ConfigSource source) =>
        ConfigText.Words(line.Value) is { Count: > 0 } words
            ? words
            : throw Damaged(source, "a value is missing or damaged");

    private void Check(ConfigSource source)
    {
        if (_match.IsSpent)
        {
            throw TooMuch(source, "the patterns take too long");
        }
    }

    private static ConfigException Damaged(ConfigSource source, string reason) =>
        new(ConfigProblem.Damaged, source.Path, source.Line, reason);

    private static ConfigException TooMuch(ConfigSource source, string reason) =>
        new(ConfigProblem.TooMuch, source.Path, source.Line, reason);
}
