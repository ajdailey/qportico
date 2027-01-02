# qportico-launcher

The `qportico` program: `Program` parses the command line and returns the
exit status.

| Status | Meaning |
|---|---|
| 0 | Success, `--help` and `--version` included |
| 2 | A command line QPortico does not accept |
| 3 | The account has no home folder, or its path is not a full one. The message goes to standard error, then to a window where one can open. On Linux also: the X display is missing or does not answer; the message goes to standard error |
| 4 | The system asked the program to end and the window did not close within 3 s |

`Gui` creates the services, the SSH and terminal modules included, runs the window
and closes the services. A saved host or a destination on the command line opens once the window
shows. `Program` makes the one `SecretNames` list for the command line and the log.
Before the toolkit starts, `Gui` keeps the memory out of dumps and refuses message buses on another computer.
`UiFailures` logs an exception that escapes an event on the UI thread and lets
the program go on, unless more than 10 come within 1 s. `UnhandledErrors` writes
an error that ends the program to a crash file in the log folder. Both have type, number and place of the exception, but
not its message. A missing display writes no crash file; the debug log has the toolkit's error.

`ShutdownHook` handles SIGTERM, SIGINT and SIGHUP, and on Windows a closed
console and a shutdown. It closes the window without the question Exit asks while
a session is open, so running saves finish and the log closes; `Workers` waits at most 5 s for them. SIGKILL, a
Windows Task Manager end and a power loss run nothing, so a save replaces its
file as a whole. A signal before the window exists ends the program at once.

`--help`, `--version` and an error open no window and do not start Avalonia.

## Tests

This module references every other one, so its tests also hold:

- The [architecture rules](docs/architecture-rules.md) and the list of background tasks.
- `Acceptance/RealSessionTests`: the window with the SSH and terminal modules the
  program ships, logged in to the system's `sshd` on loopback. `RealWindow` gives
  both sides temporary home folders and generated keys. The tests use the keyboard,
  the mouse and the screen, so they run unchanged against another implementation of
  a module. They skip without `sshd` and on Windows, where it runs only as a
  service.

`RealWindow.LineAsync` waits for the echo of a line before it presses Enter. Without
that, `PromptAsync` can take the old prompt for the new one.
