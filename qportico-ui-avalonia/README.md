# qportico-ui-avalonia

The Avalonia views: `QPorticoApplication`, `MainWindow`, `AboutDialog`,
`TextWindow` (the log, options and licenses), `WindowBusyCursor`, and
`AvaloniaUiDispatcher`, the only class that posts to the UI thread. `Session` holds
the tabs and what a tab shows, `Dialogs` the Connect, Preferences and close dialogs and `MessageWindow`,
`Terminal` the terminal control, `Hosts` the panel with the hosts, and `Secrets` the
[field for passwords](src/Secrets/README.md).

- A view implements a contract from `qportico-app`, takes its text from
  `Messages` and does not reference a controller.
- `Platform.MenuBar` places the menus: `WindowMenuBar` in the window on Windows
  and Linux, `MacMenuBar` in the macOS menu bar, with About and Preferences in the application
  menu and the items of the system from `MacWindowMenu` in the Window menu. `OsTraits.HasApplicationMenu` chooses the class once.
- `Platform.MacApplicationMenu` gives the application its menu in `Initialize`. Avalonia
  reads that menu once, before the first window, and puts its own "About Avalonia" there
  when it finds none.
- `Platform.MinimizedPicture` keeps the content of windows out of the previews of the system. A minimized window draws
  nothing, and the system would go on to show its last picture. It follows each window that opens, so a new kind of
  window needs nothing.

  | System | Class | What the previews show |
  |---|---|---|
  | Windows | `WindowsMinimizedPicture` | The icon while the setting is on or a password shows in that window, else the content. It counts for a window that is not minimized too |
  | macOS | `MacMinimizedPicture` | The icon, as the picture of a minimized window in the Dock |
  | Linux | None | What the desktop keeps |

- `Platform.ShownSecrets` follows `SecretField.IsShown` in all windows, also in tabs that are not selected.
  - It hides every shown password of a window that is minimized, on Windows before the system takes the last picture.
  - The icon comes inside the change of `IsShown`, before a character is drawn. It goes only when the window has been
    drawn without the password and is on the screen, active or behind a window it owns. `Win+D` sends no message before it
    minimizes a window, and leaves one with an open dialog as it is.
  - Show a password in a `SecretField` only. Another control needs the same protection.
- `Theme.AccentColors` makes links, texts on the accent color of the desktop, and the selected row of a list readable at
  4.5 to 1 in both themes. Do not use `SystemAccentColor` for a text: it can be any color.
- `Dialogs.Modal` limits each window to the height of the screen with `ScreenFit`. Put what can get high into a
  `ScrollViewer`, and the buttons and the error below it.
- `Platform.LiveArea` holds each message that appears by itself: an error of a dialog, the strip and the banner of a
  session, the notice below a password field. Do not hide such a text with `IsVisible`, or a screen reader on Windows does
  not say it.
- Call `Platform.PeerTree.Connect` for a part of a window that shows again with a field for the focus. Without it a screen
  reader gets no name for the field.
- `Platform.Desktop` calls the clipboard, the file manager and the browser through
  `UiTasks`, which logs a failure and calls back. The Copy buttons of the dialogs use
  it too, as does the link in `AboutDialog`; their notice shows in the main window.
- `Platform.PictureClipboard` gives the clipboard PNG bytes on Linux and macOS and a bitmap on Windows, by
  `OsTraits.PngClipboardType`. From a bitmap the toolkit makes a PNG on the UI thread at each paste, so on Windows
  pasting a very large picture holds up the window. The bitmap is freed when the program copies something else.
- `Desktop.AskPictureFile` sets `ShowOverwritePrompt`, without which GTK replaces a file unasked. On Linux it sets
  no pattern and no default extension: the toolkit adds an extension after the question, and the file replaced
  would be another than the one asked about.
- A question with `QuestionForm.ComesUnasked` takes no focus: nothing in its panel is focusable until
  `ISessionView.FocusQuestion`, and again once the focus has left it. It leaves the lower 56 pixels of the tab free,
  where the button of the message that can follow it appears. A second click must not press that.
- `SessionView.WatchQuestion` tells `ISessionInput.SeeQuestion` when such a question has its first frame in the
  selected tab of the active window. A yes counts from one second after that.
