#!/usr/bin/env python3
"""Writes the terminal's tables of character widths, of composed characters and of those that
show nothing from the Unicode Character Database.

Usage: width-table.py FOLDER

FOLDER holds UnicodeData.txt, EastAsianWidth.txt, PropList.txt and
DerivedCoreProperties.txt of one version, from
https://www.unicode.org/Public/<version>/ucd/. qportico-terminal/README.md states the
rules; WidthTableTests and IgnorableTests compare the tables with their own reading of
them, ComposedTextTests the composed characters with those of .NET.
"""

import hashlib
import pathlib
import re
import sys

WIDTHS = "qportico-terminal/src/Engine/WidthTable.g.cs"
COMPOSED = "qportico-terminal/src/Engine/ComposedTable.g.cs"
IGNORABLE = "qportico-terminal/src/Engine/IgnorableTable.g.cs"
WIDTH_FILES = ("UnicodeData.txt", "EastAsianWidth.txt", "PropList.txt")
FILES = (*WIDTH_FILES, "DerivedCoreProperties.txt")
CODE_POINTS = 0x110000
PAGE = 256


def property_values(text):
    """Yields each code point with its value from a file of ranges."""
    for line in text.splitlines():
        line = line.split("#")[0]
        if ";" not in line:
            continue
        points, value = (part.strip() for part in line.split(";")[:2])
        first, _, last = points.partition("..")
        for point in range(int(first, 16), int(last or first, 16) + 1):
            yield point, value


def zero_width(text):
    """Yields the code points whose category or name gives them no width."""
    first = 0
    for line in text.splitlines():
        point, name, category = line.split(";")[:3]
        point = int(point, 16)
        if name.endswith(", First>"):
            first = point
            continue
        start = first if name.endswith(", Last>") else point
        jamo = name.startswith(("HANGUL JUNGSEONG", "HANGUL JONGSEONG"))
        if category in ("Mn", "Me", "Cf") or jamo:
            yield from range(start, point + 1)


def widths(texts):
    table = bytearray([1]) * CODE_POINTS
    for point, value in property_values(texts["EastAsianWidth.txt"]):
        if value in ("W", "F"):
            table[point] = 2
    for point in zero_width(texts["UnicodeData.txt"]):
        table[point] = 0
    # The Hangul fillers are letters without a glyph.
    table[0x3164] = table[0xFFA0] = 0
    table[0x00AD] = 1
    for point, value in property_values(texts["PropList.txt"]):
        if value == "Prepended_Concatenation_Mark":
            table[point] = 1
    return table


def composed(text):
    """Reads the decompositions and the combining classes.

    Returns the canonical decompositions as (character, first, second), with 0 for no
    second one, those that compose again, and a class for each code point: its combining
    class, or 255 for another one that can change with the character before it or alone.
    """
    classes = bytearray(CODE_POINTS)
    parts = {}
    for line in text.splitlines():
        fields = line.split(";")
        point = int(fields[0], 16)
        classes[point] = int(fields[3])
        if fields[5] and not fields[5].startswith("<"):
            parts[point] = [int(part, 16) for part in fields[5].split()]
    # Composition exclusions are left out: "again" also has what NFC keeps apart.
    again = {}
    for point, (first, *second) in sorted(parts.items()):
        if second and not classes[point] and not classes[first]:
            if (first, second[0]) in again:
                sys.exit("Two characters have the same decomposition")
            again[first, second[0]] = point
    if 255 in classes:
        sys.exit("255 is a combining class")
    jamo = [*range(0x1161, 0x1176), *range(0x11A8, 0x11C3)]
    alone = [point for point in parts if point not in again.values()]
    # One that composes again from a part that does not is not the end of its decomposition.
    for point in sorted(again.values()):
        if parts[point][0] in alone:
            sys.exit(f"U+{point:04X} has a part that changes")
    for point in [*jamo, *(second for _, second in again), *alone]:
        classes[point] = classes[point] or 255
    table = [(point, *part, 0)[:3] for point, part in sorted(parts.items())]
    return table, again, classes


def ignorable(text):
    """Returns the first and the last code point of each run of ignorable ones, in turn."""
    points = sorted(
        point
        for point, value in property_values(text)
        if value == "Default_Ignorable_Code_Point"
    )
    ends = []
    for point in points:
        if ends and ends[-1] == point - 1:
            ends[-1] = point
        else:
            ends += [point, point]
    return ends


def rows(values):
    for at in range(0, len(values), 24):
        yield "        " + " ".join(f"{value}," for value in values[at : at + 24])


def paged(table, pack=bytes):
    """Returns the page of each block of code points, and the pages."""
    pages = {}
    index = [
        pages.setdefault(pack(table[at : at + PAGE]), len(pages))
        for at in range(0, CODE_POINTS, PAGE)
    ]
    if len(pages) > 256:
        sys.exit("A page number no longer fits in a byte")
    return index, b"".join(pages)


def quarters(page):
    return bytes(
        page[i] | page[i + 1] << 2 | page[i + 2] << 4 | page[i + 3] << 6
        for i in range(0, PAGE, 4)
    )


def array(comment, kind, name, values):
    return [
        f"    /// <summary>{comment}</summary>",
        f"    private static System.ReadOnlySpan<{kind}> {name} =>",
        "    [",
        *rows(values),
        "    ];",
        "",
    ]


