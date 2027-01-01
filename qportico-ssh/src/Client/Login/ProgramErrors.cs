using System.Text;
using QPortico.Core.Ssh.Config;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Reads what a program writes as errors, up to its end however much that is. Logs the first lines and keeps the end.
/// A program can repeat its arguments, and those can hold a password, so the lines go through a mask first.
/// </summary>
/// <param name="log">Takes the lines, cleaned.</param>
/// <param name="time">Bounds the lines.</param>
/// <param name="name">Names the program in the log.</param>
/// <param name="mask">Hides the arguments of the program.</param>
internal sealed class ProgramErrors(
    IClientLog log,
    TimeProvider time,
    string name,
    ProgramMask mask
)
{
    /// <summary>The most characters of <see cref="Text"/>.</summary>
    internal const int Longest = 2000;

    /// <summary>The most characters of a line that are read: an argument that starts in the first half is whole.</summary>
    private const int _longestLine = 2 * ProxyCommandLine.Longest;

    private const string _cut = "...";

    private readonly BoundedLog _log = new(log, time);
    private readonly Lock _lock = new();
    private readonly StringBuilder _end = new();
    private readonly StringBuilder _line = new();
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
        // The second half of a line that was cut can end with the first part of an argument.
        var text = mask.Apply(
            _line.ToString(),
            _line.Length == _longestLine ? _longestLine / 2 : _line.Length
        );
        _line.Clear();
        _log.Information($"The {name} wrote: {ShownText.Of(text)}");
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
