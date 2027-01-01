# Architecture rules

`ArchitectureTests`, `CallRules`, `SecretRules`, `TerminalRules` and `WindowIconRules` check the shipped
assemblies. Do not delete or loosen a rule to pass a build.

| Rule | Why |
|---|---|
| `qportico-core` and `qportico-app` reference no Avalonia assembly | Models and controllers are tested without a toolkit, and the view stays replaceable |
| `qportico-core` depends on no other module | Layering |
| `qportico-app` does not depend on the view or the launcher | Layering |
| The view does not depend on `QPortico.App.Controller` | A view raises events; the launcher connects the controller |
| `QPortico.App.Session` does not depend on `QPortico.App.Controller` | A session runs without the main window's controllers. `AppServices`, which both use, is in `QPortico.App` |
| `QPortico.App.Hosts` depends on neither `QPortico.App.Controller` nor `QPortico.App.View`, and no member of its types is named after a password, passphrase, secret or token | The list of hosts is tested without a window, and its files are plain text |
| `QPortico.Ui.Secrets` depends on no other QPortico namespace than `QPortico.Core.Security` and `QPortico.Core.Util.Os` | Another program can take the control for passwords as it is |
| No `PasswordChar` or `RevealPassword` on a `TextBox`, in code or a view file | A text box keeps its text in strings, which cannot be cleared. Use `SecretField` |
| No method reads a string of an Avalonia control and makes a `SecretText`, except `AnswerField.Open` for an answer that is no secret. A string handed to another method first is not found | The string stays in memory. Use `SecretField` |
| No method reads the characters of a `SecretText` or `SecretBuffer` and makes a string, except `HttpProxy.Write`, whose strings have no password. Characters handed to another method first are not found | A string cannot be cleared |
| Each UI loop runs after `OsTraits.RefuseRemoteBuses` in the same method, and `Gui` reads the environment for the user's programs before that | The toolkit connects to every bus that the environment names, also for the window of a start that failed. The user's programs keep theirs |
| Each UI loop runs after `SecureKeyboard.Start`, inside a `finally` that ends it, and nothing ends it before the loop | Without the start, other programs on macOS can read typed passwords; without the end, the switch can stay on |
| Each window has a class of its own, which or whose base sets `qportico.ico` as its icon, in the view file or in code | Without it, Windows and Linux show the icon of the toolkit or none |
| Only the launcher references `qportico-ssh` and `qportico-terminal` | The app and the views use the interfaces in `QPortico.Core.Ssh` and `QPortico.Core.Terminal`, so a part can be replaced and tested alone |
| `qportico-ssh` and `qportico-terminal` reference no other module than `qportico-core` | One part does not depend on another |
| Only `qportico-ssh` references BouncyCastle, and none of its types is in a public signature | A library can be replaced without a change outside its module |
| `qportico-terminal` uses only .NET and `qportico-core` (`TerminalRules`) | It parses untrusted output, and each byte goes through code that we test |
| `OperatingSystem` and `RuntimeInformation` only in `QPortico.Core.Util.Os` | Platform differences go through a class chosen once |
| Native calls (P/Invoke) only in `QPortico.Core.Util.Os` and namespaces ending in `.Platform` | A native call sits behind an interface with one class per platform, chosen once |
| `Task.Run`, `StartNew`, a task made with `new`, `Parallel`, `AsParallel`, threads, the thread pool and timers, `PeriodicTimer` included, only in `Workers` | A task outside `Workers` is not canceled at exit and its failure is lost |
| No `Wait`, `Result` or `GetResult` on a task or value task, `Process.WaitForExit`, `Thread.Sleep` or `Join`, and no blocking wait for a semaphore, wait handle, event, countdown, barrier, monitor or reader-writer lock, no `lock` on an object other than a `Lock`, and no `SpinWait`, except in `Gui` after the UI loop has ended and in the held-file retry of `WindowsTraits` | A blocked UI thread freezes every window |
| Pixels of a picture are copied only by `PictureBitmap` and `PngWriter`. Only `PictureCache` and `PictureClipboard` make a bitmap of one, and only `SessionFrames` prepares the pictures of a frame | A bitmap made elsewhere could hold up the UI thread or stay in memory |
| Only `PictureExport` calls the clipboard and the save dialog for pictures, and only a command starts it | A program's output cannot copy or save |
| Only `Desktop`, `PictureClipboard`, `SecretField`, `SecretMouse` and `AnswerField` use the clipboard of the toolkit, and nothing starts to drag | Each use is reviewed: a program's output can neither read nor change the clipboard, and a secret is never copied |
| No use of `Tmds.DBus`, and no address of a bus on another computer in the code | The library opens its own sockets. The toolkit uses it behind `OsTraits.RefuseRemoteBuses` |
| No `XmlUrlResolver`, `XDocument.Load`, `XmlDocument.Load` or `XslCompiledTransform.Load`, and `NamedPipeClientStream` only in `WindowsAgent` | They can reach another computer without a socket of ours |
| Only `Desktop` uses the launcher of the toolkit, and no `HyperlinkButton` has a `NavigateUri`, in code or a view file | One place decides which pages and folders open |
| `async void` only in event handlers | Its failure reaches no caller |
| The `Main` of each program calls `UnhandledErrors.Register` | Otherwise the system reports an error that nothing catches, with its message and the memory |
| `Window.ShowDialog` is called only in `Modal.Open`, which takes away the Minimize button | A minimized dialog leaves its owner blocked with nothing that says why |
| Files are moved, replaced and deleted only through `OsTraits.MoveFile` and `DeleteFile` | On Windows a file another program holds open fails all three, so the seam tries again |
| No `FileStream.Name` | On Windows it is `[Unknown]` for some streams. Keep the path that was opened |
| Avalonia's `Dispatcher` only in `AvaloniaUiDispatcher` | One route onto the UI thread |

