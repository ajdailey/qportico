# qportico-terminal

Implements `QPortico.Core.Terminal`: parses what a program sends, holds the screen and encodes keys and the mouse.
One caller at a time uses an emulator; only the immutable `TerminalFrame` may go to another thread.

`Input` carries keys, pasted text, mouse and focus reports. `Reply` carries answers to the program.

| Class | Work |
|---|---|
| `EngineEmulator`, `EngineEmulatorFactory` | The entry; terminals of one factory share one limit for pictures |
| `OutputInterpreter` | Creates and connects the classes that act on output |
| `Parser` | Splits output into text, controls, sequences and strings; holds the limits |
| `OutputHandler` | Hands each call of the parser to the class that acts: `Printer`, `ControlDispatch`, `StateDispatch`, `StringCommands`, `Queries`, `PictureCommand` |
| `Replies` | Every answer to the program |
| `Screen`, `Grid`, `Row` | The state of both screens; their cells |
| `Scrollback`, `RowSpace`, `RowView` | The rows above the main screen; all rows by number; one row to read |
| `PictureStore`, `PicturePlacer` | The pictures of a terminal; puts one into cells |
| `FrameComposer` | A frame |
| `SelectionRange`, `CopiedText` | The selection and the text of a copy |
| `TextSearch`, `SearchJobs` | The search and its work for other threads |
| `KeyEncoder`, `MouseEncoder` | What keys, pasted text and the mouse send |
| `ExtendedKeys` | The forms of keys that a program asked for |
| `KittyKeyEncoder`, `ExtendedKeyEncoder` | What keys send in the kitty keyboard protocol and for `modifyOtherKeys` |
| `Resizer`, `Reflow` | A new size; wrapping the text again |
| `WorkBudget` | Limits the work of one write |

- Output is untrusted: any bytes are accepted, and memory and work are bounded. A new operation that changes more than
  a few cells must count them in `WorkBudget`, and must limit a count from the host to the region before it loops.
- `Write` can return before the end of its bytes, at a limit or at the start of a file transfer. The caller passes the
  rest again.
- An unterminated string hides all output after it, and the parser never ends one by itself. `HiddenBytes` tells the
  owner how much is hidden, and `ShowOutput` ends the string without an effect.
- Strings and sequences that are too long or malformed have no effect. DCS other than pictures and `$ q`, APC, PM and
  SOS are ignored. C1 controls and invalid UTF-8 are not interpreted.
- Pasted text loses every control character but the tab and line ends, which become returns, so it cannot end
  bracketed paste early.

## Answers

Only `Replies` sends, and only numbers and the terminal's state enter it. Text from the
program must never be part of an answer: the remote program would then type into the user's
session. A new answer belongs there, with its longest length in the comment and a case in
`RepliesTests`.

A file that the user shows can hold a query too, and the shell then takes the answer as typed text:

- Colors are answered only when `Create` gets `answersColors`, which is off by default.
- No other answer may hold a `/`, which would name a program beside that file.
- `CSI ? 996 n` tells whether the user's own background is light or dark, never one that a program set.

These queries have an answer:

- `CSI c`, `ESC Z`, `CSI > c`
- `CSI 5 n`, `CSI 6 n`, `CSI ? 6 n`, `CSI ? 996 n`, `CSI ? u`
- `CSI Ps $ p`, `CSI ? Ps $ p`, `CSI 18 t`, `DCS $ q`
- `CSI 14 t`, `CSI 16 t` and `CSI ? Pi ; Pa ; Pv S`, only with pictures on
- OSC 4, 10, 11, 12 with `?`, only with `answersColors`

No other query has an answer, among them the title, the window, checksums, the clipboard and the
version. The answers of one write are limited.

## Strings

| String | Handling |
|---|---|
| OSC 0, 2 | Title, at most 256 characters without controls, reported once per write |
| OSC 4, 10, 11, 12, 104, 110, 111, 112 | Set, tell or reset colors |
| OSC 8 | See "Links" |
| OSC 52 | A request to copy, at most 6,141 bytes, for `CopyRequested`. Nothing is copied by itself, and a read request has no effect |
| `DCS $ q` | See "Answers" |

