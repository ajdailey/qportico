# qportico-ssh

An SSH client in C#, behind the interfaces of `QPortico.Core.Ssh` and `QPortico.Core.Terminal`. The XML comments
there state the contract. `SshConnector` is the entry point; it needs a log and the program's `Workers`.

The client reads no SSH configuration file, and no known-hosts file or credential that the target does not name.
Beside .NET it uses BouncyCastle, for the algorithms .NET lacks. No library type or exception leaves the module.

| Namespace | Task |
|---|---|
| `Client.Wire` | Read and write the SSH types and messages, within bounds; clean text from the host |
| `Client.Crypto` | Key exchange, key derivation, packet ciphers, public and private keys, certificates, signatures, bcrypt-pbkdf, Argon2 |
| `Client.Transport` | The route to the host, version lines, packets, the choice of algorithms, key exchanges, and the connection as messages |
| `Client.Proxy` | One request to an HTTP or SOCKS proxy over a stream, and its answer |
| `Client.HostKeys` | Known-hosts files, and the decision on a host's key |
| `Client.Keys` | Key files, and the private keys of a login |
| `Client.Files` | A path, or the system's text about it, for the log |
| `Client.Agent` | The user's SSH agent; `Agent.Platform` has one class for each platform |
| `Client.Kerberos` | The user's Kerberos ticket, through the system's library |
| `Client.Login` | The login: its order, its methods and the time it may take |
| `Client.Forwarding` | What a host may do with the user's agent: read its requests, ask the user, answer |
| `Client.Channels` | The open connection: channels, shells, commands, keep-alive and the end |
| `Client.Tunnels` | Local, remote and SOCKS tunnels between two streams. It knows no channel |

- `MessageLink` is what code above the transport uses. One flow must always be in `ReadAsync`, because new keys
  are made there. A second one may call `SendAsync` once `LoggedIn` has been called.
- To end a session or the program, call `MessageLink.Close`. A cancel does not stop a message that is on its way
  to a host that takes nothing.
- The receive flow must never wait for the send flow. It would deadlock with a host that sends and receives in one
  flow.
- Every damaged packet must fail with the same text and, with a plain MAC, after the same count of bytes. Do not
  add an earlier exit, another message or a fixed length: each tells something about the encrypted length
  (CVE-2008-5161).
- `Phase` lists which message a host may send when. Add a message there, not in a handler.
- Nothing after `IDialer` may assume a socket, or a read that ends on a cancel.
- Hold a `Secret` in a `using` or a field while its bytes are in use: the garbage collector clears a dropped one.
  Clear other bytes with `Secret.Clear` in a `finally`, and fill them inside that `try`.
- A host is bounded in all it can send or cause: sizes, messages before the login, requests for new keys.
  Beyond a bound the connection ends or the rest is dropped. `WireLimits` and `RekeyPolicy` have the values.

These copies of session secrets cannot be cleared:

| Owner | Copy |
|---|---|
| BouncyCastle | The numbers of a finite-field key exchange |
| BouncyCastle | The ML-KEM and sntrup761 keys |
| BouncyCastle | The temporary values of X25519 |
| BouncyCastle's `KeyParameter` | The Poly1305 key of each packet and `chacha20-poly1305` key file, which protects nothing else |
| BouncyCastle's ChaCha20 engine | A session key, when the garbage collector runs in the middle of a packet |
| The system's library | AES, HMAC and ECDH keys |
| .NET's `TripleDES` | The keys of a 3DES session, in unpinned arrays |

## Login

`LoginAttempt.RunAsync` connects, exchanges keys, has the host's key decided and logs in. The caller owns
the `OpenLogin` it returns. Every key, password and answer is cleared when it ends, also after a failure.

- Each credential is an `ILoginMethod`; `PublicKeyLogin` takes its keys from an `IKeySource`: files, agents or a
  signer. The host is asked about each key first, and only a key it accepts signs.
- No private key stays in memory while the user answers a question of another method. A key that several hosts of a
  route share is the exception, see "Jump hosts".
- `LoginTimer` measures `SshTarget.Timeout`. It stands still while the user or a signer answers and while a key file
  is unlocked, not while an agent confirms a key.
