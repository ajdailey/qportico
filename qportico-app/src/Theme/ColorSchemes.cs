using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.Core.Terminal;

namespace QPortico.App.Theme;

/// <summary>A terminal's colors.</summary>
/// <param name="Id">The <c>view.colors</c> value.</param>
/// <param name="Command">The command that chooses it.</param>
/// <param name="Name">Its name.</param>
/// <param name="Terminal">The colors the terminal starts with.</param>
/// <param name="Selection">The background of selected text.</param>
/// <param name="SelectionText">Selected text.</param>
public sealed record ColorScheme(
    string Id,
    CommandId Command,
    UiText Name,
    TerminalColors Terminal,
    Rgb Selection,
    Rgb SelectionText
);

/// <summary>
/// The color schemes. The text, background and selection colors of an id are those of QLogg and
/// QCaret. The 16 numbered colors start from the scheme's syntax colors, each moved toward black or
/// white until it has a contrast of 4.5:1 on the background. So <c>black</c> is gray on a dark
/// background and <c>white</c> is gray on a light one.
/// </summary>
public static class ColorSchemes
{
    /// <summary>The <c>view.colors</c> value that follows the light or dark mode.</summary>
    public const string FollowTheme = "follow";

    /// <summary>The schemes, in menu order.</summary>
    public static IReadOnlyList<ColorScheme> All { get; } =
    [
        Scheme(
            "light",
            CommandId.ColorsLight,
            UiText.ColorsLight,
            0x1b2e44,
            0xffffff,
            0xbfe6f8,
            0x1b2e44,
            [
                0x1f1f1f,
                0xbd271f,
                0x297042,
                0x8a5000,
                0x0a6995,
                0x8338a0,
                0x176e66,
                0x676767,
                0x595959,
                0xca4942,
                0x31844e,
                0x9c6b28,
                0x297da3,
                0x995cb1,
                0x2f8179,
                0x757575,
            ]
        ),
        Scheme(
            "dark",
            CommandId.ColorsDark,
            UiText.ColorsDark,
            0xdce6f0,
            0x1b2e44,
            0x2f5f88,
            0xffffff,
            [
                0x8d96a2,
                0xff8a80,
                0x6cc58a,
                0xf3b65b,
                0x56c1f0,
                0xdcaaf2,
                0x7fd8c5,
                0xd6d9dd,
                0xa5acb5,
                0xffb9b3,
                0xa7dcb9,
                0xf8d39d,
                0x9adaf6,
                0xeaccf7,
                0xb2e8dc,
                0xffffff,
            ]
        ),
        Scheme(
            "sandstone",
            CommandId.ColorsSandstone,
            UiText.ColorsSandstone,
            0x576a71,
            0xfdf6e3,
            0xcfe2ec,
            0x073642,
            [
                0x1e1e1b,
                0xb22826,
                0x576400,
                0x765a00,
                0x1b6295,
                0xa92b68,
                0x1b6863,
                0x65625b,
                0x56534d,
                0xc93d3a,
                0x69760e,
                0x896c0e,
                0x2c75a8,
                0xbe3f7b,
                0x2b7b74,
                0x726f67,
            ]
        ),
        Scheme(
            "nightwater",
            CommandId.ColorsNightwater,
            UiText.ColorsNightwater,
            0x91a0a2,
            0x002b36,
            0x0f5a6e,
            0xfdf6e3,
            [
                0x7d9399,
                0xe97e7c,
                0x94a620,
                0xbe9820,
                0x55a4dc,
                0xe27cae,
                0x45ada5,
                0xd1d9db,
                0x95a7ab,
                0xf2b2b0,
                0xbfca79,
                0xd8c179,
                0x99c8ea,
                0xeeb0ce,
                0x8fcec9,
                0xffffff,
            ]
        ),
        Scheme(
            "garden-light",
            CommandId.ColorsGardenLight,
            UiText.ColorsGardenLight,
            0x2e3436,
            0xeeeeec,
            0xc5d6ea,
            0x2e3436,
            [
                0x1d1d1c,
                0xb60000,
                0x346504,
                0x7e4f02,
                0x2f5a93,
                0x704d76,
                0x046365,
                0x5d5d5c,
                0x4f4f4e,
                0xd01f1f,
                0x42780e,
                0x93600e,
                0x3d6ca8,
                0x805f86,
                0x107678,
                0x6a6a69,
            ]
        ),
        Scheme(
            "garden-dark",
            CommandId.ColorsGardenDark,
            UiText.ColorsGardenDark,
            0xd3d7cf,
            0x2e3436,
            0x204a87,
            0xeeeeec,
            [
                0x9b9d9e,
                0xf78f8f,
                0x8ae234,
                0xe9b96e,
                0x8bb0d7,
                0xc3a2bf,
                0x34e2e2,
                0xd9dadb,
                0xb1b3b4,
                0xfabcbc,
                0xb9ee85,
                0xf2d5a8,
                0xb9d0e7,
                0xdbc7d9,
                0x85eeee,
                0xffffff,
            ]
        ),
        Scheme(
            "legal-pad",
            CommandId.ColorsLegalPad,
            UiText.ColorsLegalPad,
            0x000000,
            0xffffdd,
            0xb5cdf0,
            0x000000,
            [
                0x1f1f1b,
                0xc70000,
                0x386e04,
                0x8b5602,
                0x3262a0,
                0x75507b,
                0x046d6f,
                0x67675a,
                0x58584d,
                0xd43b33,
                0x50801e,
                0x996a1c,
                0x4c76a9,
                0x896989,
                0x25807d,
                0x747465,
            ]
        ),
        Scheme(
            "paper",
            CommandId.ColorsPaper,
            UiText.ColorsPaper,
            0x000000,
            0xffffff,
            0xb5cdf0,
            0x000000,
            [
                0x1f1f1f,
                0xc90000,
                0x397005,
                0x8c5702,
                0x3464a3,
                0x75507b,
                0x056e6f,
                0x676767,
                0x595959,
                0xd73939,
                0x4e821d,
                0x9b6b1e,
                0x4c77af,
                0x8a6a8f,
                0x1e8182,
                0x757575,
            ]
        ),
        Scheme(
            "midnight",
            CommandId.ColorsMidnight,
            UiText.ColorsMidnight,
            0xffffff,
            0x000000,
            0x264f78,
            0xffffff,
            [
                0x767676,
                0xf78e8e,
                0x8ae234,
                0xe9b96e,
                0x89afd7,
                0xc3a1bf,
                0x34e2e2,
                0xd1d1d1,
                0x8a8a8a,
                0xfabbbb,
                0xb9ee85,
                0xf2d5a8,
                0xb8cfe7,
                0xdbc7d9,
                0x85eeee,
                0xffffff,
            ]
        ),
        Scheme(
            "phosphor",
            CommandId.ColorsPhosphor,
            UiText.ColorsPhosphor,
            0x00ff00,
            0x000000,
            0x1f5f1f,
            0x00ff00,
            [
                0x767676,
                0xf68888,
                0x8ae234,
                0xe9b96e,
                0x85acd5,
                0xc09dbc,
                0x34e2e2,
                0xd1d1d1,
                0x8a8a8a,
                0xfab8b8,
                0xb9ee85,
                0xf2d5a8,
                0xb6cde6,
                0xd9c4d7,
                0x85eeee,
                0xffffff,
            ]
        ),
        Scheme(
            "graphite",
            CommandId.ColorsGraphite,
            UiText.ColorsGraphite,
            0xaaaaaa,
            0x000000,
            0x4a4a4a,
            0xffffff,
            [
                0x767676,
                0xf68b8b,
                0x8ae234,
                0xe9b96e,
                0x88aed6,
                0xc29fbe,
                0x34e2e2,
                0xd1d1d1,
                0x8a8a8a,
                0xfab9b9,
                0xb9ee85,
                0xf2d5a8,
                0xb8cee6,
                0xdac5d8,
                0x85eeee,
                0xffffff,
            ]
        ),
    ];

    /// <summary>Returns the scheme to use.</summary>
    /// <param name="id">The <c>view.colors</c> value.</param>
    /// <param name="dark">True in dark mode, for <see cref="FollowTheme"/>.</param>
    public static ColorScheme Find(string id, bool dark) =>
        All.FirstOrDefault(scheme => scheme.Id == id) ?? All[dark ? 1 : 0];

    private static ColorScheme Scheme(
        string id,
        CommandId command,
        UiText name,
        int text,
        int background,
        int selection,
        int selectionText,
        int[] palette
    ) =>
        new(
            id,
            command,
            name,
            new TerminalColors(
                new Rgb(text),
                new Rgb(background),
                new Rgb(text),
                [.. palette.Select(color => new Rgb(color))]
            ),
            new Rgb(selection),
            new Rgb(selectionText)
        );
}
