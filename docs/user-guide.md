# QPortico User Guide

QPortico is a terminal and remote connection manager for Windows, macOS and
Linux. It opens SSH sessions in tabs.

## Start QPortico

Start `qportico`, or `qportico.exe` on Windows. To open a session at once, add
where to connect:

```text
qportico user@host.example:2222
```

For a [saved host](#keep-a-list-of-your-hosts), enter its name: `qportico "Database, main"`. Uppercase and lowercase
letters count as the same.

A user or port that you leave out comes from your [SSH configuration file](#use-your-ssh-configuration-file). If it has
none, QPortico uses your user name on this computer and port 22. Put an IPv6 address in brackets before a port:
`user@[2001:db8::1]:2222`.

| Option | Effect |
|---|---|
| `-h`, `--help` | Show the options and exit |
| `-v`, `--version` | Show the version and exit |
| `-d`, `--debug <level>` | Log to standard error at this level: `error`, `warn`, `info`, `debug` or `trace`, or `1` (info), `2` (debug) or `3` (trace). The default is `warn` |
| `-l`, `--log` | Write the debug log file for this run |
| `--settings <dir>` | Keep the settings in this folder |

## Connect to a host

1. Select **File > Connect**.
2. Enter the host, and the user and the port if your SSH configuration file does not
   have them. The **Host** field also takes a whole destination such as
   `user@host.example:2222`; its user and port go before the other fields. The name of a
   [saved host](#keep-a-list-of-your-hosts) works too.
3. To keep the host in your list, select **Save this host**, and enter a name and a group.
4. Select **Connect**. The session opens in a new tab.

QPortico tries these ways to log in, in this order:

1. Your SSH agent, when one is running.
2. The key files `id_ed25519`, `id_ecdsa` and `id_rsa` in `~/.ssh` that exist. It
   asks for the passphrase of a protected key; **Skip Key** goes on without it.
3. The questions the host asks, such as a one-time code. Text that comes from the
   host is marked **Text from the host**. Do not enter the passphrase of a key
   there: a host never needs it.
4. Your password.

A field for a password or passphrase shows a dot for each character.

- The eye at its right end shows the text.
- You can paste into the field but not copy from it. QPortico does not paste a text
  with several lines or with a control character, such as a tab.
- QPortico says when Caps Lock is on, and when the text contains characters you can't see. Show the text to find
  them.
- On Windows and Linux, paste characters that need an input method, such as Chinese,
  and emoji. The emoji panel of Windows (Win+.) does not work in the field.
- On macOS, QPortico keeps other programs from reading the keys while you type there.

QPortico does not save passwords.

### Protect your key files

QPortico warns you when other accounts on the computer can read a private key file
it uses. The login goes on. To correct the file:

- On Linux and macOS, enter `chmod 600` and the path of the file in a terminal.
- On Windows, open the **Security** tab of the file's properties and remove the
  other accounts.

If someone else may have read the file, make a new key and remove the old one from
your hosts.

### Read the host's banner

Some hosts send a text before the login, such as a legal notice. QPortico shows it
above the terminal, under **Text from the host**, and keeps it there after the
login. To hide it or show it again, select **View > Host Banner**.

### Check an unknown host

The first time you connect to a host, QPortico shows the type and the fingerprint
of its key. Compare the fingerprint with one from the host's administrator, then
select one of these:

| Button | Result |
|---|---|
| **Trust and Connect** | QPortico connects and adds the key to `~/.ssh/known_hosts`, which OpenSSH uses too |
| **Connect Once** | QPortico connects and does not remember the key. It asks again next time |
| **Cancel** | QPortico does not connect |

If QPortico cannot add the key to the file, it connects all the same and shows a message
with the name of the file. It asks again next time. Correct the permissions of the file
or its folder. For the reason, see **Help > Show Log**.

QPortico also reads the known hosts for all users of the computer: `/etc/ssh/ssh_known_hosts`, on Windows
`%ProgramData%\ssh\ssh_known_hosts`.

Several hosts can share one name for their keys, with `HostKeyAlias` in your [SSH configuration
file](#use-your-ssh-configuration-file). The question then names it: a key that you trust counts for every host with
this name.

### Resolve a problem with a host's key

**Warning:** A changed key can mean that someone intercepts the connection. Do not remove the old key before the
administrator has confirmed the new fingerprint.

| Problem | What QPortico does | What to do |
|---|---|---|
| The key of a known host has changed | It does not connect | Compare the new fingerprint with the administrator. If it is right, remove the old key from `~/.ssh/known_hosts` and connect again |
| The key has changed, and a certificate authority that you trust for all hosts (`@cert-authority *`) vouches for the new one | It connects and shows the authority's fingerprint | Remove the line with the old key to end the message |
| A line for the host has a damaged key | It warns you and asks | Compare the fingerprint before you go on. Correct or remove the damaged line |
| A line has no effect, because it has an unknown marker or revokes a key of an unknown type | It shows a message | Check that line for a typing error |
| QPortico cannot read a known-hosts file, which could hold another key for the host | It does not connect. The message names the file | Correct the file or its permissions, and connect again. For the reason, see **Help > Show Log** |

### Check the protection

The status bar shows whether the key exchange of the session protects it against
future quantum computers. When the host offers no such method, QPortico connects
and shows a warning. It also warns when the connection uses weak algorithms. To hide a
warning, select **View > Dismiss Message**.

## Keep a list of your hosts

The panel at the left of the window shows your hosts:

| Group | Hosts |
|---|---|
| **Favorites** | The hosts you marked as a favorite. They stay in their own group too |
| Your groups, **No group** | The hosts you saved |
| **From ~/.ssh/config** | The names of the `Host` lines of your SSH configuration file, without those with a pattern |
| **Recent** | The hosts of your last 20 logins |

Each saved host has its address below the name. A dot and a number show its connected sessions. To show or hide the
panel, select **View > Hosts Panel**. To change its width, drag its right edge, or press `Tab` until the edge shows a bar
and then `Left` or `Right`.

### Find a host and connect

1. Select **File > Open Saved Host...**.
2. Type parts of the name, the address, the user or the group. A host has to contain each word you type.
3. Press `Enter` to connect to the first host, or select one and press `Enter` or double-click it.

Each time opens a new tab. To return to an open session, right-click the host and select **Go to Session**.

### Save a host

1. Select the **+** button and then **New Host...**.
2. Enter a name and the host.
3. Enter a user and a port only if this host needs its own. The line below each field says which value counts while the
   field is empty, and where it comes from.
4. Select **Save**.

To save a host while you connect, select **Save this host** in the **Connect** window. To save the host of an open
session, select **File > Save Host...**.

To start from a host that you have already used, right-click it under **Recent** and select **Save...**. To start from a
name in your SSH configuration file, right-click it and select **Copy to Saved Hosts...**.

A name can't contain what looks like an address with a user or port, such as `ann@db` or `db:22`. QPortico does not save
passwords, and it refuses a user name with a colon, because that can hold one.

### Share settings in a group

A group gives its user and port to each of its hosts that has none of its own.

1. Select the **+** button and then **New Group...**.
2. Enter a name, and the user and the port that the hosts share.
3. Right-click a host, select **Move to Group** and select the group.

If you delete a group, its hosts stay and keep these settings as their own.

### Know which setting counts

The first of these that has a user or a port gives it:

1. What you typed, on the command line or under **File > Connect**
2. The saved host
3. Its group
4. `~/.ssh/config`
5. The SSH configuration file of the computer
6. Your user name on this computer, and port 22

All other settings, such as jump hosts and key files, come from your SSH configuration file. Its `Host` lines apply to the
address of the saved host.

If you change a host while it has a session, a message in the tab says that the change applies when you connect again.

### Forget the recent hosts

- To clear the list, right-click **Recent** and select **Clear**.
- To keep no list, clear **File > Preferences... > Remember the hosts of the last logins**. QPortico then deletes the file with the
  list.

Anyone who sees the window or can read your files learns which hosts you used, and when.

### Resolve a problem with the list

| Problem | What to do |
|---|---|
| The panel says that QPortico cannot use the file with your hosts | QPortico changes nothing in the file. Correct it and select **Try Again**, or restore it from a backup. To begin without it, select **Start a New List**: the old file stays in the [settings folder](#settings-folder) under another name |
| A warning says that other accounts can change the file with your hosts, or may have changed it | Your hosts still work. Check their addresses: someone could send you to another computer. Then select **I Checked the Addresses**. If others can still change the file, the warning returns when it changes and when you start QPortico again |
| Other accounts can still change the file | Save a change to any host or group. QPortico then writes the file so that only your account can change it. On a drive without access rights, such as a FAT memory stick, this has no effect: choose another [settings folder](#settings-folder) |
| QPortico refuses a name | Names such as `user:password@host` can hold a password, and the list is not a safe place for it. Enter another name |
| A host or group shows **(no name)** | Its name is missing or can't be used. Right-click it, select **Edit...** and enter a name |
| A newer version wrote the file | Use that version. This one does not change the file |
| A host is **Damaged** | Right-click it and select **Edit...**. Correct the marked fields and save |
| A host **Needs a newer version of QPortico** | Use that version for this host |
| QPortico says that another window has changed the entry | To keep the other change, select **Cancel** in both windows. To keep yours, select **Replace** |

## Work with sessions

- A tab shows the title the program sets, the name of the saved host, or the user and host. Point at the tab
  to see both.
- An orange dot marks a tab that is not selected and rang the bell, has a
  question or has ended.
- When a session ends, its text stays. Press `Enter`, or select **File > Connect
  Again**, to connect again.
- **File > Close Tab** ends the session. QPortico asks before it closes the window
  with sessions open.

### Copy and paste

- Drag to select text. Double-click selects a word, triple-click a line. Drag
  past the top or bottom edge to scroll.
- `Shift`+click extends the selection.
- **Edit > Copy** copies the selection to the clipboard. Selecting alone leaves
  the clipboard as it is, and a program cannot change it.
- **Edit > Paste** sends the clipboard to the program. When the program cannot
  tell pasted text from typed text, each line would run as you paste it, so
  QPortico shows several lines first and asks.

On Linux, selected text also goes to the primary selection, apart from the
clipboard. A middle click pastes the text selected last in any program, with the
same question for several lines.

A program such as vim or tmux can take over the mouse. Hold `Shift` to select,
scroll and, on Linux, paste with a middle click anyway.

### Scroll

Turn the mouse wheel or drag the scroll bar. A session keeps the last 10,000 lines.

### Start a new line with Shift+Enter

`Shift+Enter` works in a program that supports it, such as vim, neovim and many command-line tools with a
text prompt. In every other program it does the same as `Enter`.

Inside tmux 3.5, add these lines to `~/.tmux.conf` on the host, then restart tmux:

```
set -s extended-keys on
set -as terminal-features 'xterm*:extkeys'
```

### Change the text size

**View > Zoom In** (`Ctrl+=`, macOS: `Cmd+=`), **Zoom Out** (`Ctrl+-`, macOS:
`Cmd+-`) and `Ctrl`+wheel (macOS: `Cmd`+wheel) change the size of the text in every
tab, from 4 to 72 points. **Reset Zoom** (`Ctrl+0`, macOS: `Cmd+0`) returns to the
set size. QPortico keeps the size for the next start.

To set another font or size, [change the preferences](#change-the-preferences).

### Show or hide pictures

Some programs send pictures to the terminal in the Sixel format, such as `img2sixel` or `gnuplot`. A picture
scrolls with the text and takes the place of the text under it. In a copy its cells are blanks.

**View > Pictures** turns pictures on or off in all tabs. Pictures that already show stay. While they are on, a
program can learn the size of a character in pixels.

- An empty frame stands for a picture that is not in memory any more. Each tab keeps up to 64 MB of pictures
  and drops the oldest first.
- While a large picture arrives, a message says that no other output shows. To drop the picture and see the
  output that follows, select **Show Output**.

### Copy or save a picture

1. Right-click the picture.
2. Select **Copy Picture**, or **Save Picture As...** to save a PNG file.

QPortico copies or saves it as follows:

- You get the picture as it was when the menu opened, whole and in its own size.
- After 1 second the tab shows **Cancel**. When you cancel or saving fails, a file you chose to replace stays as
  it was.
- On Linux the file gets the name you type: add `.png` yourself.
- A new file gets the permissions of any new file in its folder. A file you replace keeps its permissions on Linux
  and macOS, and gets those of the folder on Windows.
- Paste a copied picture before you close QPortico: the clipboard can lose it then.

## Use your SSH configuration file

QPortico reads the settings of your hosts from `~/.ssh/config`, the file that OpenSSH uses. It then reads the file for
all users of the computer: `/etc/ssh/ssh_config`, on Windows `%ProgramData%\ssh\ssh_config`. A user or port that you type
replaces the one in these files.

### Connect through a jump host

A jump host is a host that you log in to first, to reach another one behind it.

1. Add both hosts to `~/.ssh/config`:

   ```text
   Host gate
       Hostname gate.example
       User sample

   Host db
       Hostname db.internal.example
       User admin
       ProxyJump gate
       LocalForward 5432 localhost:5432
   ```

2. Select **File > Connect**, enter `db` as the host, and select **Connect**.
3. Log in to `gate.example`, then to `db.internal.example`. Each question names its host.

The tab then shows `admin@db.internal.example`. In this example, programs on your computer reach the database on
the host at `localhost:5432` while the session is open.

### Connect through a program

A `ProxyCommand` names a program on your computer that makes the connection to the host.

1. Add the line to the host in `~/.ssh/config`. `%h` stands for the host and `%p` for its port:

   ```text
   Host db
       Hostname db.internal.example
       ProxyCommand /usr/bin/ncat --proxy proxy.example:3128 %h %p
   ```

2. Connect to `db`. QPortico shows the line, the program with its values, and the file and line it comes from.
3. Check that you know the line. The program runs with all your rights. Then choose:

   | Button | Result |
   |---|---|
   | **Allow Once** | The program starts for this connection. QPortico asks again the next time |
   | **Allow Always** | The program starts now and later without a question, for every host that uses this line. When the line or the path of its program changes, QPortico asks again |
   | **Refuse** | Nothing starts. Enter and Escape do the same |

QPortico ends the program with the session. To withdraw every **Allow Always**, delete the `commands.allowed` line in
`qportico.conf` in the settings folder, then close every QPortico window.

QPortico starts the program without a shell. Follow these rules for the line:

- Write the full path of the program, or make sure that its folder is in `PATH`. A program started from the desktop can
  have a shorter `PATH` than your terminal, above all on macOS.
- `~/` at the start of a word is your home folder. `~name` and paths relative to another folder do not work.
- Put a value with spaces between quotation marks.
- For `|`, `&`, `;`, `<`, `>`, `$`, `*` and other signs of a shell, start one yourself on Linux and macOS:
  `ProxyCommand sh -c 'first-program %h | second-program'`.
- On Windows, name an `.exe` file. QPortico does not start `.bat` and `.cmd` files, because their arguments are not safe.
  A backslash is always part of a path there.
- You can use `%h`, `%n` (the host as you entered it), `%p`, `%r` (the user) and `%%` (a percent sign), but not in the
  name of the program.
- A user name with a domain, such as `CORP\ann`, works in `%r`. It cannot be inside a script between quotation marks.
  Give it to the script as a value: `sh -c 'first-program -u "$1" "$2"' sh %r %h`.
- Do not write a password in the line. Other programs on the computer can see it. QPortico replaces the words of the line
  with `...` in the errors of the program, but not words of up to 3 letters, and not what a script changes or puts
  together.

A jump host can have a `ProxyCommand` too. QPortico then asks for the jump host. Kerberos stays off for a host behind a
program.

### Decide about lines that QPortico cannot follow

These lines could lead `ssh` to another host, port or user, or through a jump host or a program:

| Line | Why QPortico cannot follow it |
|---|---|
| `Match` with `exec` | QPortico does not run the command, so it leaves out the block |
| `Match` with `version` | QPortico leaves out the block |
| A keyword that it does not know, such as the misspelled `ProxyJmp` | It could stand for any setting |
| `CanonicalizeHostname`, unless it is `no` | QPortico does not complete the names of hosts |

When such a line applies to the host or to a jump host, QPortico asks before it connects. The question names each line with
its file.

| Button | Result |
|---|---|
| **Connect Anyway** | QPortico connects without the lines. It does not ask again for any host with the same lines, until one of the configuration files changes |
| **Do Not Connect** | Nothing is connected. Enter and Escape do the same |

**Warning:** If one of the lines is meant for the host, do not connect. Your password could go to another computer.

To connect without the question:

- Correct a misspelled keyword. Add one that is right, but only for other programs, to `IgnoreUnknown` above it:
  `IgnoreUnknown MyKeyword`.
- For a `Match` with `exec` or `version`, write the settings of the host in a `Host` block at the top of the file.
- In place of `CanonicalizeHostname`, write the full name of the host in `Hostname`, and add `CanonicalizeHostname no` to
  its `Host` block.

To withdraw every **Connect Anyway**, delete the `config.allowed` line in `qportico.conf` in the settings folder, then
close every QPortico window.

### Supported settings

| Purpose | Keywords |
|---|---|
| Choose the hosts that settings apply to | `Host`, `Match`, `Include` |
| Reach the host | `Hostname`, `User`, `Port`, `AddressFamily`, `ProxyJump`, `ProxyCommand`, `ConnectTimeout`, `ServerAliveInterval` |
| Log in | `IdentityFile`, `CertificateFile`, `IdentitiesOnly`, `IdentityAgent`, `PreferredAuthentications`, `PubkeyAuthentication`, `PasswordAuthentication`, `KbdInteractiveAuthentication` |
| Check the host's key | `UserKnownHostsFile`, `GlobalKnownHostsFile`, `HostKeyAlias`, `HashKnownHosts`, `RevokedHostKeys`, `StrictHostKeyChecking yes` |
| Open tunnels | `LocalForward`, `RemoteForward`, `DynamicForward`, `ClearAllForwardings` |
| Run programs on the host | `RemoteCommand`, `SetEnv`, `SendEnv` |

The path of an `Include` can have `*`, `?` and sets such as `[0-9]` or `[!a-c]`.

QPortico ignores other settings. The session names those that can matter to you, such as `Ciphers` or `ForwardX11`.
[Some lines](#decide-about-lines-that-qportico-cannot-follow) bring a question first.

A configuration file cannot turn on agent forwarding or Kerberos. QPortico asks about an unknown host also with
`StrictHostKeyChecking no`.

### Resolve a problem with the configuration file

QPortico does not connect when it cannot use a line that decides where or how safely you connect. The message
names the file and the line where it can. It asks about lines that [it cannot
follow](#decide-about-lines-that-qportico-cannot-follow).

| Problem | What to do |
|---|---|
| A line cannot be used | Correct the line. For the reason, see **Help > Show Log** |
| The path of an `Include` has a class such as `[[:alpha:]]`, a `[` without `]` or, on Linux and macOS, a backslash | Write the path without it |
| Other accounts can change the file, or it belongs to another account | Make yourself the owner, and let only your account change it. On Linux and macOS, enter `chmod 600 ~/.ssh/config`. This also ends the rights that an access list gives |
| A `ProxyCommand` needs a shell, is damaged or is too long | Correct the line, see [Connect through a program](#connect-through-a-program). A line can have 4,096 characters, also with its values |
| The program of a `ProxyCommand` was not found | Install the program, or write its full path |
| The program of a `ProxyCommand` could not start | **Help > Show Log** has the reason. On Linux it needs glibc 2.34 or later, as in Ubuntu 22.04, Debian 12 and RHEL 9 |
| The host or user name is not safe in a `ProxyCommand` | Use names of the letters A to Z, digits, `.`, `-` and `_`, starting with a letter or digit. A user name can also have `@`, `+` and, outside a script, one backslash after a domain, such as `CORP\ann` |
| The program of a `ProxyCommand` has ended | Read what the program wrote, below the message. **Help > Show Log** has more of it |
| The configuration refuses the host | Read the reason in the message, and ask the person who wrote it |
| A host is on the route twice | Correct `ProxyJump`. Under `Host *` it also applies to the jump host: write `Host * !gate` |
| A tunnel did not open | The session goes on. **Help > Show Log** has the reason. If another program uses the port, close it or choose another port |

### Choose where a tunnel listens

`LocalForward` and `DynamicForward` can have an address before the port. It decides which programs can use the tunnel:

| Address | Example | Who can use the tunnel |
|---|---|---|
| None, or `localhost` | `LocalForward 5432 localhost:5432` | Programs on your computer |
| `*` | `LocalForward *:5432 localhost:5432` | Also other computers, at each address of yours |
| An address of your computer | `LocalForward 192.0.2.10:5432 localhost:5432` | Whoever reaches that address |
| A name of your computer | `LocalForward desk.example:5432 localhost:5432` | Whoever reaches one of the addresses of that name |

With `localhost` and `*`, the tunnel uses IPv4 and, where your computer has it, IPv6. A tunnel does not open when:

- another program uses the port at one of its addresses
- the name also has an address that is not one of your computer, or has more than 32 addresses

**Caution:** When the session says that other computers can use a tunnel, they reach through it what the tunnel leads to.
To limit it to your computer, remove the address before the port in the line.

## Limit tunnels

Two preferences limit the tunnels of your SSH configuration file. To change one, select **File > Preferences...** (macOS:
**QPortico > Preferences...**). A change applies to sessions that you open later.

| Preference | Choices |
|---|---|
| **Remember the hosts of the last logins** | On or off. See [Forget the recent hosts](#forget-the-recent-hosts) |
| **Most connections of a tunnel** | 8 to 1024 at a time. The default is 256. Each connection can take 2 MB of memory |
| **Time for a SOCKS request** | 5 to 300 seconds. A program has this time to tell a SOCKS tunnel where to connect. The default is 30 |

A tunnel can refuse new programs. The status bar then shows a warning.

| Cause | What to do |
|---|---|
| The tunnel is full | Raise **Most connections of a tunnel** in the preferences, then connect again |
| The tunnel is not full, but the host still holds many of its connections that have ended on your computer | If it goes on, connect to the host again |

Before a full tunnel refuses a program, it ends a connection that has been quiet for at least 30 seconds, if one side
has finished sending or does not take its data. A program that waits for a slow answer can lose its connection this way.

The host learns the address and port of each program that connects to a local or SOCKS tunnel. If a tunnel is open to
other computers, the host learns their addresses.

On macOS, when a tunnel listens on all addresses (`*` or `0.0.0.0`), another program that runs under your account can
take over the connections to one of these addresses, such as `127.0.0.1`.
If the port is below 1024, QPortico also cannot check whether another program already uses it at one of these addresses.
The tunnel opens, and **Help > Show Log** says that the check was not possible.

## Protect your sessions

The most important limits are in [SECURITY.md](../SECURITY.md#known-limits).

### Limit access to your SSH files

QPortico checks who can read a key file and who can change `~/.ssh/config`. It does not check the folders above them, or
who can change `known_hosts`.

- On Linux and macOS, enter `chmod 700 ~/.ssh` and `chmod 600 ~/.ssh/known_hosts`.
- On macOS, access lists can also give other accounts rights to a file, and QPortico does not see them. Enter
  `ls -le ~/.ssh` to list them, and `chmod -N` with the path of a file to remove its list.
- On Windows, remove other accounts on the **Security** tab of the folder's properties.

### Protect your passwords

- Protect key files with a passphrase. Programs that run under your account, and administrators, can read the files.
- After you paste a password, copy something else, and clear the history of a clipboard manager. The password stays on
  the clipboard.
- Encrypt the disk. Parts of a password or key can stay in memory after use, and the system can write memory to the disk.

### Keep the window out of previews

When you show a password that you typed, QPortico hides it again when you minimize the window.

| System | What a preview of the window shows |
|---|---|
| Windows | The content of the window, also in the taskbar and with `Alt+Tab`. While a password shows, only the icon of QPortico. To show only the icon at all times, select **Show only the icon in taskbar previews** in the preferences |
| macOS | For a minimized window in the Dock, only the icon of QPortico |
| Linux | What the desktop shows, which can be the last picture of the window, with a password that showed. Hide the password before you minimize the window |

### Know what others can learn

| Who | What they learn | What you can do |
|---|---|---|
| A host | Your user name, and the public keys that QPortico offers until one is accepted, those of your SSH agent included | For the host, set `IdentityFile` and `IdentitiesOnly yes` in `~/.ssh/config` |
| A host, and anyone on the network | When you press a key, which can help to guess what you type | Log in with a key where you can, so that you type no password in the terminal |
| Someone on the network | Often, that you do not know the host yet | Compare the fingerprint before you trust the key |
| Someone who records a connection without post-quantum protection | Possibly its contents, later. QPortico shows a warning for such a connection | Ask the administrator to update the SSH server |
| A jump host | The name and port of the next host, and when and how much you send. It cannot read or change the connection, but it can end it | Use jump hosts that you trust. Read which host a password question names |
| The program of a `ProxyCommand` | The same as a jump host. Other programs can see its command line | Write no password in the line |
| A reader of your log files | Names of hosts, addresses, the errors of a `ProxyCommand` program, and paths, which can have your user name on this computer in them. In a path from `~/.ssh/config`, `%r` stays in place of your user name on a host. If you type `name:password@host` by mistake, `...` stands for the name and password. Crash files name only the kind of each error and its place in the program | Read a log before you give it to someone |

After **Allow Always**, QPortico does not notice when the program file itself changes. Let only administrators or your
account change the file.

### Know what text in the terminal can do

Every host, program and file can send text that controls the terminal. It cannot read or change your clipboard, but it can:

- erase and replace earlier text
- set the title of the tab. Point at the tab to see the user and host
- learn the size of the window, whether the background is light or dark and, with **View > Pictures** on, the size of a
  character
- ask to see when each key you press in the terminal goes down and up, `Shift`, `Ctrl` and `Alt` alone included
- leave the keyboard in a state in which [`Ctrl+C` types characters](#ctrlc-types-characters)

To look at a file that you do not trust, use `less` in place of `cat`.

## Keyboard shortcuts

`Ctrl` with a letter goes to the program, so on Windows and Linux the shortcuts
with a letter or the comma need `Shift`.

| Command | Windows and Linux | macOS |
|---|---|---|
| Connect | `Ctrl+Shift+N` | `Cmd+N` |
| Open Saved Host | `Ctrl+Shift+O` | `Cmd+O` |
| Close Tab | `Ctrl+Shift+W` | `Cmd+W` |
| Preferences | `Ctrl+Shift+,` | `Cmd+,` |
| Exit | `Ctrl+Shift+Q` | `Cmd+Q` (Quit) |
| Copy | `Ctrl+Shift+C` | `Cmd+C` |
| Paste | `Ctrl+Shift+V` | `Cmd+V` |
| Select All | `Ctrl+Shift+A` | `Cmd+A` |
| Hosts Panel | `Ctrl+Shift+B` | `Cmd+B` |
| Zoom In | `Ctrl+=`, `Ctrl++`, `Ctrl`+keypad `+` | `Cmd+=`, `Cmd++`, `Cmd`+keypad `+` |
| Zoom Out | `Ctrl+-`, `Ctrl`+keypad `-` | `Cmd+-`, `Cmd`+keypad `-` |
| Reset Zoom | `Ctrl+0` | `Cmd+0` |
| Go to Question | `Ctrl+Shift+J` | `Cmd+J` |
| Next Tab | `Ctrl+PgDn` | `Cmd+PgDn` |
| Previous Tab | `Ctrl+PgUp` | `Cmd+PgUp` |
| Minimize | The system's key | `Cmd+M` |

On Windows and Linux, `Alt` with a letter goes to the program in the terminal. To
open a menu from the keyboard, press and release the left `Alt` key alone, then
press the underlined letter. `Escape` or `Alt` returns to the terminal. While a menu
is open, a letter selects its command, and no key goes to the terminal.

In the panel with the hosts:

| Key | Effect |
|---|---|
| `Down`, `Up` | Move to the list and through it |
| `Enter` | Connect, or open or close a group |
| `Left`, `Right` | Close or open a group. `Left` on a host goes to its group |
| `F2`, `Delete` | Edit or delete |
| `Left`, `Right` on the right edge | Change the width |
| `Shift+F10` | Open the menu |
| `Escape` | Return to the search, clear it, and then return to the terminal |

A letter you type in the list goes to the search, not to the host.

### Use Option as Alt on macOS

On macOS, `Option` types characters, such as an accent with `Option+E`. Some programs expect
`Alt` instead, for example bash, where `Alt+B` and `Alt+F` move by a word.

Select **View > Use Left Option as Alt**. It applies to all tabs at once, and QPortico keeps it
for the next start.

**Note:** The left `Option` key then types no characters in the terminal. Use the right one, for example for
`@` or `[` on a keyboard that has them on `Option`. In all other fields both keys type characters.

A held letter repeats in QPortico and does not open the list of accents.

## Change the preferences

Select **File > Preferences...** (macOS: **QPortico > Preferences...**). A change applies at once, except where the table
says otherwise, and QPortico keeps it for the next start.

| Preference | Choices |
|---|---|
| **Theme** | **System**, **Light** or **Dark**. See [Change the theme and colors](#change-the-theme-and-colors) |
| **Terminal colors** | **Follow theme** or a color scheme |
| **Font** | An installed fixed-width font, or **Default**: Cascadia Mono or Consolas on Windows, Menlo on macOS, an installed one such as Liberation Mono on Linux |
| **Font size** | 8 to 72 points, or the default: 12 on macOS, 11 elsewhere. A new size ends the zoom |
| **Show pictures in the terminal** | On or off. See [Show or hide pictures](#show-or-hide-pictures) |
| **Use the left Option key as Alt** | On or off, on macOS only. See [Use Option as Alt on macOS](#use-option-as-alt-on-macos) |
| **Show only the icon in taskbar previews** | On or off, on Windows only. See [Keep the window out of previews](#keep-the-window-out-of-previews) |
| **Most connections of a tunnel**, **Time for a SOCKS request** | For sessions that you open later. See [Limit tunnels](#limit-tunnels) |
| **Write a debug log file** | On or off. See [Write a debug log file](#write-a-debug-log-file) |

QPortico looks for the fixed-width fonts while the preferences are open. If you install a font, start QPortico again to
find it in the list. To find a font by its name, select the list and type the first letters.

If the font you selected earlier is not installed any more, the terminal uses the default one and the status bar shows a
message. In the list the font has the mark **(not available)**.

## Change the theme and colors

Select **View > Theme**, then **System**, **Light** or **Dark**. **System**
follows the light or dark mode of the operating system.

**View > View Colors** sets the colors of the terminal. **Follow theme** uses the
Light scheme in a light window and the Dark scheme in a dark one.

| Scheme | Colors |
|---|---|
| Light | Navy on white |
| Dark | Light gray-blue on navy |
| Sandstone | Gray-blue on cream |
| Nightwater | Gray-blue on dark teal |
| Garden Light | Charcoal on light gray |
| Garden Dark | Light gray on charcoal |
| Legal Pad | Black on light yellow |
| Paper | Black on white |
| Midnight | White on black |
| Phosphor | Green on black |
| Graphite | Gray on black |

In each scheme, text and the 16 terminal colors have a contrast of at least 4.5:1 on
the background.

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
| `qportico.conf.<time>.invalid` | A settings file that QPortico could not read, or that a newer version wrote. You can delete it |
| `hosts.json` | Your saved hosts and groups |
| `hosts.json.<time>.invalid` | A damaged list, renamed by **Start a New List** |
| `recent.json` | The hosts of your last 20 logins |
| `settings.lock` | Empty. QPortico locks it while it saves, so that several QPortico windows keep each other's changes |
| `logs` | Debug log files and crash files |

Only your account can read these files; on Windows the system and administrators can too.

**Caution:** On a drive that stores no access rights, such as a FAT memory stick or a macOS volume that ignores
ownership, other accounts of the computer may be able to read the files in this folder. QPortico then shows a message in
the status bar at the start. To protect the files, choose a settings folder on another drive with `--settings <dir>`.
QPortico checks `~/.ssh` in the same way. For a folder on another computer it shows no message.

## Logs and troubleshooting

### QPortico does not start

On Linux, the message **it cannot reach a graphical display** means that QPortico has
no display to open its window on. Start it in a desktop session. Over SSH, connect with
`ssh -X`. In a desktop session, set the variable `DISPLAY` to its display, for example `:0`.

The message **your home folder is missing, or its path is not a full one** means that QPortico cannot find
`.ssh/known_hosts` and your settings. Correct the home folder of your account, or on Linux and macOS the variable
`HOME`, and start QPortico again.

### Ctrl+C types characters

A program can end without restoring the keyboard, the mouse or the colors. `Ctrl+C` then types characters such as
`9;5u` or `;5;99~`, letters and Enter do too, or the mouse does not select text.

Select **Edit > Reset Terminal**, or right-click the terminal and select it there. It also works while a command is
running. Then press `Ctrl+C` to remove the characters from the command line.

- Do not type `reset` instead: the program may have changed the letters and Enter as well.
- The text of the session stays, and nothing is sent to the host.
- The screen of a full-screen program, such as vim, closes. If the program is still running, press `Ctrl+L` to make it
  draw again.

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

On macOS the menus are in the system menu bar. **About QPortico**, **Preferences...** and
**Quit** are in the **QPortico** menu. The **Window** menu also has **Minimize**, **Zoom** and
**Bring All to Front**.
