# qportico-app

Controllers, view contracts, the command line and user-facing text. No Avalonia
reference.

| Namespace | Contents |
|---|---|
| `QPortico.App` | `AppServices`: the shared services |
| `Cli` | `CommandLine.Parse` and the actions it returns |
| `Command` | `CommandId`, `MenuTable`: the menus, and `Keymap`: the shortcuts, both for every platform |
| `Connection` | `Destination`: `[user@]host[:port]`; `HostRequest`: that and the saved host; `TargetBuilder`: how a host is reached; `SessionServices`; `HostTextLength` |
| `Config` | `Settings` and `SettingsStore`: `qportico.conf`. `SettingsLines` reads and writes its lines. A change runs on the settings just read, under the lock of `SharedFile` |
| `Hosts` | The saved hosts and the recent ones: [Saved hosts](#saved-hosts) |
| `Controller` | `MainController` and `HelpController`: the main window's commands; `SessionsController` and `SessionController`: the tabs; `SessionStrip`: the message in a tab; `PreferencesController`; `FontList`; `DriveCheck`; `BusyWork` |
| `Log` | `EventLoopWatchdog`, and `UiActivity`, the trail of UI operations it logs; `MaskedLog`, which hides the user names of hosts in paths |
| `Session` | `TerminalSession`: a terminal and its connection |
| `Theme` | `ColorSchemes`; `Contrast`: the contrast of two colors, and colors changed until a text can be read |
| `View` | `IMainView`, `ISessionView` and `IUiDispatcher`, implemented by `qportico-ui-avalonia` |
| `I18n` | `Messages.resx`, with one `UiText` constant per entry |
| `About` | Program name and version; the About dialog's content |

Commands, background work, the settings file and logs are in
[docs/help-and-logs.md](docs/help-and-logs.md).

## Sessions

`TerminalSession` is a worker that alone calls the emulator. Keys, text, sizes and
commands reach it as messages from any thread.

- A session logs through its `MaskedLog` alone. The texts of exceptions can have a user name in a path.
- Before the command line, the Connect dialog or a jump host is read as a `Destination`, its text goes to
  `AppServices.Names`, which hides `name:password` in every line of the log.
- `SshAttempt` is one connection: a worker logs in and reads, another writes. A host
  that does not read holds up neither output nor keys.
- Output that waits is bounded; then the reader stops. Input is never dropped. The terminal's own answers to the program
  are, when too many wait.
- `ITerminalEmulator.Write` can return before the end of its bytes. The session then takes
  its messages and passes the rest with the next piece.
- `EmulatorReports` receives the emulator's events. A program's request to copy text or to
  start a file transfer has no effect.
- `SessionFrames` prepares the pictures of a frame before it publishes the frame, so the UI thread only draws. A session
  whose tab is hidden holds no pictures.
- `HiddenOutputWatch` tells when one control string, such as a picture, hides the output.
  `SessionController` shows a message with **Show Output**, which ends the string. It never ends by itself.
- `PictureExport` runs **Copy Picture** and **Save Picture As...** on a worker. A failure or a cancel keeps the old file.
- An emulator that throws ends the session for good.
- The end of an attempt closes the shell, then the connection. A message from an
  earlier attempt is dropped.

`SessionController` shows the states and questions in the tab. Text from the host
goes through `HostText.Clean` of `qportico-core`, cut at a `HostTextLength`. The text
of a failure comes from `Messages.resx`, never from the exception's message.

`QuestionDesk` shows one question at a time, the user's own before one of `AllowAgentUseAsync`.

`SessionBanners` cleans the banners of a login and names the host of each once there is a jump host. Banners never reach
the emulator: the view shows them outside the terminal, where a program cannot draw.

`SessionTexts` adds to the questions and messages what a host could otherwise hide:

- A question with fields of the host has a line beside them that says who asks, and that a
  host never needs the passphrase of a key.
- The result of the login names key files that other accounts can read, a known-hosts file that a trusted key could not be
  added to, the authority that vouched for a changed key, and a line without effect that can be meant to revoke a key.
  It stays until the user dismisses it or a new attempt starts.
- A question that asks for a secret says first that a certificate replaced the host's known key.
- A question of a jump host names that host, with a first line that says what it is.
- The question for a passphrase names the other hosts that the same key logs in to.
- A connection with a classical key exchange or weak algorithms has a line in the message, each jump host one of its own.

## How a host is reached

`TargetBuilder.BuildAsync(request, cancel)` turns what the user typed and the saved host into a `HostPlan`: the `SshTarget` with its
jump hosts, the tunnels, and the lines of the configuration files without an effect. It reads files, so `SshAttempt`
calls it on its worker.

- For each setting the first source that states it wins: the typed destination, the saved host, its group,
  `~/.ssh/config`, the computer's file, the defaults. A list counts whole. `HostResolver` decides for user and port, and
  says which source it was. Every place that shows such a value asks it too. `Destination.User` and `Port` are null when nobody typed them; do not fill them in.
- Each jump host is built from its own block. It gets nothing of the destination's block.
- `PlanException` means that nothing was connected: a file is damaged or refuses the host, or a `ProxyCommand` cannot
  run. Never go on without the setting.
- No setting of a file may turn on agent forwarding, Kerberos, weak algorithms or a lesser check of the host's key.
- `CommandRoute` turns a `ProxyCommand` into an `SshProgram`, and starts nothing. The program starts in the home folder,
  with the environment of QPortico.
- `HostPlan.Doubt` is set when a line without an effect could have changed the route. `RouteQuestion` then comes before
  any connection and before a `ProgramQuestion`. `AllowedRoutes` answers it for lines that the user accepted, by the
  SHA-256 hash of their places and of every file that was read.
- `ProgramQuestion` comes before the first start. `AllowedCommands` answers it for a line that the user allowed for good.
  It compares the SHA-256 hash of the line as written and the path of its program, for every host.
- Only `ProgramQuestion` shows the line and the arguments, whole and through `HostText.Reveal`. They can hold a password: keep
  them out of the log, titles and messages. `CommandTexts` puts the program's errors in quotation marks.
- `SettingsStore` takes neither kind of hash from a file that another account can write.
- `ISessionListener.Resolved` has the real host, before any question.
- `ConfigNotices` shows each note once in a session, and one of the computer's file once for each content of the file.
  `SeenHashes` in the settings remembers those. A note counts once its message has shown in the selected tab, or the user
  has answered the question about it.
- `SessionTunnels` opens the tunnels after the login, beside the shell. One that fails gives a warning.
- `TunnelResult.IsForOthers`, the warning that other computers can use a tunnel, follows the addresses it listens at, not
  the text in the file.

## Saved hosts

| Class | Contents |
|---|---|
| `HostList` | The hosts and groups. It never changes; `With` and `Without` return another list |
| `HostStore` | `hosts.json`, through `SharedFile` and under the lock of the settings |
| `RecentStore` | `recent.json`: the hosts of the last 20 logins |
| `HostRules` | The limits, and which names are refused |
| `HostRows`, `HostSearch` | The rows of the panel |

- `HostStore.UpdateAsync(change)` runs `change` on the list that the file has at that moment. Find the host by its id in
  there: another program can have changed or deleted it.
- A file that is damaged as a whole, or that a newer version wrote, is never written over. `StartNewAsync` renames a damaged one
  first.
- `HostFile.Writers` tells whether another account can write the file. Its hosts are used all the same: a connection still
  checks the key of the host. `null` means that the system does not say, and counts as a yes.
- `HostFile.Finding` outlives the cause: a file that is safe now can have a changed address. Only `HostStore.Check` ends it. Each
  other content or other rights of a file that others can write is a new finding. It is kept in memory only.
- Each host and group is read by itself. A damaged one has `Flaws`, does not connect, and goes back into the file as it was
  (`Entry`) until the user saves it.
- `HostList.FlawsOf` adds the flaws of the group: a host whose group is missing could lose a setting of it, so it does not
  connect.
- A key that this version does not know is kept in its object.
- `HostsJson` and `HostEntry` read `JsonDocument` and write `Utf8JsonWriter`. `JsonSerializer` is forbidden: a native build has no
  type descriptions for it.
- `HostsController` fills the panel, and `HostChoices` runs its menu. `HostEditController` checks and saves the edit window. It compares the
  entry of the file with the one the window showed first, and asks before it replaces another change.
- `ConnectController` reads the Connect dialog and the host of the command line. A name of the list goes before an address.
  It saves what was typed, before the session opens, and never what the configuration file adds.
- The edit window leaves the name field empty for a name of the form `user:password@host` that an editor put into the file, and
  no text shows it.
- `HostReader` reads the files again when the window becomes active, on a worker. `LatestRead` drops a result when
  something else was asked for meanwhile.
- The lines below the fields come from `HostResolver`, as the connection does. A test compares the two.
- The log gets the place of a damaged entry and the names of its fields, never a name, a user or a value.
- The model has no place for a password. A user name with a colon and a name of the form `user:password@host` are refused,
  because they can hold one.

## Shortcuts and access keys

- `Keymap` is the only place that names a key of a shortcut. `KeymapTests` fails for
  a stroke bound twice, and for Ctrl with a letter or the comma outside macOS, which belongs to
  the program in the terminal.
- `_` in a menu, button or label text marks its access key. `MenuTableTests` fails
  for a missing or repeated one.
- Text from a host or the user in such a label goes through `Mnemonics.Literal`.

## Rules

- Controllers hold state and decide; views render and raise events.
- Every text a user sees is an entry in `Messages.resx`. `MessagesTests` fails
  when an entry and the `UiText` constants differ.
- English is the shipped language. A translation is a `Messages.<culture>.resx`
  file beside it, chosen by the user's interface language; a missing entry falls
  back to English.
- `IUiDispatcher.Post` is the only route onto the UI thread. It names each task for
  the watchdog. Background work must not wait for a posted task.
