# Architecture rules

`ArchitectureTests` checks the shipped assemblies. Do not delete or loosen a
rule to pass a build.

| Rule | Why |
|---|---|
| `qportico-core` and `qportico-app` reference no Avalonia assembly | Models and controllers are tested without a toolkit, and the view stays replaceable |
| `qportico-core` depends on no other module | Layering |
| `qportico-app` does not depend on the view or the launcher | Layering |
| The view does not depend on `QPortico.App.Controller` | A view raises events; the launcher connects the controller |
| `OperatingSystem` and `RuntimeInformation` only in `QPortico.Core.Util.Os` | Platform differences go through a class chosen once |
| Native calls (P/Invoke) only in `QPortico.Core.Util.Os` and namespaces ending in `.Platform` | A native call sits behind an interface with one class per platform, chosen once |
| `Task.Run`, `StartNew`, threads, the thread pool and timers only in `Workers` | A task outside `Workers` is not canceled at exit and its failure is lost |
| No `Wait`, `Result`, `GetResult` or `Thread.Sleep`, except in `Gui` after the UI loop has ended and in the held-file retry of `WindowsTraits` | A blocked UI thread freezes every window. The bodies of `async` methods are not checked |
| Files are moved, replaced and deleted only through `OsTraits.MoveFile` and `DeleteFile` | On Windows a file another program holds open fails all three, so the seam tries again |
| Avalonia's `Dispatcher` only in `AvaloniaUiDispatcher` | One route onto the UI thread |