- A password, a passphrase and a round of the host's questions are each asked
  three times at most.
- Each banner of the host goes to `ISshQuestions.ShowBanner`, cut at a fixed length and cleaned.
- Ask the user through `LoginQuestions`. It stops the clock, ends the question when the host hangs up, and
  clears an answer that comes too late.
- A program that answers as the agent must run as the user or an administrator of the system. It is checked before
  anything is sent.
- Every signature of an agent or signer is verified before it is sent. For keys on a security token (`sk-`) only
  the name and the size are checked.
- With `SSH_AUTH_SOCK` or `SshAgentCredential.Address`, only that agent is asked. Windows otherwise has Pageant, from
  0.75 on, then its OpenSSH agent.
- `KerberosLogin` runs only with an `SshKerberosCredential`, and behind a proxy or jump host only with
  `AllowWithRoute`, because the local DNS and the realm's server learn the host's name. It never passes the user's
  credentials on.
- A Kerberos token for another name than the one the user typed is not sent. For an alias the user types the full
  name, or sets `dns_canonicalize_hostname = false`. Do not replace the refusal by a warning: with forged DNS, a
  malicious host could log in as the user to another server.

| End | Exception |
|---|---|
| The caller cancels | `OperationCanceledException` |
| The time is up | `TimedOut` with `Limit` |
| No credential is left, or the host ends the connection after a refusal | `LoginRefused`. `Mismatch` is set when only SHA-1 would do, `HasSkippedKerberos` when a proxy or jump host kept Kerberos out |
| The connection ends | `ConnectionLost` |
| The host breaks a rule, or a question fails | `Other` |
| Any of these on a jump host | The same, with `JumpHost` |

## Settings of the target

| `SshTarget` | Effect |
|---|---|
| `AddressFamily` | Only addresses of that kind are tried, for a proxy too; without one the failure is `Unreachable`. No effect behind a jump host, whose own counts |
| `Certificates` | See "Login" above |
| `SharedKnownHosts`, `RevokedKeys`, `KeyName`, `KnownHostsOnly`, `HashNames` | See "Settings of the check" |

## Proxies

An `SshProxy` in `SshTarget.Route` names an HTTP, HTTPS, SOCKS 5 or SOCKS 4a proxy.

- The proxy resolves the host's name. Do not look it up here, and call no library of the system that does.
- The question for a password must name the proxy and say whether the password itself or a digest of it goes out.
  Only an HTTPS proxy encrypts it.
- After a proxy has offered `Digest`, the password itself goes out only after a new question. A proxy that fails to
  prove that it knows the password ends the attempt.
- For an HTTPS proxy the system checks the certificate, before any password is sent. Do not add a way to accept a
  bad one. A certificate without a `subjectAltName` for the host is refused too. A revoked certificate is not
  noticed, because the check downloads nothing.
- A proxy that offers only NTLM or Negotiate gives `ProxyLoginUnsupported`.
- The proxy settings of the system and its environment variables are not read.

## Programs

An `SshProgram` in `SshTarget.Route` names a program whose input and output are the connection. `ProgramDialer` asks
`ISshQuestions.AllowProgramAsync` once for each login, before the first start, and the clock of the login stands still
meanwhile.

- `ProgramStream` ends with `ProgramEnded` and the exit code when the program ends by itself. A timeout, a cancel and a
  closed session keep their own reason.
- `ProgramErrors` reads the error output to its end, logs at most 100 lines an hour, and keeps the last 2,000 characters
  for `SshException.ProgramErrors`. The text is untrusted.
- `ProgramMask` puts `...` in place of each argument in these errors, and of each part of one between two separators, from
  4 characters on. The host, port and user of the destination stay. A part that a script changes, joins or quotes in
  pieces is not found.
- `LoginAttempt` and `Connection` dispose the dialer after the link, on every path. That ends the program.
- The log names the program by the line number of its `ProxyCommand` alone.
- Log lines and messages of exceptions name a host by `SshTarget.Address`, without the user: in `name:password@host` the
  user name holds a password.
- `ClientLog` passes each line through the `UserNameMask` of the target. The messages of exceptions have the paths as they
  are; the caller applies `SshTarget.LogMask` before it logs one.