`SecurityRules` checks what shipped code may call. Samples that break each rule
prove that it finds them.

| Rule | Why |
|---|---|
| Files are opened only by the types the rule lists, also by the name that `XmlReader`, `Bitmap`, `DataSet`, a certificate or a file of the toolkit takes; a new one is added after a review | Every place that takes a path is known |
| Nothing is created with default permissions: no `File.WriteAllText`, `File.Create`, `File.Copy` or the like. Files come from `OsTraits.OpenOwnerOnly`, or `CreateWithFolderAccess` for what the user saves, and folders from `OsTraits`; only those classes give a path to a `FileStream` or `StreamWriter` | Settings, logs and keys belong to one account from the start |
| Only `PictureExport` writes a file through `AtomicFile.WriteWithFolderAccess`, and only that calls `OsTraits.CreateWithFolderAccess` | A file of the program with the access of its folder could show settings or logs to other accounts |
| Only `SharedFile` calls `AtomicFile.Write` | Several running programs can share the settings folder. A write past the lock undoes the change of another one |
| No `JsonSerializer` and no `JsonNode` | One damaged entry would fail the whole file, and a message of the serializer quotes the file |
| Processes start only in `QPortico.Core.Util.Os` and namespaces ending in `.Platform`, never with a command string or `UseShellExecute` | A shell would run text as a command |
| No own check of a TLS certificate: no callback, no trust of our own, no flag that ignores a fault, nothing added to a store. Nothing sets `TlsClient.Policy` | The system's check stays in force |
| MD5 only in `LegacyPemKey` and `OlderDerivation`, whose key files prescribe it, and in `HttpDigest` for proxies that have nothing better | It is broken, so a new use is a decision of the user |
| `SslStream`, its options and `X509ChainPolicy` only in `Client.Crypto.TlsClient` | One class sets the versions and forbids downloads |
| `Marshal`, `NativeLibrary`, `Unsafe`, vector loads and stores without a bounds check, and other native memory only in `QPortico.Core.Util.Os` and namespaces ending in `.Platform` | Lengths are checked in one place |
| `Memory.Pin`, `MemoryHandle`, `MemoryManager`, typed GC handles and `fixed` only there too (`PinRules`) | A pin that is not released, or a pointer past its end, breaks memory without an error |
| `SecretNames` is created only in `Program` and `UserNameMask` | A second list would leave a `name:password` in the log |
| No code loaded, created or called by name | A name from data could choose it, and a native build cannot run it |

`SshClientRules` checks `qportico-ssh` and the parts of its client, `QPortico.Ssh.Client`:

| Rule | Why |
|---|---|
| `qportico-ssh` uses only .NET with `Microsoft.Extensions.Logging`, BouncyCastle and `QPortico.Core`. `SshClientRuleSamples` breaks this, in `async` methods too | The client is ours. Another library is a decision of the user |
| BouncyCastle only in `Crypto` and `Keys`, `System.Security.Cryptography` only there and in `HostKeys` | A review of the cryptography knows where to look |
| `Wire` uses no other part, and `Crypto` only `Wire` | Both can be tested alone |
| `Transport` uses only `Wire` and `Crypto` | It can be tested without a login |
| `Client.Proxy` uses only `Wire` and `Crypto` of the client, and neither a socket nor `ISshQuestions` | It is one request over a stream; the login connects and asks |
| `System.Net.Sockets` in `Transport` only in `Dialer` | The connection can also be a proxy's, a program's or another host's stream |
| `Tunnels` uses only `IClientLog` and `ShownText` of the client | They join two streams, and can be tested alone |
| No `System.Net.Sockets` in `Channels` | A channel is the host's side of a tunnel |
| No `Channels` and no `System.Net.Sockets` in `Forwarding` | It decides on bytes, and can be tested alone |
| `IAgentEndpoint.OpenAsync` is called only in `Agent`, and `AgentClient` used only there, in `Login` and by `Forwarding.ForwardedKeys` | A stream to the agent could otherwise be joined to a channel of the host, past every question |
| Names of weak algorithms only in `Transport.Offers` and `Crypto`, also as a part of a text | One list decides who is offered them |
| Pipes, Unix sockets and system-specific code only in `Agent.Platform` | One class per platform, chosen once |
| `NegotiateAuthentication` only in `Kerberos.SystemKerberos`, which names neither `Negotiate` nor `NTLM` | Another mechanism would send an answer made from the user's password |
| No `SequenceEqual`, `SequenceCompareTo` or `StartsWith` in `Crypto` | A comparison that stops early tells how much of a tag is right |
| No `System.Random` | It can be predicted |
| Only `Vectors.Shuffle` calls `Vector128.Shuffle` on bytes, in all modules (`VectorRules`) | A native build for x86-64 makes a loop of that call. Argon2 then takes longer than without vectors, and every result stays right |

## Clearing secrets

`ClearingRules` checks how secrets are cleared. `ClearingRuleSamples` breaks each rule, in `async` methods too.

| Rule | Why |
|---|---|
| No `Array.Clear` and no `Span.Clear` in `qportico-ssh` and `QPortico.Core.Security`, also not for a start value. Use `CryptographicOperations.ZeroMemory`, or `Secret.Clear` in the parts of the client that may not use cryptography | The compiler can remove a call whose result nothing reads |
| No `ArrayPool`, no `MemoryPool` and no `SecureString` in any module | A pool hands out memory with what was in it. A `SecureString` is not encrypted outside Windows |
| No Argon2 of BouncyCastle in any module; the tests compare with it | It leaves its first hash in memory, which opens a key file without the passphrase, and it has no cancel |
| In our Argon2 only `SecretWords` makes or keeps an array of numbers (`KeyCopyRules`) | Another array is neither pinned nor cleared, and the tests on clearing do not see it |
| Memory on the stack in `QPortico.Ssh.Client` only in the listed methods; a new one is added after a review | A secret there has to be written inside the `try` whose `finally` clears it |

The rules do not see:

- a secret that nothing clears. CA2000 finds a `Secret` that is not disposed; nothing finds an array;
- a clearing that an exception skips, except through the review of the stack memory;
- `Fill` with zero, a loop that writes zeros, and an assignment of `default`;
- a smaller buffer that is replaced before it is cleared, and a collection of bytes;
- copies that .NET, BouncyCastle or the system's library make. The memory tests of `qportico-ssh` look for those.

## Rules on calls

`CallRules` reads the calls and the uses of fields in the compiled code, `async` bodies, iterators and
lambdas included. In an `async` body it skips the one `GetResult` that belongs to
each `await`.

`CallRuleSamples` breaks each rule on purpose. A test fails when a rule misses one
of them, so add a sample with each new forbidden call.

## Busy cursor

`BusyCoverageTests` lists every place that starts a background task and what the
user sees meanwhile: the busy cursor, a display of its own, or nothing for upkeep.
A place that is not listed, and one that does not make the call that shows its
activity, fail the test.
