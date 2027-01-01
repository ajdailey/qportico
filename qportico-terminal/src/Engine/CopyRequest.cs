using System.Buffers;
using System.Buffers.Text;
using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// OSC 52: text a program wants on the clipboard. It is only handed on; a request to read the
/// clipboard has no effect.
/// </summary>
internal sealed class CopyRequest
{
    private static readonly UTF8Encoding _strict = new(false, throwOnInvalidBytes: true);

    /// <summary>The text of the last request, until <see cref="Take"/>.</summary>
    private string? _text;

    /// <summary>
    /// Reads a request. One that is not base64 of valid UTF-8, or that has no text, is ignored.
    /// </summary>
    /// <param name="command">
    /// The string: the names of the targets, which are ignored, a semicolon and the text.
    /// </param>
    internal void Act(SystemCommand command)
    {
        var data = command.Text[(command.Text.IndexOf((byte)';') + 1)..];
        var bytes = new byte[Base64.GetMaxDecodedFromUtf8Length(data.Length)];
        if (
            data.Length == command.Text.Length
            || Base64.DecodeFromUtf8(data, bytes, out _, out var written) != OperationStatus.Done
        )
        {
            return;
        }
        try
        {
            var text = Clean(_strict.GetString(bytes, 0, written));
            _text = text.Length > 0 ? text : _text;
        }
        catch (DecoderFallbackException)
        {
            // Not text.
        }
    }

    /// <summary>Returns the text of the last request once, or null.</summary>
    internal string? Take()
    {
        var text = _text;
        _text = null;
        return text;
    }

    /// <summary>
    /// Removes the controls that a paste into another program would act on. Tabs and line ends stay.
    /// </summary>
    private static string Clean(string text) =>
        string.Concat(text.Where(value => !char.IsControl(value) || value is '\t' or '\n' or '\r'));
}