## Jump hosts

An `SshJump` in `SshTarget.Route` names a host that connects to the next one. `JumpDialer` logs in there and opens one
`direct-tcpip` channel, over which the login on the next host runs. The jump host can have a `Route` of its own.

- A jump host is a target of its own: key check, user, credentials, algorithms, keep-alive, route and time come from
  `SshJump.Host`. `AgentForwarding` there has no effect.
- Only the destination's key vouches for the destination. Keep the target's name and port in the key check and the
  known-hosts entry, and do not look the name up here.
- `ISshQuestions.ForJump` gives the questions of a jump host. They must name it, or the user types the password of one
  host for the other.
- `ISshConnection.Protection` is that of the destination. A jump host with a classical key exchange or weak algorithms
  gives a warning of its own.
- A route that has the same host, port and user twice, or too many hosts, is refused before anything is connected.
- `SharedKeys` has the passphrase of a key file asked once for all hosts of the route that name the file. The question
  names them all. The key stays in memory until the last of them has let the user in, and at most until the end of
  the attempt.

## Weak algorithms

`Offers.Create(allowWeak: true)` is for one host the user has chosen (`SshTarget.AllowWeak`). It adds
these names behind all others, so one is used only when the host shares nothing better:

| Use | Added |
|---|---|
| Key exchange | `diffie-hellman-group14-sha1`, `diffie-hellman-group1-sha1` |
| Host key | `ssh-rsa`, and RSA keys of 1024 to 2047 bits |
| Cipher | `aes256-cbc`, `aes128-cbc`, `3des-cbc` |
| MAC | `hmac-sha1` |
| Login with an RSA key | `ssh-rsa`, only when the host names no SHA-2 signature |

- Each algorithm in use gives a warning: `ExchangeResult.Weak` and the log.
- `SshException.Mismatch` says what had no match and whether the setting would help. It is not
  authentic: someone in the middle can cause it.
- A required hybrid key exchange together with the setting is an `ArgumentException`.

## Channels

`Connection` takes over the `OpenLogin` and runs three tasks through `Workers`: `ReceiveLoop`, `SendLoop` and
`KeepAlive`. A `Channel` holds the state of one channel under one lock: what has arrived and the waits. Its
`ChannelSending` has what is to be sent and the order of it, under the same lock. `Shell` and `Command` are what the
caller gets.

| Rule | Reason |
|---|---|
| `ReceiveLoop` never waits, neither for a reader nor for `SendLoop` | Every channel and every key exchange depends on it |
| What a channel has to send stays in the channel, as a number or a flag. `SendLoop` asks it when its turn comes | No queue grows while the host reads nothing |
| Lock order: the channel, then `ChannelTable` or `SendLoop`. Never call a channel while holding one of theirs | The other order deadlocks |
| `Connection` disposes the login when both loops have ended | A cipher that is cleared under a packet would encrypt the rest with a key of zeros |
| `Connection` calls `MessageLink.Close` before it waits for a loop | Only that ends a write to a host that reads nothing |

- `SessionChannel.ShellWindow` is the most output a host sends ahead of the screen. A larger window makes a flood
  slower to stop after Ctrl+C, and a smaller one makes a distant host slower to print. `CommandWindow` is for programs
  without a terminal.
- A canceled read loses no data. A write that is canceled before its turn sends nothing, and later still goes out as a
  whole.
- A write succeeds once its last packet is out, also when the host closes the channel before `SendLoop` knows that.
- A program's exit is reported when the host has closed the channel. Its output can still be read then.
- An open or a request without an answer fails with `TimedOut`, and its channel closes.
- `KeepAlive` ends the connection to a host that is silent, or that sends and never reads.

## Channels of a tunnel

| Class | Task |
|---|---|
| `ConnectionTunnels` | Joins `Client.Tunnels` to the channels |
| `EveryAddress` | Asks the host for every address with the empty name (RFC 4254 Sec 7.1). Not every host takes `*` |
| `HostDialer` | Asks the host to connect: `direct-tcpip` |
| `HostListeners` | Asks the host to listen, and finds the tunnel of a connection the host has |
| `TunnelChannels` | Marks the channels of one tunnel, so that `ChannelTable` can count them |
| `ChannelOpeners` | Decides on each channel the host opens |
| `ChannelLink` | A channel as one side of a tunneled connection |