- `HostsPanel` is one flat list of groups and hosts, so the toolkit makes views for the visible rows only.
  - `Show` replaces all rows, and keeps the selected one, the focus and the place. It closes the menu of a row first.
    Code that runs while the toolkit takes the rows out, such as a handler of `Closed` or `LostFocus`, must not move the
    focus into the list, scroll it or lay it out: the toolkit then loses count of its rows and throws.
  - Typed text and the Edit menu go to its search field while the panel has the focus, never to the terminal behind it.
  - A key that connects, goes to a session, hides the panel or opens a menu calls `HeldKey.Spend`, or its repeats go to
    the host.
  - `HostsPanelEdge` changes the width. A click there leaves the focus where it is; only Tab gets to the edge. The width is saved
    when the key goes up.
  - The name of a host goes through `Mnemonics.Literal` in a menu, and a row tells a screen reader its `Spoken` text.
- `BannerView` shows the mark of each host's banner in bold at the left edge and sets the host's text in below it. Keep
  that distance: without it a line the window wraps could look like a mark. A direct connection has no mark.
- `Platform.KeyboardLayout` tells what a key types alone and with Shift, while anything else is held too. `KeyMapper`
  needs it for the name of a key in the Kitty form and for the comma key with Shift, which is a shortcut on Windows and
  Linux. `OsTraits.KeyboardSource` chooses the class once. Where the system does not tell, `KeyMapper` goes by the event
  and the place of the key.

  | System | Class | When the keys are read again |
  |---|---|---|
  | Windows | `WindowsKeyboardLayout` | At a key, when the UI thread has another layout |
  | macOS | `MacKeyboardLayout` | At a key, when the layout or the kind of keyboard is another one. Ask on the first thread only: the system ends a program that asks from another |
  | Linux | `X11KeyboardLayout` | When the X server tells of a change. Each event names the layout in use |

  - On Linux a background task has a connection of its own. Do not ask the server on the UI thread: it can be slow.
  - `X11Loss` keeps the end of the server from ending the program on that task. The toolkit still ends it, as before.
- The window looks up each key in `Keymap` before the focused control gets it.
  `KeyMapper` translates the rest for the program in the terminal.
- With Ctrl, `KeyMapper.OnLayout` tells what the key types on the user's layout. A key in the place of a US letter
  never gets the control code of that letter unless it types it, or a letter of another script: the comma key of a French
  keyboard is in the place of the M, whose code is Enter. Do not use `KeySymbol` or `Key` alone: Windows gives no symbol
  with Ctrl, and X11 names an accented letter by its place. `KeyLayoutTests` checks every key of five layouts.
- `KeyInput` holds the keys that are down, because the toolkit marks no repeat and drops a release when the focus goes.
  A key whose press was not sent must send no release: a shortcut, a dead key, a key of an input method. Typed text
  goes with a key only when that key alone types it.
- `KeyMapper.LeftOptionAsAlt` makes the left Option key of macOS Alt. The press must be handled then: an unhandled one
  types a character or starts an accent.
- `ModifiedKeys` keeps Space and Enter with Alt, Ctrl or Cmd from the controls of all windows: the toolkit would
  press the focused button. A control that needs them overrides the default of `TakesAllProperty`, as the terminal
  does. A new window that can open without the main one must call `ModifiedKeys.Register`. Do not mark Alt+Space as
  handled on Windows, which then does not open the window's menu. Mark the others below the window, not at it, or the
  release of Alt opens the menu bar. Test a menu or a flyout with `HeadlessApplication.WithPopupWindows`: on a real
  system it is a window of its own, whose keys do not pass the one below.
- `HeldKey` tells a repeat from a press for `MenuKeys`, `QuestionPanel` and `HostsPanel`. Register it first: it has to
  see every key. It drops the repeats of a key that answered a question, closed a dialog or opened a window until the
  key goes up, so that they reach neither the terminal nor a button of that window.
- `MenuKeys` gives all keys to an open menu. Register it right after `HeldKey` and before every other class handler for
  keys, or shortcuts run behind the menu.
- `AltTap` gives Alt to that program, except for a tap of the left Alt key alone,
  which opens the menu bar. It is a class handler, because the toolkit's own
  access key handler listens on the window too.
