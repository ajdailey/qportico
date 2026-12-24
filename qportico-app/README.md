# qportico-app

Controllers, view contracts, the command line and user-facing text. No Avalonia
reference.

| Namespace | Contents |
|---|---|
| `Cli` | `CommandLine.Parse` and the actions it returns |
| `Command` | `CommandId` and `MenuTable`: the menus, for every platform |
| `Config` | `Settings` and `SettingsStore`: `qportico.conf` |
| `Controller` | `MainController` and `HelpController`: the main window's commands; `BusyWork` |
| `Log` | `EventLoopWatchdog`, and `UiActivity`, the trail of UI operations it logs |
| `View` | `IMainView` and `IUiDispatcher`, implemented by `qportico-ui-avalonia` |
| `I18n` | `Messages.resx`, with one `UiText` constant per entry |
| `About` | Program name and version; the About dialog's content |

Commands, background work, the settings file and logs are in
[docs/help-and-logs.md](docs/help-and-logs.md).

- Controllers hold state and decide; views render and raise events.
- Every text a user sees is an entry in `Messages.resx`. `MessagesTests` fails
  when an entry and the `UiText` constants differ.
- English is the shipped language. A translation is a `Messages.<culture>.resx`
  file beside it, chosen by the user's interface language; a missing entry falls
  back to English.
- `IUiDispatcher.Post` is the only route onto the UI thread. Background work
  must not wait for a posted task.