def write(path, version, files, summary, name, body):
    lines = [
        "// <auto-generated>",
        f"// Written by scripts/width-table.py from Unicode {version}, whose license is in",
        "// NOTICE. SHA-256 of the files:",
        *(f"// {hashlib.sha256(data).hexdigest()} {file}" for file, data in files.items()),
        "// </auto-generated>",
        "",
        "namespace QPortico.Terminal.Engine;",
        "",
        f"/// <summary>{summary}</summary>",
        f"internal static class {name}",
        "{",
        *body,
        "}",
        "",
    ]
    output = pathlib.Path(__file__).resolve().parent.parent / path
    output.write_text("\n".join(lines), encoding="ascii", newline="\n")


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    folder = pathlib.Path(sys.argv[1])
    data = {name: (folder / name).read_bytes() for name in FILES}
    texts = {name: content.decode("utf-8") for name, content in data.items()}
    # UnicodeData.txt does not state its version.
    versions = {
        re.match(rf"# {name[:-4]}-([\d.]+)\.txt", texts[name])[1] for name in FILES[1:]
    }
    if len(versions) != 1:
        sys.exit(f"The files are of different versions: {sorted(versions)}")
    version = versions.pop()

    index, pages = paged(widths(texts), quarters)
    write(
        WIDTHS,
        version,
        {name: data[name] for name in WIDTH_FILES},
        "The number of columns a character takes.",
        "WidthTable",
        [
            *array("The page of each block of 256 code points.", "byte", "Index", index),
            *array(
                "64 bytes per page, 2 bits per code point, the first in the low bits.",
                "byte",
                "Pages",
                pages,
            ),
            "    /// <summary>Returns 0, 1 or 2.</summary>",
            '    /// <param name="scalar">The code point, at most U+10FFFF.</param>',
            "    internal static int Of(int scalar) =>",
            "        Pages[Index[scalar >> 8] << 6 | scalar >> 2 & 63] >> (scalar & 3) * 2 & 3;",
        ],
    )
    print(f"{WIDTHS}: {len(index) + len(pages)} bytes")

    table, again, classes = composed(texts["UnicodeData.txt"])
    index, pages = paged(classes)
    places = {point: at for at, (point, _, _) in enumerate(table)}
    pairs = [places[point] for _, point in sorted(again.items())]
    write(
        COMPOSED,
        version,
        {"UnicodeData.txt": data["UnicodeData.txt"]},
        "The canonical decompositions of characters, without those of Hangul syllables.",
        "ComposedTable",
        [
            *array("The page of each block of 256 code points.", "byte", "Index", index),
            *array("One byte per code point.", "byte", "Classes", pages),
            *array("The characters, in order.", "int", "Whole", [row[0] for row in table]),
            *array("The first part of each.", "int", "First", [row[1] for row in table]),
            *array("The second part of each, or 0.", "int", "Second", [row[2] for row in table]),
            *array(
                "The places of those that compose again, ordered by their parts.",
                "ushort",
                "Pairs",
                pairs,
            ),
            "    /// <summary>",
            "    /// Returns the combining class; 255 for a character without one that changes alone or",
            "    /// with the one before it; else 0.",
            "    /// </summary>",
            '    /// <param name="scalar">The code point, at most U+10FFFF.</param>',
            "    internal static int ClassOf(int scalar) => Classes[Index[scalar >> 8] << 8 | scalar & 255];",
            "",
            "    /// <summary>Finds the parts of a character.</summary>",
            '    /// <param name="scalar">The character.</param>',
            '    /// <param name="first">The first part, which can have parts too.</param>',
            '    /// <param name="second">The second part, or 0.</param>',
            "    internal static bool TryDecompose(int scalar, out int first, out int second)",
            "    {",
            "        var at = System.MemoryExtensions.BinarySearch(Whole, scalar);",
            "        (first, second) = at < 0 ? (0, 0) : (First[at], Second[at]);",
            "        return at >= 0;",
            "    }",
            "",
            "    /// <summary>Returns the character two others make, or 0.</summary>",
            '    /// <param name="first">The first one.</param>',
            '    /// <param name="second">The second one.</param>',
            "    internal static int Compose(int first, int second)",
            "    {",
            "        var (low, high) = (0, Pairs.Length - 1);",
            "        while (low <= high)",
            "        {",
            "            var middle = (low + high) / 2;",
            "            int at = Pairs[middle];",
            "            var order = (First[at], Second[at]).CompareTo((first, second));",
            "            if (order == 0)",
            "            {",
            "                return Whole[at];",
            "            }",
            "            (low, high) = order < 0 ? (middle + 1, high) : (low, middle - 1);",
            "        }",
            "        return 0;",
            "    }",
        ],
    )
    size = len(index) + len(pages) + 12 * len(table) + 2 * len(pairs)
    print(f"{COMPOSED}: {size} bytes, {len(table)} characters, {len(pairs)} pairs")

    ends = ignorable(texts["DerivedCoreProperties.txt"])
    write(
        IGNORABLE,
        version,
        {"DerivedCoreProperties.txt": data["DerivedCoreProperties.txt"]},
        "The characters that Unicode calls default ignorable: most show nothing.",
        "IgnorableTable",
        [
            *array("The first and the last one of each run.", "int", "Ends", ends),
            "    /// <summary>Tells whether a character is one of them.</summary>",
            '    /// <param name="scalar">The code point.</param>',
            "    internal static bool Contains(int scalar)",
            "    {",
            "        var at = System.MemoryExtensions.BinarySearch(Ends, scalar);",
            "        return at >= 0 || (~at & 1) != 0;",
            "    }",
        ],
    )
    print(f"{IGNORABLE}: {len(ends) // 2} runs")


if __name__ == "__main__":
    main()
