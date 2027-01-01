using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.App.Hosts;

/// <summary>Why a name of a host or group is refused.</summary>
public enum NameProblem
{
    /// <summary>It is not.</summary>
    None,

    /// <summary>It is empty.</summary>
    Blank,

    /// <summary>It is longer than <see cref="HostRules.LongestName"/>.</summary>
    TooLong,

    /// <summary>It has characters that do not show or turn the text, or blanks at its ends.</summary>
    Hidden,

    /// <summary>It has the form <c>user:password@host</c>. The file is no place for a password.</summary>
    LikeLogin,

    /// <summary>It starts with a dash, or reads as an address with a user or a port.</summary>
    LikeAddress,

    /// <summary>Another one has it, letter case aside.</summary>
    Taken,
}

/// <summary>The limits of the list, and what a name, an address and a user can be.</summary>
public static class HostRules
{
    /// <summary>The most bytes of <c>hosts.json</c>.</summary>
    public const int LongestFile = 4 * 1024 * 1024;

    /// <summary>The most hosts.</summary>
    public const int MostHosts = 5_000;

    /// <summary>The most groups.</summary>
    public const int MostGroups = 500;

    /// <summary>The longest name of a host or group.</summary>
    public const int LongestName = 100;

    /// <summary>The longest address or user name.</summary>
    public const int LongestText = 255;

    private const int _longestId = 64;

    /// <summary>Checks a name by itself.</summary>
    /// <param name="name">The name.</param>
    public static NameProblem CheckName(string name) =>
        string.IsNullOrWhiteSpace(name) ? NameProblem.Blank
        // Before the others: the edit window leaves out a name with this problem, and shows one with another.
        : IsLikeLogin(name) ? NameProblem.LikeLogin
        : name.Length > LongestName ? NameProblem.TooLong
        : HostText.Clean(name, new(LongestName)) != name ? NameProblem.Hidden
        // The command line takes a name, and there these are an option and an address.
        : name[0] == '-' || Destination.Parse(name) is { User: not null } or { Port: not null }
            ? NameProblem.LikeAddress
        : NameProblem.None;

    /// <summary>
    /// Whether a text has the form <c>user:password@host</c>, also within other words. A password can have blanks, a colon
    /// and an <c>@</c> of its own. A blank beside the colon or the <c>@</c>, as in <c>Lab: river @ home</c>, makes it another
    /// text.
    /// </summary>
    private static bool IsLikeLogin(string text)
    {
        var colon = 0;
        while (colon < text.Length && !IsBetweenWords(text, colon, ':'))
        {
            colon++;
        }
        for (var at = text.Length - 1; at > colon + 1; at--)
        {
            if (IsBetweenWords(text, at, '@'))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsBetweenWords(string text, int place, char sign) =>
        text[place] == sign
        && place > 0
        && place < text.Length - 1
        && !char.IsWhiteSpace(text[place - 1])
        && !char.IsWhiteSpace(text[place + 1]);

    /// <summary>Whether two names count as one.</summary>
    public static bool IsSameName(string one, string other) =>
        one.Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reports whether a text can be the address of a saved host.</summary>
    public static bool IsAddress(string text) =>
        text.Length <= LongestText && HostName.IsHost(text);

    /// <summary>
    /// Reports whether a user name can be saved. One with a colon can be <c>name:password</c>, and the file is no place
    /// for a password.
    /// </summary>
    public static bool IsUser(string text) =>
        text.Length <= LongestText
        && HostName.IsUser(text)
        && !text.Contains(':', StringComparison.Ordinal);

    /// <summary>Reports whether a text can be the id of a host or group.</summary>
    internal static bool IsId(string text) =>
        text.Length is > 0 and <= _longestId
        && text.All(each => char.IsAsciiLetterOrDigit(each) || each is '-' or '_');
}