- `ChannelOpeners` takes a channel of the host only for something the user has turned on: agent forwarding, or an
  address and port we asked for whose tunnel is open. A new type gets a case there and a class of its own that
  decides.
- `GlobalRequests` must send inside its lock. The host's answers name no request, only their order tells them apart.
- While a request to listen has no answer, another one for the same address and port is refused.
- A tunnel refuses new connections, with a warning, while the host holds too many that have ended here.
- The host is told the address and port of the program that connected to a local or SOCKS tunnel, as OpenSSH does.
- `CLOSE` without `EOF` tells the host that the connection broke off. Send `EOF` first when the data is complete.

## Agent forwarding

With `SshTarget.AgentForwarding` set, programs on the host can use the user's agent. It is off by default, and
`ForwardAgent` in `~/.ssh/config` does not turn it on.

| Class | Task |
|---|---|
| `ForwardedAgent` | Asks the host for each shell and command, takes its channels, serves each on a worker |
| `AgentFilter` | Reads each request and writes each answer. No byte of the host or the agent passes as it came |
| `AgentRequest`, `SignedData` | The request, and what a signature over the data would be good for |
| `ForwardedRoute` | The hosts behind the first one, as the program of one channel has named them |
| `ForwardedKeys` | The keys the host may see. Opens an agent for one use and closes it |
| `AgentPermission` | One question at a time, and the pause after refusals |

- The user is asked for each signature, and a yes is good for one. After repeated refusals the requests are paused,
  and `ISshQuestions.WarnAgentPaused` says so.
- The host gets only a list of the public keys, signatures, and the use of `session-bind@openssh.com`. It sees all
  keys of the agent, or only the one of `SshAgentForwarding.KeyFile`; none when that file cannot be read.
- A channel is taken only while a program runs whose start asked for the agent.
- `SignedData` classifies data as a login or a signed file only when it fits to the last byte; for everything else the
  question warns.
- `SshAgentUse.Behind` names every host the agent was passed on to. Show all: one of them can lie about the hosts
  after it, so the last one alone could hide the host that asks.
- `SshLoginSigning.ClaimedKey` must not be shown as a fact. Any program can sign with a key of its own.
- The host cannot use the user's keys that are limited to other hosts (`ssh-add -h`).

## Host keys

`HostKeyDecision` reads the known-hosts files and asks the user. `HostKeyVerdict.Judge` has the rules; the first one
that fits counts, over all files. What a user meets:

| State | Result |
|---|---|
| A file cannot be read, or has a damaged `@revoked` line that can be about the host | `KnownHostsUnreadable` |
| The key or its authority is revoked | `HostKeyRevoked` |
| A certificate by an authority the user trusts for the host, or the known key | Trusted without a question |
| Another key of a known type | `HostKeyChanged`, without a question |
| Only keys of other types are known, the certificate of a known authority does not count, or a line for the host cannot be read | A strong warning and a question: `TrustOtherKeyAsync` |
| Nothing is known | A question: `TrustHostAsync` |

- A changed key ends the attempt. The one exception is a valid certificate by an authority for all hosts
  (`@cert-authority *`): `HostConnector` connects a second time for it, and `WarnHostKeyReplaced` reports it.
- Give `KeyExchange.RunAsync` the method `HostKeyDecision.DecideAsync`. It then judges only a key whose
  signature was verified.
- An authority that signs over SHA-1, has an RSA key under 2048 bits or a key on a security token counts as
  unknown, also with `AllowWeak`. A certificate without names is for no host.
- `WarnRevocationIgnored` reports a line that may be meant to revoke a key and has no effect.
  `WarnHostNotRemembered` reports a trusted key that was not written.
- The file is only appended to, and only the name the user gave gets there.
- The first offer names the known types of host key first, so someone in the middle can often tell a known
  host from a new one. This is accepted: with a fixed order the strong warning would come often and lose its worth.

Settings of the check:

