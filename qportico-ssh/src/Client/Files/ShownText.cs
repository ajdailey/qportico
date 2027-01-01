using QPortico.Core.Util;

namespace QPortico.Ssh.Client.Files;

/// <summary>Prepares text for a line of the log.</summary>
internal static class ShownText
{
    private const int _longest = 500;

    /// <summary>A path from the settings, or the system's text about it.</summary>
    internal static string Of(string text) => HostText.Clean(text, new(_longest, Replacement: '_'));
}
