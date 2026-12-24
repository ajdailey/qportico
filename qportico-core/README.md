# qportico-core

Types with no user interface and no Avalonia reference.

| Namespace | Contents |
|---|---|
| `Util.Os` | `OsTraits`: the values that differ by operating system, one class per system. `OsTraits.Current` is the only reader of the running system's identity |
| `Config` | `SettingsLocation`: which folder holds the settings |
| `Concurrency` | `Workers`: starts, cancels and awaits every background task |
| `Logging` | `LogHub` (the logger factory), `RecentLog`, `LogFile`, `CrashLog` |
| `IO` | `AtomicFile`: replaces a file as a whole, for this account only |
| `Security` | `KeyExchangeAlgorithms`: whether a negotiated SSH key exchange is hybrid post-quantum |

## Settings folder

`SettingsLocation.Resolve` returns the first that applies:

1. The `--settings` folder.
2. The installation folder, when it holds `portable.txt`.
3. The user's folder: `%APPDATA%\QPortico` on Windows,
   `~/Library/Application Support/QPortico` on macOS, and
   `$XDG_CONFIG_HOME/qportico` or `~/.config/qportico` on Linux.

It creates nothing.

## Logs

`LogHub` formats each record once: time, level, thread id, category, message,
then the exception. Control characters in a message become `_`, so remote text
cannot imitate a log line.

| Destination | Levels |
|---|---|
| Standard error | `--debug`, WARN by default |
| `RecentLog`, the last 500 records, cut at 2,000 characters | INFO, or `--debug` when finer |
| `LogFile`, while open | DEBUG, or `--debug` when finer |

- `LogFile` writes `qportico.log`. A second process that finds it in use writes
  `qportico-<pid>.log`; opening the log deletes such files after 7 unused days.
- A file past 10 MiB moves to `<name>.1`. When Windows refuses the move because
  another program reads the file, `LogFile` keeps appending and tries again after
  another 10 MiB. A failed write closes the file.
- `CrashLog` writes the error that ends the program to
  `crash-<UTC time>-<pid>.log` and keeps the newest 10.
- Never log a password, key or token.

## Key exchange classification

`KeyExchangeAlgorithms.Classify` returns `Classical` for a name it does not
know, so a new or misspelled algorithm warns instead of claiming post-quantum
protection.