- `SshTarget.SharedKnownHosts` are read like the others and never written.
- `SshTarget.RevokedKeys` is a text file with one public key on each line, for every host. A file that cannot be read
  or has any other line ends the attempt with `RevokedKeysUnreadable`.
- `SshTarget.KeyName` replaces the host's name and port in the check. An `@revoked` line for the real host still
  counts. A question must show the name beside the host.
- With `SshTarget.KnownHostsOnly`, each state that raises a question ends the attempt with `HostKeyUnknown`.
- `SshTarget.HashNames` hashes a new name also when the file has no hashed one.

## Variables and start command

`SshTarget.Variables` go with each shell and command. `SshTarget.StartCommand` runs in the terminal in place of
the shell. A variable that the host refuses is not reported.

## Protection

- Hybrid post-quantum key exchanges are offered first. When the target requires
  one, no other is offered, so a classical host fails before any question.

## Key files

| First line | Encryption |
|---|---|
| `BEGIN OPENSSH PRIVATE KEY` | None, or bcrypt with AES, triple DES or ChaCha20-Poly1305 |
| `BEGIN RSA PRIVATE KEY`, `BEGIN EC PRIVATE KEY` | None, or `Proc-Type: 4,ENCRYPTED` with AES, DES or triple DES in CBC mode |
| `BEGIN PRIVATE KEY` | None |
| `BEGIN ENCRYPTED PRIVATE KEY` | PBES2 with PBKDF2, and the older PKCS #5 and PKCS #12 ones |
| `PuTTY-User-Key-File-2` and `-3` | None, or AES |

RSA, ECDSA on the NIST curves and Ed25519 are read. A file that cannot be used, or is over 256 KB, is skipped with a
warning that names it, and without a question.

`Client.Keys.KeyFile` handles one file in one login. Call `OfferAsync` until it returns null. After each
key, call `UnlockAsync` when the host accepts it, otherwise `Refused`.

| File | Host asked | Passphrase asked |
|---|---|---|
| OpenSSH format, PuTTY's `.ppk` (versions 2 and 3) | First: the file shows its public key | After the host accepts |
| PEM or `.ppk` without a passphrase | After the file is read | Never |
| Encrypted PEM with a usable `<file>.pub` or `<file>-cert.pub` | First, with that key | After the host accepts |
| Encrypted PEM without one | After the passphrase | First |

- `KeyRing` owns every private key from the moment it exists. Dispose it in a `finally` of the login: that clears
  them all.
- When `UnlockAsync` returns null, sign nothing: the file can hold another key than the file beside it.
- `PrivateKey.Sign` verifies each signature before it returns it: one wrong RSA signature can give a factor
  away.
- Messages about a damaged key must stay fixed texts without a cause. A length from decrypted data in the log would
  tell something about the key.
- `ISshQuestions.WarnReadableKeyFile` reports a key file that other accounts can read.
- An RSA key needs 2048 bits or more. A key file must be a regular file or a link to one.
- `Pbkdf2`, `OlderDerivation` and `Argon2` are our own. Do not replace them by BouncyCastle's, which leave copies of
  the passphrase or of a hash that opens the file.

| Failure | Exception | User is asked again |
|---|---|---|
| Wrong passphrase. A `.ppk`, an older PEM or an OpenSSH file whose encrypted data was changed looks the same | `WrongPassphraseException` | Yes, up to three times |
| Damaged file, or two keys that do not belong together, the public key inside PKCS #8 included | `InvalidDataException` | No |
| Unknown type or encryption, short RSA key | `NotSupportedException` | No |
| Too much work | `TooMuchWorkException` | No |

`DerivationLimits` bounds the rounds, memory and threads a file can ask for. A file over a limit is skipped before the
user is asked and before memory is taken.

#### Argon2

`Argon2` in `Client.Crypto` implements RFC 9106: Argon2d, Argon2i and Argon2id, versions 0x10 and 0x13. Only
`PpkDerivation` uses it, within `DerivationLimits`. The code comes from QKeyhold, with the same names of files and
types, so that a repair in one can be compared with the other.

- `Derive` blocks, so run it on a worker. The caller must not clear the passphrase before it returns: the result would
  be that of zeros, without an error.