- `QPorticoApplication` takes a function that composes the main window, because
  a window can be created only after Avalonia has started, and the result of
  `SecureKeyboard.Start`, without which typed passwords are not protected on macOS.
- `QuestionPanel` uses a `SecretField` for each secret answer and shows below it why a
  text was refused, that Caps Lock is on and that the text has characters the user
  cannot see. Enter waits for a paste that has not ended. A repeat of a held Enter or Escape, or of Space on a
  button, does nothing: the key can have been pressed for the terminal, a dialog or the question before.
  Do not type a secret into a `TextBox`, which keeps it in strings. An answer that is no secret is typed into one; `SessionView`
  empties it at once.
- `src/icons/` holds the PNG files `tools/icons.sh` renders. `AboutDialog` shows
  the dark or light logo for the theme in use.
- Each window sets `qportico.ico` of `qportico-dist` as its icon. Windows takes the size
  it needs from the file. macOS shows no window icons.
- A style in `QPorticoApplication.axaml` names each button for screen readers after its
  label without the underscore of the access key. Avalonia does it only for labels and
  menu items. `AutomationProperties.SetName` on a button takes precedence.

## Terminal control

- `CellFont` measures the font. A cell is a whole number of pixels, and
  `FramePainter` places each glyph on its column, so no text drifts.
- `CellFont.IsFixedWidth` measures whether a font suits. When the system has only
  proportional ones, each glyph is centered in its cells and shrunk where it is wider.
- `InstalledFonts` measures the fonts for the list in the preferences, on a worker and with SkiaSharp. Do not use
  `CellFont.IsFixedWidth` or `FontManager` for that: the toolkit keeps every font it has opened, and takes one of those
  first for a character the terminal's font lacks.
- A character the font lacks comes from another font, shrunk to its cells. A
  character with marks is shaped alone.
- `BoxDrawing` draws U+2500 to U+259F from pixels, so lines and blocks join at any
  size.
- `FramePainter` draws all backgrounds, then the pictures, the text and the cursor.
- `UnderlinePainter` draws below the text of a row. Its shapes are boxes of whole pixels, so that they stay sharp at
  any scale, and must stay inside the cell.
- `PicturePainter` draws each place of `TerminalFrame.Pictures` into the rectangle of its cells and clips it
  there: pixel by pixel when the picture was made for the cell size in use, else scaled. A picture without a
  bitmap shows as an empty frame, so painting never waits. Selected cells of a picture get the selection
  color at half strength.
- `PictureCache` holds one bitmap for each picture of the frame that shows and of up to two that follow it.
  Each frame has at most 64 MB of pictures, so a terminal has at most 192 MB of bitmaps, at any zoom. The
  session's worker makes them in `Prepare`. Bitmaps are native memory: a hidden or closed tab frees them at
  once, and one that is ready too late is dropped.
- `PictureTarget` holds the picture the commands for pictures mean while a menu is open. The macOS menu bar holds
  none, because the system does not tell when it closes.
- `TerminalPicture` is the key of a bitmap. The numbers of the terminal start again after a reset.
- The control repaints for a new frame, a change of focus or look, and the text an
  input method composes. `RequestAnimationFrame` paces the frames.
- `PointerInput` gives the mouse to the program when it asked for it; Shift selects
  and scrolls.
- `TerminalPeer` gives a screen reader the visible text, with the word "Picture" once for each picture.

## Tests

Tests run on Avalonia's headless platform, with the real windows and
`MainController`, over the scripted host and emulator of the `qportico-app` tests.
They draw with Skia, so `PaintTests` compares pixels; that needs an installed
font.

`PictureWindowTests` and `PictureCommandTests` use the real terminal engine, the other tests a scripted one.

Tests of several classes take turns on the one UI thread. A test that changes what all windows share, such as
`MinimizedPicture` or the accent color, belongs to the collection `WholeProgram`, which runs alone.

Use `MouseClicks.Click` for several clicks in one place. Two `MouseDown` calls
are a double click only when they run within 500 ms, so a busy computer makes two
single clicks of them. `MouseClicks` needs the toolkit's private API, which the two
test projects with a window turn on.
