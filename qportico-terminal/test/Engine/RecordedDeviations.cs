namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// The recorded cases in which this terminal answers, or styles a cell, in another way than xterm
/// 398 and is meant to: the name of the case and what this terminal gives instead.
/// </summary>
internal static class RecordedDeviations
{
    internal static readonly Dictionary<string, string> Answers = new()
    {
        // A query for the title, the version, checksums or the window gets no answer.
        ["DA3"] = "replies ",
        ["xtversion"] = "replies ",
        ["query 11t"] = "replies ",
        ["query 19t"] = "replies ",
        ["query ?5n"] = "replies ",
        ["query ?15n"] = "replies ",
        ["string then text"] = "replies ESC[0n",
        // The cell of the test is 10 by 20 pixels.
        ["query 14t"] = "replies ESC[4;480;800t",
        // DA1 and DA2 claim only what this terminal has.
        ["DA1"] = "replies ESC[?64;4;21;22c",
        ["DECID"] = "replies ESC[?64;4;21;22c",
        ["DECID again"] = "replies ESC[?64;4;21;22c",
        ["query c"] = "replies ESC[?64;4;21;22c",
        ["query 0c"] = "replies ESC[?64;4;21;22c",
        ["DA2"] = "replies ESC[>41;383;0c",
        ["query >0c"] = "replies ESC[>41;383;0c",
        // A mode without a function is not known. xterm knows more.
        ["DECRQM 2"] = "replies ESC[2;0$y",
        ["DECRQM 12"] = "replies ESC[12;0$y",
        ["DECRQM ?4"] = "replies ESC[?4;0$y",
        ["DECRQM ?8"] = "replies ESC[?8;0$y",
        ["DECRQM ?40"] = "replies ESC[?40;0$y",
        ["DECRQM ?45"] = "replies ESC[?45;0$y",
        ["DECRQM ?67"] = "replies ESC[?67;0$y",
        ["DECRQM ?1005"] = "replies ESC[?1005;0$y",
        ["DECRQM ?1015"] = "replies ESC[?1015;0$y",
        ["DECRQM ?1016"] = "replies ESC[?1016;0$y",
        ["DECRQM ?1036"] = "replies ESC[?1036;0$y",
        ["DECRQM ?1039"] = "replies ESC[?1039;0$y",
        ["DECRQM ?1045"] = "replies ESC[?1045;0$y",
        // A program cannot change the number of columns or the meaning of Alt, so these are always off.
        ["DECRQM ?3"] = "replies ESC[?3;4$y",
        ["?3h"] = "replies ESC[?3;4$y",
        ["?40 ?3"] = "replies ESC[?3;4$y",
        ["DECRQM ?1034"] = "replies ESC[?1034;4$y",
        ["set ?1034"] = "replies ESC[?1034;4$y",
        ["DECSTR mode ?1034"] = "replies ESC[?1034;4$y",
        ["RIS mode ?1034"] = "replies ESC[?1034;4$y",
        ["save restore ?1034"] = "replies ESC[?1034;4$y",
        ["restore unsaved ?1034"] = "replies ESC[?1034;4$y",
        // The wheel sends arrow keys from the start, and marked updates are known.
        ["DECRQM ?1007"] = "replies ESC[?1007;1$y",
        ["DECRQM ?2026"] = "replies ESC[?2026;2$y",
        // An omitted number is 0.
        ["DECRQM none"] = "replies ESC[0;0$y",
        ["DECRQM ? none"] = "replies ESC[?0;0$y",
        // All modes are saved, and restoring one never saved does nothing.
        ["save restore ?66"] = "replies ESC[?66;1$y",
        ["save restore ?1006"] = "replies ESC[?1006;1$y",
        ["restore unsaved ?1006"] = "replies ESC[?1006;1$y",
        ["restore unsaved ?2004"] = "replies ESC[?2004;1$y",
        // Settings of features this terminal does not have.
        ["DECRQSS \"q"] = "replies ESCP0$rESC\\",
        ["DECRQSS $|"] = "replies ESCP0$rESC\\",
        ["DECRQSS *x"] = "replies ESCP0$rESC\\",
        ["DECRQSS >4m"] = "replies ESCP0$rESC\\",
        // C0 inside a string is left out.
        ["DECRQSS BEL"] = "replies ESCP1$r0mESC\\",
        ["DCS $qm with LF"] = "replies ESCP1$r0mESC\\",
        ["DEL in OSC"] = "title ab",
        // Underline shapes and overline are known.
        ["DECRQSS m underline"] = "replies ESCP1$r0;4:3;31;102mESC\\",
        ["sgr 4:1"] = "replies ESCP1$r0;4mESC\\",
        ["sgr 4:2"] = "replies ESCP1$r0;21mESC\\",
        ["sgr 4:3"] = "replies ESCP1$r0;4:3mESC\\",
        ["sgr 4;4:0"] = "replies ESCP1$r0mESC\\",
        ["SGR 4:1;38;5"] = "replies ESCP1$r0;4;30mESC\\",
        ["sgr 53"] = "replies ESCP1$r0;53mESC\\",
        // So is the color of the underline.
        ["SGR 4;58;5;9;31"] = "replies ESCP1$r0;4;31;58:5:9mESC\\",
        ["sgr 58:5:1;1"] = "replies ESCP1$r0;1;58:5:1mESC\\",
        ["sgr 58:2::1:2:3;1"] = "replies ESCP1$r0;1;58:2::1:2:3mESC\\",
        ["sgr 58;2;1;2;3;1"] = "replies ESCP1$r0;1;58:2::1:2:3mESC\\",
        // An omitted value of a color is 0; xterm then sets no color.
        ["sgr 38;5;"] = "replies ESCP1$r0;30mESC\\",
        ["sgr 38;5;;1"] = "replies ESCP1$r0;1;30mESC\\",
        ["sgr 38;5;:1;4"] = "replies ESCP1$r0;1;4;30mESC\\",
        ["sgr 38;2;1;;3"] = "replies ESCP1$r0;38:2::1:0:3mESC\\",
        ["sgr 38;2;;;;1"] = "replies ESCP1$r0;1;38:2::0:0:0mESC\\",
        // Bold does not change a color.
        ["alt SGR"] = "replies ESCP1$r0;1;31mESC\\",
        // A blank cell has no text color.
        ["bce col1 ECH"] = "style [0;42m",
        ["bce col1 ICH"] = "style [0;42m",
        ["bce col1 DECIC"] = "style [0;42m",
        // Color names, a fourth part and an index that is no number are refused.
        ["OSC4 'red'"] = "replies ESC]4;1;rgb:cdcd/0000/0000ESC\\",
        ["OSC4 'rgbi:1/0/0'"] = "replies ESC]4;1;rgb:cdcd/0000/0000ESC\\",
        ["OSC4 'rgb:1/2/3/4'"] = "replies ESC]4;1;rgb:cdcd/0000/0000ESC\\",
        ["OSC4 index 256"] = "replies ",
        ["OSC4 index 1x"] = "replies ",
        ["OSC4 bad index"] = "replies ",
        // Only the listed colors are reset, and a bad index ends the list. xterm also resets color 2.
        ["OSC 104;1"] =
            "replies ESC]4;1;rgb:cdcd/0000/0000ESC\\ESC]4;2;rgb:2222/2222/2222ESC\\ESC]4;3;rgb:3333/3333/3333ESC\\",
        ["OSC 104;300;2"] =
            "replies ESC]4;1;rgb:1111/1111/1111ESC\\ESC]4;2;rgb:2222/2222/2222ESC\\ESC]4;3;rgb:3333/3333/3333ESC\\",
        // The cursor keeps its color; in xterm it follows the text while no other is set.
        ["OSC 10 reverse"] =
            "replies ESC]10;rgb:ffff/ffff/ffffESC\\ESC]11;rgb:0000/0000/0000ESC\\ESC]12;rgb:0000/0000/0000ESC\\",
        ["OSC 11 set reverse"] =
            "replies ESC]10;rgb:ffff/ffff/ffffESC\\ESC]11;rgb:2222/2222/2222ESC\\ESC]12;rgb:0000/0000/0000ESC\\ESC]10;rgb:2222/2222/2222ESC\\ESC]11;rgb:ffff/ffff/ffffESC\\ESC]12;rgb:0000/0000/0000ESC\\",
        // A full reset includes all colors.
        ["RIS colors"] =
            "replies ESC]4;1;rgb:cdcd/0000/0000ESC\\ESC]10;rgb:0000/0000/0000ESC\\ESC]11;rgb:ffff/ffff/ffffESC\\ESC]12;rgb:0000/0000/0000ESC\\",
        // An empty title is empty; xterm shows its name.
        ["title empty"] = "title ",
        ["title no text"] = "title ",
        // xterm still had the title of the case before.
        ["OSC CAN"] = "title ",
        ["OSC ESC E"] = "title ",
        ["OSC ESC ESC \\"] = "title ",
        ["OSC ESC LF \\"] = "title ",
        // Ten titles are saved.
        ["title 22 many"] = "title 2",
    };
}
