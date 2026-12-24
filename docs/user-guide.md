# QPortico User Guide

QPortico is a terminal and remote connection manager for Windows, macOS and
Linux. This version opens the main window; it does not open connections yet.

## Start QPortico

Start `qportico`, or `qportico.exe` on Windows.

| Option | Effect |
|---|---|
| `-h`, `--help` | Show the options and exit |
| `-v`, `--version` | Show the version and exit |
| `-d`, `--debug <level>` | Log to standard error at this level: `error`, `warn`, `info`, `debug` or `trace`, or `1` (info), `2` (debug) or `3` (trace). The default is `warn` |
| `-l`, `--log` | Write the debug log file for this run |
| `--settings <dir>` | Keep the settings in this folder |

## Change the theme

Select **View > Theme**, then **System**, **Light** or **Dark**. **System**
follows the light or dark mode of the operating system.

## Settings folder

To open the folder, select **Help > Open Settings Folder**. **Help > About
QPortico** also names it. QPortico uses the first of these that applies:

| Mode | When | Settings folder |
|---|---|---|
| Chosen | You start QPortico with `--settings <dir>` | `<dir>` |
| Portable | `portable.txt` is in the QPortico folder | The QPortico folder |
| Per user | Otherwise | Windows: `%APPDATA%\QPortico`. macOS: `~/Library/Application Support/QPortico`. Linux: `$XDG_CONFIG_HOME/qportico`, by default `~/.config/qportico` |

The folder holds:

| File or folder | Contents |
|---|---|
| `qportico.conf` | Settings, written the first time you change one |
| `qportico.conf.invalid` | A copy of a settings file QPortico could not read |
| `logs` | Debug log files and crash files |

## Logs and troubleshooting

### Show the log

Select **Help > Show Log**. When QPortico logs a warning or an error, the status
bar shows a **Warnings** link that opens the same window.

### Write a debug log file

1. Select **Help > Debug Log File**. The status bar names the file.
2. Reproduce the problem.
3. Select **Help > Debug Log File** again to stop.
4. Select **Help > Open Log Folder** to find `qportico.log`.

The setting stays on when you restart QPortico. To log one run only, start
QPortico with `--log`. When the file reaches 10 MiB, QPortico renames it to
`qportico.log.1` and starts a new one.

### Report an issue

For a security problem, follow [SECURITY.md](../SECURITY.md) instead: an issue is
public.

Select **Help > Report an Issue**. QPortico copies the version and system
details to the clipboard and opens the issue page in your browser. Paste the
details into the report. They include the path of your settings folder, which can
hold your account name.

If QPortico closes after an error, attach the newest `crash-` file from the log
folder.

### Check for updates

Select **Help > Check for Updates** to open the page of the latest release in
your browser. QPortico does not check for updates itself.

## macOS menus

On macOS the menus are in the system menu bar. **About QPortico** and **Quit** are
in the **QPortico** menu.
