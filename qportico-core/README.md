# qportico-core

Types with no user interface and no Avalonia reference.

| Namespace | Contents |
|---|---|
| `Util.Os` | `OsTraits`: what differs by operating system, one class per system: settings folder, cursor, modifier key, fonts, input method, secure keyboard entry, SSH agent, file sharing, owner-only files and folders, regular files and who can read them. `LocalBus`: which addresses of a message bus are on this computer. `OsTraits.Current` is the only reader of the running system's identity |
| `Util` | `HostText`: makes text from a host safe outside the terminal |
| `Config` | `SettingsLocation`: which folder holds the settings |
| `Concurrency` | `Workers`: starts, cancels and awaits every background task, and logs a failure without its message |
| `Logging` | `LogHub` (the logger factory), `RecentLog`, `LogFile`, `SecretNames`, `UnhandledErrors` and its `CrashLog`. `FailureText`: an exception without its message, for code that handles texts of a host or of the user |
| `IO` | `AtomicFile`: replaces a file as a whole; `Write` for the program's files, `WriteWithFolderAccess` for what the user saves. `PngWriter`: writes a picture as a PNG file, row by row, without metadata. `SafePath`, `ConfiguredPath`: see [Paths](#paths). `SteadyFile`: see [Files that others write](#files-that-others-write). `SharedFile`: see [Files that several copies change](#files-that-several-copies-change) |
| `Ssh` | `ISshConnector` and what it returns, `ISshQuestions`, `SshException`; implemented by `qportico-ssh`. `HostPattern`, `HostName`: patterns of host names, and which texts are names |
| `Ssh.Config` | `HostConfig`: what `~/.ssh/config` says about a host; `ConfigNames`: the names its `Host` lines have; see [OpenSSH configuration files](#openssh-configuration-files) |
| `Terminal` | `ITerminalEmulator`, `TerminalFrame` and the channel of a shell; implemented by `qportico-terminal` |
| `Security` | `KeyExchangeAlgorithms`: whether a negotiated SSH key exchange is hybrid post-quantum. `SecretText`: a password or answer whose characters are cleared. `SecretBytes`: the same for the content of a file |

## Settings folder

`SettingsLocation.Resolve` returns the first that applies, and creates nothing:

1. The `--settings` folder.
2. The installation folder, when it holds `portable.txt`.
3. The user's folder: `%APPDATA%\QPortico` on Windows,
   `~/Library/Application Support/QPortico` on macOS, and
   `$XDG_CONFIG_HOME/qportico` or `~/.config/qportico` on Linux.

It fails when the third applies and the home folder is not a full path.

## Paths

| Origin of the text | Use | Refuses |
|---|---|---|
| A name from a host, an archive or other data | `SafePath.Child(folder, name, os)` | More than one name, `..`, a device, a stream, a name Windows would change, a link that leads out of the folder |
| A path the user wrote: settings, command line, environment, `~/.ssh/config` | `ConfiguredPath.Resolve(value, folder, kind, os)` | An empty path, a device, a stream, a file where a folder belongs and the reverse |

What they do not protect against:

- A change after the call. Where another account can write to the folder, that account
  can put a link there before the file is opened.
- A hard link or a mount in the folder.
- A name that exists already, also in another case or Unicode form. The caller opens
  with `CreateNew` or asks the user.
- On Linux and macOS, a pipe, socket or device under a configured path passes as a
  file. `OsTraits.OpenExisting` refuses it.
- `ConfiguredPath` accepts links and network shares, because the user chose the path.
  It expands neither `~` nor variables.

`OsTraits.IsFileName` holds the rules for names of each system.

## Open a file that other programs use

| Task | Share |
|---|---|
| Append, and keep a second writer out | `OsTraits.SingleWriter` |
| Read, and let other programs write | `OsTraits.Reader` |
| Open an existing file, which can be a pipe or a secret | `OsTraits.OpenExisting`, with one of the above |

`OpenExisting` follows links, never waits for the other end of a pipe, and gives `NotAFileException` for a pipe, socket
or device. The stream has no buffer, which would keep a part of a key file that nobody clears.

After a failure, try again only when `CanBeHeld` says that another program can hold the file.

## Files for this account only

Create every file of the program through `OsTraits.OpenOwnerOnly` or `AtomicFile.Write`, and every
folder through `CreateOwnerOnlyFolder`. They do not change the rights of one that exists, except that
`AtomicFile.Write` replaces the file. `MakeOwnerOnly` does, for a folder with data of this program alone.

| System | A new file or folder |
|---|---|
| Linux, macOS | Mode 0600 or 0700; on macOS also no access list |
| Windows | An access list of its own: the account, SYSTEM and Administrators |

On Linux and macOS `OpenOwnerOnly` opens an existing file as `OpenExisting` does. Where a link leads to a missing file,
it creates that file, unless the mode is `CreateNew`. In a folder that others can write to, check the path with
`SafePath.Child` first.

- `WritersOf` tells whether somebody else controls the content of an open file, and `ReadersOf` whether other accounts
  can read it. Neither sees an access list of macOS.

`OsTraits.StoresAccess` is false for a folder on a drive that keeps no access rights, such as FAT. Files are created
there without protection; `DriveCheck` in `qportico-app` warns the user.

| System | How it tells such a drive |
|---|---|
| Windows | The volume has no access lists |
| Linux | The type of the mount, unless its options close the drive to other accounts |
| macOS | The type of the mount, or its option to ignore owners |

It writes nothing, and does not ask a folder on another computer: `OsTraits.IsOnNetwork` tells one without contacting
it. What nobody can judge counts as on the network. Call both on a worker.

## Files that others write

`SteadyFile` reads a whole file that another program can write or replace meanwhile, such as a
known-hosts or key file. After about a second it throws `FileBusyException`.

- `CopyTo` of an open file leaves its content in the shared buffers of .NET. Read a secret
  into a `SecretBytes`.
- Never call `SteadyContent.Stamp` on a file with a secret: the hash of a key file can be
  the key itself.
- Not noticed: a program that pauses in the middle of its write for as long as the whole
  read takes.

## Files that several copies change

`SharedFile.HoldAsync` takes a lock file, and the change reads the file again before it writes. Write only what follows from
that reading, never what the program kept in memory. It waits for the lock 2 s at most, then throws an `IOException`.

- The lock is an open with `FileShare.None`: mandatory on Windows, `flock` on Linux and macOS. It ends with the process.
- It keeps out only programs that take it. An editor does not, and some network drives ignore it.
- `Read` takes no lock, because a writer replaces the file as a whole.
- `SetAside` renames a damaged file and keeps the earlier copies.

## OpenSSH configuration files

`HostConfig.ReadAsync(query, files, cancel)` returns what the user's file and then the computer's file say
about one host. It looks up no name and starts no program. `ConfigFiles` reads from the drive, so call it on a
worker.

- A setting that no line states is null. The caller adds the command line, the saved host and the defaults.
- `ConfigException` means that nothing may connect: a line for this host is damaged, a file is over a bound, or
  another account controls it. It names file and line, and never a value.
- `Notes` has the lines without an effect. Show those with `ForUser`, and one with `Once` only when that text is
  new. Log every note.
- When a note has `MayChangeRoute`, or `MoreRouteNotes` is not 0, connect only after the user has agreed. The answer can
  hold until `Stamp` changes, which covers every file that was read.
- `ProxyCommand`, `RemoteCommand` and `Variables` can hold a password. Never log them.
- Paths are full, but nothing checked them. Use `ConfiguredPath` before opening one.
- `ProxyCommand` keeps its tokens, see below. Jump hosts are not parsed or checked. `SshRouteHosts` ends a loop while a caller reads
  their blocks.

| Class | Job |
|---|---|
| `ConfigText` | Lines and words |
| `ConfigKeywords` | What the program does with each keyword |
| `ConfigReader`, `ConfigMatch` | Blocks, conditions, includes, the second reading; bounds |
| `ConfigTokens` | `%h`, `~`, `${NAME}` |
| `ConfigValues`, `ConfigRoutes`, `ConfigVariables` | Lines to settings |
| `ConfigFiles`, `IncludePattern` | Files, patterns of includes, owner and rights |

`ProxyCommandLine.Read` splits a `ProxyCommand` into a program and its arguments, because no shell runs it. Its remarks
have the rule. It refuses what a shell would read in another way.

- Tokens are filled in after the split, so a value stays in its word. The values are limited to harmless characters all
  the same: the program can be a shell, and the value a part of its script.
- A user can have one backslash, between two letters or digits, and only in a word without a blank. At the end of a value
  it could cancel a quotation mark, and `echo` in a script makes other signs of `\n`.
- `OsTraits.FindProgram` finds the program, never in the current folder. On Windows it refuses `.bat` and `.cmd` files:
  `cmd.exe` parses their arguments again.

`OpenSshConfigTests` compares the settings with those of `ssh -G` for random files, where `ssh` is installed.
Its remarks list the differences that are intended. To compare 2,000 files of another seed:

```
QPORTICO_CONFIG_FILES=2000 QPORTICO_FUZZ_SEED=7 dotnet test qportico-core/test
```

## Failed writes

On a full drive and at the size limit of the account (`ulimit -f`), `AtomicFile` leaves the
old file as it was and throws, `LogFile` closes, and `CrashLog` returns null. The launcher must call
`OsTraits.SurviveSizeLimit` first: Linux and macOS otherwise end a program that reaches the limit, with a copy of its
memory on the drive.

## Protection of the process

`Gui` calls `KeepOutOfDumps` and `RefuseRemoteBuses` before the toolkit starts and the first password is typed.
`UnhandledErrors` calls `EndAfterError`.

| Call | What it does | What stays |
|---|---|---|
| `OsTraits.KeepOutOfDumps` | Linux: a limit of 1 byte for core files. At 0 the kernel still hands the memory to a crash service. macOS: a limit of 0. Windows: reports of this process leave out the heap | On Windows, after an error in native code: stacks in a report, and full dumps that the computer is set to keep |
| `OsTraits.EndAfterError` | Windows: ends the process before the system reports it, with the exit code `0x80131623` and no entry in the event log. Linux and macOS: `Environment.FailFast` | An error in native code does not come here, nor does the end of a program that does not respond |
| `OsTraits.RefuseRemoteBuses` | Linux: changes the variables with an address of D-Bus that is no socket of this computer, which the toolkit would connect to | |

`KeepOutOfDumps` and `RefuseRemoteBuses` change what a program started from here inherits:

- `StartProgram` gives a program the limit from before. It raises the limit of this process for the time of the start,
  as Linux and macOS have no call that sets the limit of the new program alone. A crash in that moment can write the memory.
- Read the environment for programs before `RefuseRemoteBuses`, as `Gui` does.
- The browser and the file manager, which the toolkit starts on Linux, inherit both changes.

## Programs of the user

`OsTraits.StartProgram` starts a program with three pipes and nothing else of ours: no other handle, no terminal, and
only the environment it is given. `LocalProgram.Ended` completes when the program has ended and
those it started are killed.

- Dispose every `LocalProgram`. It asks the program to end, kills it after `Patience`, and waits for that.
- Read `Errors`: a program stops at a full pipe.
- Linux needs glibc 2.34 for it. On an older one `StartProgram` throws.
- `UnixProgram` gives the program a session of its own and ends that group. A program that leaves the group, as a daemon
  or a shell with job control does, lives on. `WindowsJob` ends also when QPortico crashes.
- On Windows a program holds its folder until the system has ended it, after the kill. `Ended` waits up to `Patience` for
  the others too.
- Keep the order in `UnixProgram.Look`: end the group, then free the number. After that the number can be another
  program's.

## Agent socket

`IsOwnPeer` tells whether the program at the other end of a local socket runs as this
account or root. Ask before sending anything to a socket whose path comes from the
environment.

## Documents of the user

`AtomicFile.WriteWithFolderAccess` is for a file the user saves, such as a picture, and never for a secret. An
architecture rule lists its callers. A new file gets the access of its folder. One that replaces a file keeps that
file's read, write and execute bits on Linux and macOS, and gets the folder's access on Windows.

## Secrets

`SecretText` holds its characters in memory the garbage collector does not move and
clears them on `Dispose`. Whoever asked for the text disposes it. `ISshQuestions`
answers with it.

`OsTraits.SecureKeyboard` keeps typed keys from other programs on macOS while a field for
a secret needs it. It does nothing before `Start`, so tests leave the keyboard alone.
Disposing the result of `Start` turns it off;
[secure keyboard entry](../qportico-ui-avalonia/src/Secrets/README.md#secure-keyboard-entry)
has the details.

`OsTraits.RepeatHeldKeys` must run before the window toolkit starts: macOS otherwise offers accents for a held key, and a
terminal gets the key once. A choice of the user in `ApplePressAndHoldEnabled` goes before it.

## Logs

`LogHub` formats each record once: time, level, thread id, category, message,
then the exception. Text from a host cannot imitate a record: unsafe characters are replaced, and each line of an
exception is indented. Long texts are cut.

| Destination | Levels |
|---|---|
| Standard error | `--debug`, WARN by default |
| `RecentLog`, the last 500 records, cut at 2,000 characters | INFO, or `--debug` when finer |
| `LogFile`, while open | DEBUG, or `--debug` when finer |

- `LogFile` writes `qportico.log`, or `qportico-<pid>.log` when another process uses that. A file past 10 MiB moves to
  `<name>.1`. A failed write closes the file.
- `UnhandledErrors` writes the error that ends the program to `crash-<UTC time>-<pid>.log`, keeps the newest 10, and
  ends the program before .NET prints the error with its message. `FailureText` gives type, number and stack trace.
- Log a failure with `FailureText.Quiet` where its message can quote output of a host, a key, a copied text or a path
  that the user chose.
- Never log a password, key or token, nor the user name of a host: it can be `name:password`. `SshTarget.Address` has
  the host and port alone.
- `SecretNames` has the last 100 user names with something after a colon. `LogHub` writes `...` in
  place of each, and of the part after the colon from 4 characters on. Call `AddDestination` or `Add` on a text before
  you read it. The program has one list, which `UserNameMask` adds to.
- `UserNameMask` keeps `%r` and `%j` in the paths of the configuration files. `ConfigQuery.LogMask` learns the paths, and
  `SshTarget.LogMask` takes them to the connection. Made without a `SecretNames`, it hides the names with a colon itself.
- Cut a path for the log with `HostText.Line`: both find the start of a name only in front of `...`.

## Text from a host

`HostText.Clean` removes or replaces characters that could hide or imitate something: control, format, direction,
private-use and unassigned ones, and letters that show nothing. Some scripts and emoji lose their joined look by that.

| `HostTextOptions` | Unsafe characters | Cut | For |
|---|---|---|---|
| Without `Replacement` | Removed; a tab becomes a blank, blanks at the ends go | Marked with `...` | Windows |
| With `Replacement` | Each replaced | Unmarked | The log, protocol text |

`HostText.Quote` puts a cleaned text in quotation marks and escapes those inside. Use it where text of someone
else stands beside ours in one line, and put it last.

`Lines` keeps line ends, and with `Replacement` tabs too.

## SSH failures

`SshException.Failure` and the properties beside it are for the user, whose text
`qportico-app` writes. `Message` is for the log only. `SshAttempt` logs a failed
login; the SSH module does not.

## Key exchange classification

`KeyExchangeAlgorithms.Classify` returns `Classical` for a name it does not
know, so a new or misspelled algorithm warns instead of claiming post-quantum
protection.
