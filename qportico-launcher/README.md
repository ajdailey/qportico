# qportico-launcher

The `qportico` program: `Program` parses the command line and returns the
exit status.

| Status | Meaning |
|---|---|
| 0 | Success, `--help` and `--version` included |
| 2 | A command line QPortico does not accept |
| 4 | The system asked the program to end and the window did not close within 3 s |

`Gui` creates the services, runs the window and closes the services.
`UiFailures` logs an exception that escapes an event on the UI thread and lets
the program go on, unless more than 10 come within 1 s. An error that ends the
program is written to a crash file in the log folder.

`ShutdownHook` handles SIGTERM, SIGINT and SIGHUP, and on Windows a closed
console and a shutdown. It closes the window as Exit does, so running saves
finish and the log closes; `Workers` waits at most 5 s for them. SIGKILL, a
Windows Task Manager end and a power loss run nothing, so a save replaces its
file as a whole. A signal before the window exists ends the program at once.

`--help`, `--version` and an error open no window and do not start Avalonia.

The tests also hold the [architecture rules](docs/architecture-rules.md), because
this module references every other one.
