using System.Text;
using QPortico.Core.Ssh.Config;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Reads what a program writes as errors, up to its end however much that is. Logs the first lines and keeps the end.
/// A shell repeats a script that it cannot read, and the script can hold a password, so <c>...</c> stands for it.
/// </summary>
/// <param name="log">Takes the lines, cleaned.</param>
/// <param name="time">Bounds the lines.</param>
/// <param name="name">Names the program in the log.</param>
/// <param name="arguments">Those of the program; one with a blank is a script.</param>
internal sealed class ProgramErrors(
    IClientLog log,
    TimeProvider time,
    string name,
    IEnumerable<string> arguments
)
{
    /// <summary>The most characters of <see cref="Text"/>.</summary>
    internal const int Longest = 2000;

    /// <summary>The most characters of a line that are read: a script that starts in the first half is whole.</summary>
    private const int _longestLine = 2 * ProxyCommandLine.Longest;

    /// <summary>The most characters of a line for the log, which cleans and shortens it.</summary>
    private const int _longestLogged = 1000;

    private const string _cut = "...";

    private readonly BoundedLog _log = new(log, time);
    private readonly Lock _lock = new();
    private readonly StringBuilder _end = new();
    private readonly StringBuilder _line = new();
    private readonly string[] _scripts =
    [
        .. arguments.Where(each => each.Trim().Contains(' ', StringComparison.Ordinal)),
    ];
    private bool _isCut;

    /// <summary>The end of the lines that came so far, untrusted. It starts with <c>...</c> when that was more.</summary>
    internal string Text
    {
        get
        {
            lock (_lock)
            {
                var text = _end.ToString().Trim();
                if (!_isCut && text.Length <= Longest)
                {
                    return text;
                }
                var from = Math.Max(0, text.Length - Longest + _cut.Length);
                if (from < text.Length && char.IsLowSurrogate(text[from]))
                {
                    from++;
                }
                return _cut + text[from..];
            }
        }
    }

    /// <summary>Reads to the end or the cancel, and never fails.</summary>
    internal async Task ReadAsync(Stream errors, CancellationToken cancel)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var bytes = new byte[4096];
        var letters = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        try
        {
            while (await errors.ReadAsync(bytes, cancel).ConfigureAwait(false) is var count and > 0)
            {
                Take(letters.AsSpan(0, decoder.GetChars(bytes, 0, count, letters, 0)));
            }
        }
        catch (Exception e)
            when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The program is over.
        }
        EndLine();
    }

    private void Take(ReadOnlySpan<char> letters)
    {
        foreach (var letter in letters)
        {
            if (letter is '\n' or '\r')
            {
                EndLine();
            }
            else if (_line.Length < _longestLine)
            {
                _line.Append(letter);
            }
        }
    }

    private void EndLine()
    {
        if (_line.Length == 0)
        {
            return;
        }
        var text = _line.ToString();
        foreach (var script in _scripts)
        {
            text = text.Replace(script, _cut, StringComparison.Ordinal);
        }
        if (_line.Length == _longestLine)
        {
            // The rest can be the first part of a script.
            text = text[..Math.Min(text.Length, _longestLine / 2)];
        }
        _line.Clear();
        _log.Information(
            $"The {name} wrote: {ShownText.Of(text[..Math.Min(text.Length, _longestLogged)])}"
        );
        lock (_lock)
        {
            _end.Append(text).Append('\n');
            if (_end.Length > 2 * Longest)
            {
                _end.Remove(0, _end.Length - Longest);
                _isCut = true;
            }
        }
    }
}