## Links

- Every OSC 8 ends the link before it, also one that is refused, too long or cut. Text must
  never belong to an earlier address.
- A line end on the main screen and a shell's prompt (`CSI ? 2004 h`) also end the link, so that a link left open takes
  no output of later commands.
- An address over 2,083 bytes or with characters outside printable ASCII gives no link.
- Any scheme is stored. The caller decides what opens.
- `ILinkTable.Add` must free no link, because the rows a resize has placed are on no screen yet.

## File transfer

`TransferDetector` finds the header `sz` and `rz` send first and checks its checksum.
`Write` returns right after it and `TransferOffered` gives the direction. The header also
shows as text, and a caller that takes no transfer passes the rest as always.

## Pictures

A Sixel picture is decoded while its data arrives. At the end of the data `PicturePlacer` puts it into
cells. `SetCellPixels` gives the size of a cell for later pictures. With `SetPictures(false)`, pictures are ignored and
programs learn neither of pictures nor of the size of a cell; those that show stay.

| Limit | Value | Beyond it |
|---|---|---|
| Side | 4,096 pixels | Cut |
| Pictures of a terminal | 64 MB, and 4,096 pictures | The oldest one goes |
| Pictures of all terminals with one `PictureBudget` | 256 MB | The terminal's own oldest go, never those of another |

- A cell shows text or a part of a picture. Each removes the other.
- Cells and stored rows hold a picture's number, never the picture. For a number that `PictureStore.Find` does not know,
  show an empty frame.
- Give a row its parts through `Row`, and remove a `Row` or `Grid` that is thrown away with `DropPictures` or
  `Clear`: a missed call leaves a picture in memory.
- Limits must count `DecodedPicture.Bytes`, not width times height: a size or a fill takes no memory.
- `SixelReference` in the tests is a second implementation of the rules. A changed rule or limit needs a
  change in both.

## Screen

Every change of a row must go through the methods of `Row`, which keep both halves of a wide character together.

- Format characters, such as direction controls, are dropped, except U+200C and U+200D.
- A character takes 16 combining marks at most; further ones are dropped.

## Scrollback

A row that scrolls out of the main screen is packed into a page with its links and marks, so it does not depend on the
terminal's tables. A terminal keeps at most 256 MB of pages and pictures; the oldest rows go first.

- A row's number is its place counted from the first row of the session. Scrolling and a
  new height keep it; a new width gives every row a new number, and none is used again.
- Read a row of the user's view through `RowSpace` and `RowView`, never from `Row` alone:
  the numbers in a packed row's cells belong to that row. A `RowView` is valid until the
  terminal changes.
- A row of the scrollback can have another width than the screen: read it from `RowView.Cells.Columns`.
- `CSI 3 J` and a full reset clear the scrollback.

## New size

`OutputInterpreter.Resize` changes the size, also inside a sequence.

| Part | Behavior |
|---|---|
| Main screen and scrollback | One text, which a new width wraps again. The oldest rows of a long scrollback can keep their width |
| Text below the cursor | Lost when it does not fit |
| Alternate screen | Cut or extended |
| Margins | Removed |
| Pictures | Not wrapped. Parts past the new edge are lost |

## Frames

A frame shares nothing with the terminal, so any thread can read it, its pictures included. The number of a link in a
cell can later name another link: `FrameLinks` gives a frame its own numbers and copies the addresses.
`FrameColors` does the same for the colors of underlines.

`CellStyle` has four words, which rows compare and store as they are. The color of the underline is in the free bits of
the first and the third, so it costs no memory. A new attribute needs a bit from it or a fifth word.

- Hidden text is blank and has no link. Text in the color of its background has no link either.
- A row that is cut at the edge of the screen is not `Wrapped`: joined to the next row, it would give an address or
  text that did not show.

## Selection

A selection holds row numbers, so it stays on its text while output scrolls. A copy gives the text as it
was when the user last changed the selection. `TerminalFrame.SelectionChanged` is true while the screen shows another.

- Another width, the other screen or a full reset ends it.
- `SelectedText` gives only what frames showed: hidden characters as blanks, nothing past the edge of the screen.
- `SelectionUnit.Rectangle` gives one line for each row and joins none.

