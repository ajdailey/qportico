# qportico-ui-avalonia

The Avalonia views: `QPorticoApplication`, `MainWindow`, `AboutDialog`,
`TextWindow` (the log, options and licenses), `WindowBusyCursor`, and
`AvaloniaUiDispatcher`, the only class that posts to the UI thread.

- A view implements a contract from `qportico-app`, takes its text from
  `Messages` and does not reference a controller.
- `Platform.MenuBar` places the menus: `WindowMenuBar` in the window on Windows
  and Linux, `MacMenuBar` in the macOS menu bar, with About in the application
  menu. `OsTraits.HasApplicationMenu` chooses the class once.
- `QPorticoApplication` takes a function that composes the main window, because
  a window can be created only after Avalonia has started.
- `src/icons/` holds the PNG files `tools/icons.sh` renders. `AboutDialog` shows
  the dark or light logo for the theme in use.

Tests run on Avalonia's headless platform, with the real windows and
`MainController`.
