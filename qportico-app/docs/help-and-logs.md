# Commands, Help and logs

The menu commands, background work, settings file and logs in
[qportico-app](../README.md).

## Commands and menus

`MenuTable` lists every menu once. `IMainView.CommandChosen` reports a choice,
and `MainController` runs it, passing the commands of the tabs to
`SessionsController` and the Help commands to `HelpController`.
`MenuTable.Menus(applicationMenu: true)` leaves out About and Exit, which macOS
has in its application menu.

| Command | Behavior |
|---|---|
| Theme | Applies at once and saves `ui.theme` on a worker |
| View Colors | Changes every terminal and saves `view.colors` on a worker |
| Zoom In, Zoom Out, Reset Zoom | Changes every terminal by a point and saves `font.zoom` on a worker |
| Host Banner | Hides or shows the banner of the selected session. Enabled when the host sent one |
| Exit | Closes the window; asks first while a session is open. `ShutdownHook` calls `IMainView.CloseNow`, which does not ask |
| Show Log | Shows `RecentLog` and clears the warning marker |
| Debug Log File | Opens or closes `LogFile` on a worker and saves `log.file`. The mark shows whether the file is open, so it stays clear after a failure |
| Open Log Folder, Open Settings Folder | Creates the folder on a worker, then opens it |
| Report an Issue | Copies `AboutInfo.Details` and opens the issue page |
| Check for Updates | Opens the release page. QPortico makes no connection itself |
| About | Reads `LICENSE` and `NOTICE` on a worker, then shows `AboutInfo` |

A result that arrives after the window has closed is dropped.

## Background work

- `Workers` (`qportico-core`) starts every background task, logs its failure and
  cancels all of them at exit, waiting at most 5 s.
- `BusyWork` is for work the user waits for. It raises the window's
  `BusyCounter`, runs the work, handles the result on the UI thread and lowers the
  counter, also when the work or the handler throws. The busy cursor shows while
  the counter is above 0.
- Upkeep the user does not wait for, such as saving the theme, uses
  `Workers.TryStart` and shows no busy cursor.
- `BusyCoverageTests` in the launcher's tests lists every place that starts a task
  and what the user sees meanwhile.
- `UiTasks` (`qportico-ui-avalonia`) starts the toolkit's tasks that belong to the UI
  thread, such as the clipboard's. It logs the type and place of a failure, without its message, and calls back; a
  notice tells the user when Copy fails.

## Log lines for pictures

| Line | Level | When |
|---|---|---|
| `Cannot copy or save a picture` | WARN | The system refused the file |
| `Copying or saving a picture failed` | ERROR | Any other failure, such as a lack of memory |

Each has the type, number and place of the exception, but not its message, which can hold the path the user chose.

Both can follow **Copy Picture** and **Save Picture As...**. A failure of the clipboard or the save dialog is a line
of `UiTasks`.

## UI thread watchdog

`EventLoopWatchdog` posts a probe to the UI thread every 250 ms. A probe that has
not run after 100 ms logs a warning with the trail of UI operations, then the
whole delay once it runs.

- `UiActivity` keeps the trail: the operations in progress, outermost first, and
  the last 8 names finished. An operation is a chosen command, a posted task, a
  frame callback, a paint of the terminal, or a call of the clipboard. .NET cannot read another thread's stack, so the trail stands in.
- `in the toolkit` means that no QPortico operation is in progress: the time goes
  to layout, painting or the system. A host under load reports such stalls too.
- The launcher starts it once the first window has opened, when debug logging is
  on at start (`-d debug`, `--log` or `log.file`). Help > Debug Log File does not start it later.

## Settings file

`SettingsStore` reads and writes `qportico.conf`: `key=value` lines with
`version=1`, which `SettingsLines` parses.

| Key | Values | Default |
|---|---|---|
| `ui.theme` | `system`, `light`, `dark` | `system` |
| `view.colors` | `follow` or the id of a scheme in `ColorSchemes` | `follow` |
| `view.pictures` | `true`, `false`: show pictures that programs send. **View > Pictures** changes it, for open sessions too. Without it programs do not learn the size of a cell | `true` |
| `keys.option.alt` | `true`, `false`: on macOS, the left Option key works as Alt in terminals. **View > Use Left Option as Alt** changes it, for open sessions too. Other systems ignore it | `false` |
| `config.seen` | The notes about the computer's SSH configuration that were shown, as hashes; delete the line to see them again | Empty |
| `config.allowed` | The lines of the SSH configuration without which QPortico connects and does not ask, as SHA-256 hashes. Not read from a file that another account can write; delete the line to be asked again | Empty |
| `commands.allowed` | The `ProxyCommand` lines that start without a question, as SHA-256 hashes. Not read from a file that another account can write; delete the line to be asked again | Empty |
| `font.family` | A fixed-width font, at most 128 characters; empty for the platform's | Empty |
| `font.size` | 4 to 72 points; 0 for the platform's | `0` |
| `font.zoom` | 4 to 72 points, set by the zoom commands in place of `font.size`; 0 for none | `0` |
| `hosts.panel` | `true`, `false`: show the panel with the hosts | `true` |
| `hosts.width` | 180 to 480: its width | `260` |
| `hosts.closed` | The closed groups: ids, and `:favorites`, `:none`, `:config` or `:recent` | Empty |
| `hosts.recent` | `true`, `false`: remember the hosts of the last logins | `true` |
| `log.file` | `true`, `false` | `false` |
| `taskbar.icon-only` | `true`, `false`: on Windows, the previews of the taskbar show the icon in place of the window. Other systems ignore it | `false` |
| `tunnel.connections` | 8 to 1024: the most connections of a tunnel at a time | `256` |
| `tunnel.socks.seconds` | 5 to 300: the time a SOCKS client has for its request | `30` |

`PreferencesController` changes these keys through the Preferences dialog, except `config.*`, `commands.allowed`, the other `hosts.*` and
`font.zoom`, which it clears for a new size. It applies only what the user changed in the dialog. An edit of the file
counts at the next start.

`Load` and `UpdateAsync` handle a bad file as follows:

| Case | Result |
|---|---|
| Missing file | Defaults; the first change creates it |
| Unknown value, or a number out of its bounds | That key's default, with a warning |
| Unknown key | Kept at the next save |
| Unreadable file, a line without `=`, another version, or over 1 MiB | Defaults, with a warning; the next save first renames it to `qportico.conf.<time>.invalid`. A higher version also gives a notice |
| Damaged while QPortico runs | The next save renames it too, and keeps the settings of the run without the approvals and `config.seen` |
| Failed save, also when the lock is not free within 2 s | A warning and a notice; the change applies until exit, and the next save repeats it |

A `font.family` that is proportional or not installed gives a notice and a warning at
the start. The terminal then uses the platform's font, and the setting stays. Where a
view takes the name of a font, it takes only one that `FontSettings.IsFamily` and `IMainView.IsFixedWidth` accept: a line
end in a name would add a setting to the file. `FontList` measures the installed fonts for the dialog on a worker and
keeps the result until the exit.

`DriveCheck` asks once at the start whether the drives of the settings folder and
`~/.ssh` store access rights, by `OsTraits.StoresAccess`. If not, it shows one notice
and logs one warning.

`SettingsSaver` saves a change of the view on a worker, in order, and combines
the changes that wait. An unexpected exception is logged and shown like a failed
save, and later changes are still saved.

Several programs can have the same settings folder. `UpdateAsync` takes `settings.lock`, reads the file again and runs the
change on what it read, never on `Current`: a line that another program or the user removed would come back otherwise, an
approval among them. A change must set only what the user changed.