- `SecretWords` holds all working memory, pinned, and clears it on every way out. No other class makes an array.
- No branch or address may depend on the passphrase, except where the algorithm wants it.
- Not cleared: processor registers, and what the compiler moves from them to the stack.

#### Copies that stay

Two tests look for them, on Linux with OpenSSL 3.0; Windows and macOS were not searched. Each copy stays until the
memory is used again. An array that is not pinned can leave a copy at each garbage collection.

| Key or passphrase | Owner and place |
|---|---|
| RSA: the six private numbers | OpenSSL's heap: blocks that start with the whole key in PKCS #8; not in every run |
| RSA on ARM: the inverse of the second factor | OpenSSL's working memory, low byte first; in most runs |
| ECDSA: the private number | OpenSSL's heap, beside the name of the curve; not in every run |
| Derived key of a file encrypted with DES | BouncyCastle's `KeyParameter`: two arrays after every run |
| Ed25519; every other passphrase and derived key; the first hash of Argon2, which opens a `.ppk` file without the passphrase; the text of any file | None found |

The tests do not search for these, and the source shows that they stay or can stay:

| Key or passphrase | Owner and place |
|---|---|
| Derived key of a file encrypted with RC2 or RC4 | BouncyCastle's `KeyParameter`, `RC2Engine` and `RC4Engine` |
| The key schedule of DES | BouncyCastle's `DesEngine` |
| Passphrase with PBKDF2 over SHA-224, or PBKDF1 over MD2 | BouncyCastle's `Sha224Digest` and `MD2Digest`. Each hash has a new one, which clears itself; a collection during a hash leaves the old bytes |
| RSA: the private numbers, for a signature over SHA-1 that the system refuses | BouncyCastle's `BigInteger` |
| Password for an HTTPS proxy, and the keys of its connection | The system's TLS library and the buffers of `SslStream` |
| Password for a proxy with Digest over SHA-512/256, and the hash of it | BouncyCastle's `Sha512tDigest`. Each hash has a new one, which clears itself; a collection during a hash leaves the old bytes |
| Kerberos: the token and the session key | The system's library (GSSAPI, SSPI), until it frees its context or its buffers. The array .NET returns is cleared, but not pinned |

- Do not import an RSA key by its single numbers, or set a 3DES key on the `TripleDES` object: .NET then leaves more
  copies. `RsaEncoding` and `CbcDecryption` make these calls correctly.

## Other servers