## Search

`StartSearch` checks the text or pattern, and frames mark its matches. `Find` begins to look for one
match. All matching runs in jobs, on copied text:

1. After `StartSearch`, `Find`, each `Capture` and each returned job, call `TakeSearchJob`.
2. Run the job on a worker. Output, a new size and all other calls can go on.
3. Give it to `ReturnSearchJob`, also when it did not run, then capture again: marks can be new. The
   result is `Searching` until the search for a match ends.

- A text or pattern over 256 characters, or a pattern that is too large, gives `TooLarge`; one that takes too long gives
  `TooSlow`, which ends the search.
- New text shows without marks until its job is back.
- The searched text is the one on the screen, without the characters that Unicode calls default ignorable:
  `pass<U+200D>word` is found as `password`. Both forms of an accented letter are equal.
- Do not use .NET's `Normalize`: its data comes from the system, and without that it does nothing.
- Do not use `NonBacktracking`: it does not check its time limit while it builds states.
- Another width, the other screen and `Reset` end a running search as `Interrupted`.

## Keys and mouse

`KeyEncoder` and `MouseEncoder` send what xterm sends. A mouse report on a row of the scrollback sends nothing.

A program can ask to tell keys such as `Shift+Enter` and Enter apart. `ExtendedKeys` holds the request:

| Request | Supported |
|---|---|
| kitty keyboard protocol, `CSI = u`, `CSI > u`, `CSI < u` | All five flags |
| `modifyOtherKeys`, `CSI > 4 ; n m` | Levels 1 and 2 |

- Enter, Tab, Backspace and text without Ctrl and Alt must keep their usual form in both, so that a user can type
  `reset` after a program that ended without turning the form off. The exception is flag 8, all keys as codes. Then
  only `Reset` with `keepsText` ends it, which the app offers as a command.
- `TerminalKeyPress` carries releases and repeats too. A release and a modifier key send something only to a program
  that asked, and do not scroll to the live screen.
- `TerminalKeyPress.ToString` must not contain the text: it can be a letter of a password.
- `ESC c` and `CSI ! p` end both forms on both screens. Leaving the alternate screen ends what was turned on there.

## Character width

A cluster takes the sum of the widths of its characters, as `wcwidth` counts them
on the remote host. The first row that fits applies:

| Characters | Columns |
|---|---|
| U+00AD and characters with `Prepended_Concatenation_Mark` | 1 |
| Categories Mn, Me and Cf; characters named `HANGUL JUNGSEONG` or `HANGUL JONGSEONG`; U+3164 and U+FFA0 | 0 |
| East Asian Width W or F | 2 |
| All others | 1 |

To change the Unicode version, put its `UnicodeData.txt`, `EastAsianWidth.txt`, `PropList.txt` and
`DerivedCoreProperties.txt` in a folder outside the repository, then:

1. Run `scripts/width-table.py <folder>`, which writes `WidthTable.g.cs`, `ComposedTable.g.cs` and
   `IgnorableTable.g.cs`.
2. Run the tests with `QPORTICO_UNICODE_DATA=<folder>`. `WidthTableTests` compares
   every code point with its own reading of the files.
   `ComposedTextTests` and `IgnorableTests` compare the other two tables with them.
3. Update `Digest` in the three classes. Without the files, the tests compare only
   these checksums.

## Tests

The tests that derive from `ContractTests` use only the interface, so they can run against another implementation.

- The parser, search and picture tests compare with a second implementation of the rules: `Model`, `ReferenceSearch`,
  `PictureModel`. A changed rule or limit needs a change in both.
- `QPORTICO_FUZZ_SEED` and `QPORTICO_FUZZ_BYTES` choose another run of the classes with mutated output; a failure names
  its seed. Tests take random numbers from `RepeatableRandom`.
- Tests of a search use `ManualClock` and run the jobs themselves, with `TestTerminal.MarkedFrame`.
- `RecordedCasesTests` compares the screen, the styles and the answers with xterm 398. A wanted difference is an entry in
  `_deviations` or `RecordedDeviations` with its reason.
- Call `TestScreen.Check` after each new kind of change. It tests what must hold for every screen.
