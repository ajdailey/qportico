# Secret field

`SecretField` takes a password, passphrase or key. The characters go straight into
memory that is cleared, and leave it only as a `SecretText`. The folder uses Avalonia,
`SecretText`, and `DeadKeysNeedInputMethod` and `SecureKeyboard` of `OsTraits`, and
nothing else of the program.

## Use

| Member | Task |
|---|---|
| `Take()` | Hands the text to the caller, who disposes it, and clears the field. It throws while `IsPasting` |
| `Clear()` | Clears the text and drops a paste that still waits |
| `Load(text)` | Puts a stored text there exactly as it is. False means that nothing changed |
| `State` | `Untouched`, `Edited` by the user, or `Lost` after the field cleared a text itself |
| `Changed`, `UserEdited` | The text or `State` changed; the user changed it |
| `Refused` | A text was not taken, and why. Show a message: the field shows none |
| `IsPasting`, `PasteEnded` | A pasted text is on its way, and it ended; `Taken` tells whether a text came |
| `HasInvisible`, `IsCapsLockOn` | Show a notice while one is true |
| `HasSameText(other)`, `Read(value, read)` | Compares two fields; shows the text to a callback |
| `Texts` | The words of the field. Set its name with `AutomationProperties.Name` |

- Use the field on the UI thread. Every call from another one throws before it changes anything.
- A handler of `UserEdited`, `Changed` or `Refused` must not change the text of the field it
  is told about. Post such a change.
- A lock calls `Clear` on each field, each in its own `try`, as a handler of the owner can fail.
- Do not bind the text, log it or its length, or keep it in a `string`.
- Copy, cut, drag and undo do not exist, also while the text shows.
- When the user presses Enter while `IsPasting`, wait for `PasteEnded`, and submit only when `Taken` is true.
  `UserEdited` of any field of the form ends the wait.

**The field clears itself when it leaves its window**, also when the user changes to
another tab of a `TabControl`. `State` is then `Lost`, also after the user types. Do not save while it is. Either call
`Load` again when the field is back in a window, or tell the user and call `Clear`.

To edit a stored password, call `Load`, and after `false` do not save from the field. Save only when `State` is `Edited`.

## Behavior

- **Paste**: line ends at the end are dropped. A text is refused as a whole when it has
  a line end elsewhere, another control character such as a tab, or half of a
  character, or would get longer than `LargestLength`.
- **Hidden text**: one mark for each character, so the screen shows the length.
- **Invisible characters**, such as a zero-width space, and spaces other than the plain one show as a box while the text
  shows.
- **Characters the font lacks** come from other fonts. After 20 searches for one text, every other such character
  shows as a box. The last resort font of macOS is not used: it has a box for every character.
- **Caps Lock**: the toolkit does not report it. It is known after the first letter.
- **Screen reader**: a password field with a name and a state. Neither the text nor its
  length is given, also not while the text shows.
- **Other programs** may fill in an empty field, by the rules of a paste. A field with a text refuses.

## Input methods

| System | The field | The input method learns |
|---|---|---|
| Windows, Linux with X11 | Turns the input method off | Nothing |
| macOS | Keeps it, as dead keys need it | Each key. Avalonia does not pass on that it is a password |

- Where it is off, characters that only an input method can write, such as Chinese, and emoji come in by paste.
- With an XIM server other than IBus and Fcitx, a field in a popup is not covered when no other field of the window had
  the focus before.
- On macOS a held key types one character. The system's list of accents would show the letter.

## Secure keyboard entry

On macOS a program with the right to monitor the keyboard gets each key, unless the
program in front has turned on secure event input. `SecureEntry` turns it on while the
field has the focus and its window is active. Avalonia does not do it.

- The program calls `OsTraits.Current.SecureKeyboard.Start` before it creates the
  application and keeps the result in a `using` around the UI loop. **Without `Start`
  nothing is protected.**
- A failure is told once to the function given to `Start`. Typing goes on.
- The system calls are not thread safe: use `SecureKeyboard` on the UI thread.
- While it is on, programs that expand abbreviations or record keys get nothing.
- Windows and Linux have no such switch. Another program of the same user can read the
  keys there.

## Copies that stay

`SecretBuffer` clears its memory on each change, on growth, on `Clear` and when it is
collected. These copies belong to the toolkit or the system and cannot be cleared:

| Copy | Contents | Until |
|---|---|---|
| `TextInputEventArgs.Text`, key names in `KeyEventArgs` | One character each | The garbage collector reuses the memory |
| X11 key buffer of Avalonia | The last key | The next key |
| The system's own objects for a key: `NSEvent` and `NSString` on macOS, the message queue on Windows | The last keys | The system reuses the memory |
| Pasted `string`, and the system's clipboard | The whole text | Garbage collection; the next copy by the user |
| Text set by another program through the accessibility tree | The whole text | Garbage collection |
| Glyph numbers in Avalonia and Skia, only while the text shows | One character each | The next picture and garbage collection |
| HarfBuzz buffer, only for a shown character of several code points | That character | The next text that is shaped |
| Skia's glyph cache, only while the text shows | Which characters appeared, without order | The cache drops them |
| The picture on the screen and in the graphics memory | What the user sees | The next picture |

`SecretMemoryTests` searches the memory of the process on Linux. After typing it finds
the field's own buffer alone, and nothing after `Take`.

## Taking it to another program

1. Copy `src/Secrets`, `test/Secrets`, `SecretText` and its tests, and change the
   namespaces.
2. From `Util/Os` of core, copy `SecureKeyboard`, `ISecureInput`, `MacSecureInput`,
   `NoSecureInput` and `SecureKeyboardTests`. Add `DeadKeysNeedInputMethod`,
   `SecureKeyboard` and `SecureInput` to the platform values as in `OsTraits` and
   `MacTraits`.
3. Call `SecureKeyboard.Start` as `Gui` does, and give the result to the application.
4. Copy `SecretRules` with `SecretRuleSamples`, and the rules
   `The_secret_field_stands_alone` and `No_text_box_hides_its_text` with their samples.
5. Copy the lines on `CA1806` from `.editorconfig` and change the namespace in them.
   They make the warning about an unused result of `Load`.
6. The tests use `FakeSecureInput`, `Wait.Until` and `Bounded` of the shared test
   support and a headless application that draws with Skia.

To show a secret that is not edited, use `SecretPresenter` alone: it reads the text
through a `SecretSource` for each picture and keeps only the places of the characters.
