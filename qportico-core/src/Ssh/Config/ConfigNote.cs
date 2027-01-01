using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Util;

namespace QPortico.Core.Ssh.Config;

/// <summary>Why a line has no effect.</summary>
public enum ConfigNoteKind
{
    /// <summary>The program does not use the keyword.</summary>
    NotUsed,

    /// <summary>The keyword is not known.</summary>
    Unknown,

    /// <summary>A <c>Match</c> block would need a command, which never runs.</summary>
    MatchCommand,

    /// <summary>A <c>Match</c> block asks for the version of OpenSSH.</summary>
    MatchVersion,

    /// <summary>
    /// The value needs something that is not there: a variable, a token without a value, another user's home
    /// folder, a full path, or a kind of tunnel the program does not have.
    /// </summary>
    Unusable,
}

/// <summary>A line of a configuration file that has no effect. It does not hold the value.</summary>
/// <param name="Kind">Why.</param>
/// <param name="Keyword">The keyword, cleaned.</param>
/// <param name="Source">Where it stands.</param>
/// <param name="ForUser">False when only the log needs it.</param>
/// <param name="Once">
/// Set for the computer's file: show the note only when this text was not seen before. It changes with the
/// content of the file.
/// </param>
public sealed record ConfigNote(
    ConfigNoteKind Kind,
    string Keyword,
    ConfigSource Source,
    bool ForUser,
    string? Once
)
{
    private const int _longestShown = 40;

    /// <summary>
    /// Whether <c>ssh</c> could go to another host, port or user, or over another jump host or program, because of the
    /// line: a block that is skipped and a keyword that can be a misspelled one can hold any setting. A keyword that is
    /// known and left out on purpose is no such line, unless it changes the name of the host.
    /// </summary>
    public bool MayChangeRoute =>
        Kind switch
        {
            ConfigNoteKind.MatchCommand or ConfigNoteKind.MatchVersion or ConfigNoteKind.Unknown =>
                true,
            ConfigNoteKind.NotUsed => Keyword == ConfigKeywords.CanonicalizeHostname,
            _ => false,
        };

    /// <summary>Makes a note about a line.</summary>
    /// <param name="kind">Why it has no effect.</param>
    /// <param name="keyword">The keyword, as written.</param>
    /// <param name="source">Where it stands.</param>
    /// <param name="stamp">Stands for the content of the file.</param>
    /// <param name="forUser">False when only the log needs it.</param>
    internal static ConfigNote About(
        ConfigNoteKind kind,
        string keyword,
        ConfigSource source,
        string stamp,
        bool forUser = true
    ) =>
        new(
            kind,
            HostText.Clean(keyword, new(_longestShown, Replacement: '_')),
            source,
            forUser,
            source.IsSystem ? Hash($"{stamp}\n{source.Line}\n{source.Path}") : null
        );

    /// <summary>Hashes a text.</summary>
    internal static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
