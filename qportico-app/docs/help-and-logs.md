# Commands, Help and logs

The menu commands, background work, settings file and logs in
[qportico-app](../README.md).

## Commands and menus

`MenuTable` lists every menu once. `IMainView.CommandChosen` reports a choice,
and `MainController` runs it, passing the Help commands to `HelpController`.
`MenuTable.Menus(applicationMenu: true)` leaves out About and Exit, which macOS
has in its application menu.

| Command | Behavior |
|---|---|
| Theme | Applies at once and saves `ui.theme` on a worker |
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

## UI thread watchdog

`EventLoopWatchdog` posts a probe to the UI thread every 250 ms. A probe that has
not run after 100 ms logs a warning with the trail of UI operations, then the
whole delay once it runs.

- `UiActivity` keeps the trail: the operations in progress, outermost first, and
  the last 8 finished. An operation is a chosen command, or the work whose result
  is handled. .NET cannot read another thread's stack, so the trail stands in.
- `in the toolkit` means that no QPortico operation is in progress: the time goes
  to layout, painting or the system. A host under load reports such stalls too.
- The launcher starts it once the first window has opened, when debug logging is
  on at start (`-d debug`, `--log` or `log.file`). Help > Debug Log File does not start it later.

## Settings file

`SettingsStore` reads and writes `qportico.conf`: `key=value` lines with
`version=1`.

| Key | Values | Default |
|---|---|---|
| `ui.theme` | `system`, `light`, `dark` | `system` |
| `log.file` | `true`, `false` | `false` |

`Load` and `Update` handle a bad file as follows:

| Case | Result |
|---|---|
| Missing file | Defaults; the first change creates it |
| Unknown value | That key's default, with a warning |
| Unknown key | Kept at the next save |
| Unreadable file, a line without `=`, another version, or over 1 MiB | Defaults, with a warning; the next save first copies it to `qportico.conf.invalid` |
| Failed save | A warning and a notice; the change applies until exit |

`Update` applies changes one after another under a lock, so two concurrent
changes keep both.