`scripts/ssh-interop.sh` runs the client against these servers; see [TESTING.md](TESTING.md#other-servers). Each logs in
with a password and a key, runs a shell and commands, carries tunnels and exchanges keys anew.

| Server | Key exchange | Host key | Cipher |
|---|---|---|---|
| OpenSSH 10.6 | `mlkem768x25519-sha256` | `ssh-ed25519` | `aes256-gcm@openssh.com` |
| OpenSSH 7.4 | `curve25519-sha256` | `ssh-ed25519` | `aes256-gcm@openssh.com` |
| OpenSSH 6.6 | `curve25519-sha256@libssh.org` | `ssh-ed25519` | `aes256-gcm@openssh.com` |
| OpenSSH 6.6 with an RSA key only | `curve25519-sha256@libssh.org` | `ssh-rsa`, weak | `aes256-gcm@openssh.com` |
| Dropbear 2026.95 | `mlkem768x25519-sha256` | `ssh-ed25519` | `aes256-ctr` |
| Dropbear 2019.78 | `curve25519-sha256` | `ssh-rsa`, weak | `aes256-ctr` |
| Dropbear 2026.95 built for a small device | `diffie-hellman-group14-sha256` | `rsa-sha2-256` | `aes128-ctr` |
| Dropbear 2019.78 built for an old device | `diffie-hellman-group1-sha1`, weak | `ssh-rsa` with 1024 bits, weak | `3des-cbc` with `hmac-sha1`, weak |
| Apache MINA SSHD 2.21.0 | `mlkem768x25519-sha256` | `ecdsa-sha2-nistp256` | `aes256-gcm@openssh.com` |

They differ in this:

| Server | Difference |
|---|---|
| OpenSSH 7.4 | Its `server-sig-algs` names RSA signatures only, although it takes the other keys. `Offers.ForLogin` offers them in spite of the list |
| OpenSSH 6.6, Dropbear 2019.78 | No RSA signature over SHA-2, for the host key and for logins. Without another key they need `AllowWeak` |
| OpenSSH 6.6 | It never asks for new keys. Ours do it |
| Dropbear | No keyboard-interactive login |
| Dropbear 2019.78 | No login with an Ed25519 key |
| Dropbear built with `MAX_CHANNELS` 1 | A second shell, command or tunneled connection is refused, and the first one goes on |
| Dropbear 2026.95 built for a small device | When it sends much during new keys, it can end the connection ("Full reply queue" in its log). `ssh` meets this too |
| Apache MINA SSHD | A connection of a remote tunnel ends as a whole when the program at the host ends its side. `ssh` meets this too |

## Tunnels

| Class | Task |
|---|---|
| `TunnelSet` | The tunnels of a connection |
| `Tunnel` | Accepts connections and joins each to one on the other side |
| `Place` | The place of one connection in a tunnel, and since when a half-closed or stuck one is silent |
| `WatchedDial` | Watches the program while the host connects for it |
| `BoundedLog` | Limits the lines in a span of time about something that others can cause without end. Agent forwarding uses it too |
| `LocalEntrances` | Turns the host of a local or SOCKS tunnel into addresses, and opens all of them or none |
| `LocalEntrance` | Listens at one address of this computer, and on Windows claims it for itself (`OsTraits.KeepAddress`) |
| `JoinedEntrance` | Several entrances as one, so that a tunnel has one limit and one end |
| `Link` | One side of a connection |
| `LinkRelay` | Copies both directions until both have ended |
| `Socks` | The proxy's request |

The host of a local or SOCKS tunnel stands for these addresses:

| Host | Addresses |
|---|---|
| `localhost` | `127.0.0.1` and `::1`, without a look-up |
| `*` | `0.0.0.0` and `::` |
| An address | That one |
| A name | All that the system gives, at most 32, within 10 s |

- One address that fails fails the tunnel: another program can hold it, and would get what the user's programs send.
  Only the IPv6 address of `localhost` and `*` may be missing, on a computer without IPv6.
- Each address of a name must be one of this computer, and none may be `0.0.0.0` or `::`. DNS must not widen what the
  user wrote.
- macOS opens a socket at all addresses beside another program at one of them, without an error
  (`OsTraits.HidesListeners`). There, `LocalEntrances` asks for each address of this computer before the tunnel opens. A
  port below 1024 cannot be asked for; the log says so.
- Each address has a socket of its own, `0.0.0.0` and `::` too. The IPv4 part then works without IPv6, and `KeepAddress`
  protects each family as in a tunnel at that address alone.
- Disposing a tunnel, or its connection, frees the addresses and closes the tunnel's connections before it returns.
- A target that cannot be reached ends that one connection. The tunnel stays, and it keeps its address also when it
  fails to accept: another account could take a free address and get what the user's programs send.
- The end of one side's data leaves the other direction open. A failure on one side must reach the other as a reset
  or a `CLOSE` without `EOF`: an end in order would pass a part of the data for the whole. Use `Link.Abort`, which
  disposes the socket before its stream.
- The proxy speaks SOCKS 5, 4 and 4a, without a login, and only connects. The host resolves the names.
- `SshTarget.Tunnels` limits a tunnel's connections, 256 by default with up to 2 MB of buffer each, and the time a
  SOCKS client takes for its request, 30 s by default.
- A full tunnel ends the connection that has been silent the longest, if one side has ended its data or does not take
  it, and otherwise refuses the new client. It warns. There is no time limit for a half-closed connection: it would
  cut a slow answer.
- On macOS, a tunnel at `0.0.0.0` or `::` does not keep each single address once it is open: another program of the same
  account can listen at `127.0.0.1` or the network address on the same port, and gets the connections to it. Another account is refused, and
  a tunnel at `127.0.0.1` is not affected.

## Limits

- DSA keys and PKCS #8 files encrypted with scrypt are not read.
