# Testing qportico-ssh

No test leaves the computer or reads the user's `.ssh` folder. `NoAgent` points
`SSH_AUTH_SOCK` at an agent that does not exist before the first test runs.

| Tests | Host | Runs on |
|---|---|---|
| `Contract/*` | `ManagedHost`: Microsoft.DevTunnels.Ssh in the test process | All platforms |
| `OpenSsh/*` | `OpenSshHost`: the system's `sshd` with its own configuration and keys | Linux and macOS with `sshd` installed; skipped elsewhere |
| `OpenSsh/KnownHostsNameTests` | None: the system's `ssh-keygen` | All platforms that have it |
| `OpenSsh/KerberosTests` | A realm and an `sshd` in a container: `test/kerberos/run.sh` | Linux with Docker; skipped without the script |
| `Servers/*` | Eight builds of OpenSSH, Dropbear and Apache MINA SSHD in containers: `scripts/ssh-interop.sh` | Linux with Docker; skipped without the script |
| `Servers/WindowsServerTests` | `sshd.exe` of Windows: `Servers/windows-server.ps1` | Windows; skipped without the script |
| `Client/*` | None: published answers, recordings, a host the test plays. `ManagedHostTests` uses `ManagedHost` | All platforms |
| The others | None | All platforms |

The classes in `Contract` use only `ISshConnector`. `SshConnectorTests.cs` runs them against a `Subject`, so another
client can take the same tests.

## ManagedHost

The server library offers AES-GCM only where its `Aes256Gcm.IsAvailable` is true. On macOS it has only two CBC and CTR
ciphers. Start a server with `CreateHost`: the test skips, with that reason, when the client under test shares none.

The server library lacks these, so the fixture or the OpenSSH tests cover them:

- A hybrid key exchange, Ed25519 and Curve25519: only the OpenSSH tests.
- Error text, banners and window-size requests: `HostMessages`.
- A tunnel that refuses a target or ends one direction: `HostTunnels`.
- New keys that the client asks for. With `NewKeysAfter` the server asks for them itself.
- A right count of the client's window. When the client grants more while the server sends, the server can stop for ever
  or send too much. A test lets it send at most `ManagedHost.MostOutput` on a channel; longer transfers are in
  `LongTransferTests`, whose host is `HostEcho`.

## OpenSshHost

- The tests skip on Windows, where `sshd` runs only as a service, and for an account without a name.
- Each login runs `NeutralShell`: a forced command that starts `/bin/sh` with an
  empty environment, a home folder of the test and no history. A new test gets it
  without any code. The end of a host fails the test when a login ran anything else.
- `sshd` ends with the test process, also when that is killed.
- On another person's computer ask first: the tests log in to that account through an `sshd` on loopback.
- A `NOTICE` in the test's output says that a shell history or similar file in the account's home folder changed.
  Other programs of the account write there too, so this is no failure.
- `QPORTICO_TRANSFER_MB` raises the 20 MB that `OpenSshTests` sends. Set `QPORTICO_TEST_WAIT_SECONDS` with it: a test
  may take four times that.

To run the classes in `OpenSsh` against another OpenSSH release, mount the build output of the tests in a container
with that release and .NET 10, without a network, and run
`dotnet QPortico.Ssh.Tests.dll -namespace QPortico.Ssh.Tests.OpenSsh`.

## Other servers

```sh
scripts/ssh-interop.sh                        # everything, 100 MB for each transfer
scripts/ssh-interop.sh -method '*tunnel*'     # arguments go to the test runner
```

The script builds the tests and the servers of `test/Servers/Dockerfile`, and runs `test/Servers` in containers that
share a loopback address and have no other network. The gate does not run it. Run it after a change to the wire
format, the algorithms, the login or the channels. The first run downloads images, packages and the sources of
Dropbear, whose checksums it verifies.

- `InteropServer.All` has the algorithms each server must agree on. The [README](README.md#other-servers) has the same table.
- The servers ask for new keys after 5 MB.
- `QPORTICO_TRANSFER_MB` and `QPORTICO_TEST_WAIT_SECONDS` work here too.
- When a test fails, the script prints the servers' logs. Try the same with `ssh` before you change the client.

### The server of Windows

`WindowsServerTests` runs the client against the OpenSSH server that Windows offers as an optional feature. In Windows
PowerShell as an administrator, with the account that runs the tests as `whoami` prints it:

```powershell
powershell -ExecutionPolicy Bypass -File qportico-ssh\test\Servers\windows-server.ps1 start C:\qportico-test COMPUTER\name
```

Then in a window of that account:

```powershell
$env:QPORTICO_WINDOWS_SSHD = 'C:\qportico-test\client'
$env:QPORTICO_TRANSFER_MB = 100
dotnet qportico-ssh\test\bin\Release\net10.0\QPortico.Ssh.Tests.dll -class '*WindowsServerTests'
```

Afterwards run the script with `remove C:\qportico-test` as an administrator. It ends the service and deletes the test
account, its profile and the folder. Windows can hold the profile for longer. The script then disables the account and
says so: restart Windows and run `remove` again.

- The server listens on 127.0.0.1 at a free port. The script makes no firewall rule and does not change an installed server.
- The default shell of OpenSSH must be `cmd`, which it is unless `DefaultShell` is set in the registry.
- Run one copy of the tests at a time: the test of a server that hangs up ends every connection of the account.

## Files

`PemFiles` makes the older key files as the tests run, and `EcFiles` ECDSA files with a fixed private number. A test with
a new key does not show how a number with a leading zero is read.

These keys were made for the tests. The passphrase of the encrypted ones is `mock-passphrase`:

| File in `data` | Holds |
|---|---|
| `encrypted.key` | An encrypted key |
| `explicit` | ECDSA keys with the numbers of the curve in place of its name, by OpenSSL 3.0 (`-param_enc explicit`) |
| `unequal-factors.pem` | An RSA key with factors of two lengths |

## Known answers

`data/vectors` has parts of published test vectors. `vectors.py` made them and names the commits.
The licenses are in `NOTICE`. The tests need no network.

`rsa_sizes.json` in the same folder is ours, made by `rsa_sizes.py`. Windows generates RSA keys in steps of 64 bits only,
so a test must not ask for another size.

| Class | Published answers | Without them |
|---|---|---|
| `Curve25519`, `NistEcdh` | Wycheproof | |
| `MlKem768` | Wycheproof | |
| `Sntrup761` | None with clear terms | The recordings |
| `HybridKem` | RFC 9941 Appendix A, for joining the secrets | The whole exchange: the recordings |
| `ModpDh` | Public values of group 14: NIST ACVP. The primes: RFC 2409 and 3526 | The shared secret and the other groups: compared with .NET's `BigInteger` |
| `KeyDerivation` | NIST ACVP | The exchange hash: compared with one built by hand |
| `ChaChaCipher` | draft-ietf-sshm-chacha20-poly1305 Appendix A | |
| `AesCounter` | NIST SP 800-38A | |
| `GcmCipher`, `CtrHmacCipher` | The system's AES-GCM and HMAC: Wycheproof | Whole packets: compared with BouncyCastle, and the recordings |
| `CbcHmacCipher` | AES: NIST SP 800-38A | 3DES and whole packets: compared with BouncyCastle, and the recordings |
| `PublicKey`, `Signatures` | Wycheproof: Ed25519, ECDSA on the three curves, RSA of 2048 bits with SHA-256 and 4096 with SHA-512 | RSA with SHA-1: signatures and wrong paddings made here, and the recordings |
| `Certificate`, `CertificateCheck` | The example of draft-ietf-sshm-cert-03 | `data/certificates.txt`, made by `ssh-keygen` |
| `BcryptPbkdf`, `OpenSshKey` | None | Files by `ssh-keygen`. The start values of Blowfish: computed from pi |
| `Pkcs8Key`, `LegacyPemKey` | None | Files by `openssl` |
| `PpkKey` | None | Files by `puttygen` |
| `Argon2` | RFC 9106 | Every variant, version and form, up to 64 lanes: compared with BouncyCastle |
| `Blake2b` | RFC 7693 | Every length up to 400 bytes: compared with BouncyCastle |
| `Ed25519PrivateKey` | RFC 8032 | |
| `SecretNumber` | None | Compared with .NET's `BigInteger` |

## Key files

`key_files.py` made `key_files.json` (`ssh-keygen`), `pem_files.json` and `rsa_keys.json` (OpenSSL) in
`data/vectors`; `ppk_files.json` is by `puttygen`. They hold keys made for these tests, which open nothing, with their
passphrases. Run `puttygen` in a container: it writes a `.putty` folder in the home folder.

- Write a key file with `KeyFiles.Write` into a `TemporaryFolder`, which makes it owner-only. Any other key file can add
  a warning about other readers to the login.
- `SecretWatch` keeps the arrays of the secrets a thread makes, to look at the bytes after the program let
  go of them. `WatchedMemory` does so for the buffers of Argon2.
- `SteadyFile.PartRead` runs after each part of a file was read. A test changes the file there, so nothing
  depends on timing.
- `KeyMemoryTests` searches the whole memory of a process that has used keys, on Linux only. It finds what stays for
  good. A copy of a kind the README does not list fails it. Never list a copy by its number: give its `Needle` an
  `Owner`, which tells it by its place.
- `LibraryCopyTests` compares the arrays and strings with a secret with those the libraries leave alone. It also finds
  a short-lived `ToArray()`.
- A new key format goes into `KeyMemoryFiles.Formats` and `OtherForms`, a new library call into `UseLibraries`.
- Fix the first byte of random bytes that go into an ASN.1 number. `AsnWriter.WriteInteger` refuses 00 and FF before a
  byte with the same top bit, once in 256 runs.

## Recordings

`data/exchanges` has 13 connections to OpenSSH 9.6 and 10.6, from the version line to the accepted
login service, with the private keys and random bytes we used. Every algorithm we offer is in one, the weak
ones included. `RecordedExchangeTests` plays them again, so a system without `sshd` is tested against OpenSSH too.

To make new ones, for example after a change of the offers:

1. Start a throwaway `sshd` that listens on loopback only, with an Ed25519, an RSA and three ECDSA
   keys, `KexAlgorithms +diffie-hellman-group14-sha256,diffie-hellman-group16-sha512` and, from
   OpenSSH 9.8 on, `PerSourcePenalties no`. For the weak ones add the lines of `WeakServer`.
2. Set `QPORTICO_SSH_PORT` to its port and `QPORTICO_SSH_RECORD` to an empty folder. Without the
   port, the system's own `sshd` is used.
3. Run `ExchangeTests`. It writes a file for each key exchange the host has.
4. Copy the files to `data/exchanges`. Keep files from an older and from a newer release.

With `QPORTICO_SSH_PORT` alone, `ExchangeTests` checks that server, which must have every algorithm
but the weak ones.

## Weak algorithms

`OpenSsh/WeakExchangeTests` sets the system's `sshd` up for each weak algorithm it has, and skips with the names of the
others. On Windows only the recordings and `ManagedHost`, which has `aes256-cbc`, show them against another
implementation.

## ScriptedHost

`ScriptedHost` plays the host over a `DuplexStream` in memory, one step for each call. It uses our
own encoding and ciphers, so it cannot find an error both sides share; the recordings do.

- `OpenLink` is a connection to it on which the login has ended.
- `room: 1` makes a write wait until the other end has read the one before, like a full socket.
- `ManualTime.DueIn` ends when a timer is set that fires after exactly that time. Wait for it before `Advance`:
  a flow that has not set its timer yet would miss the step.
- Wait for a flow with `Beside(playing)`, or for several with `Extensions.Together`. A flow that nobody
  waits for hides its failure, and the test then shows only a timeout.

## Channels

- `ChannelScene` is a `Connection` to a `ScriptedHost`, with the host's messages about channels.
- Add a new breach of the rules to the list in `ChannelRuleTests`, and a new reason for the end to
  `ConnectionEndTests`, which checks every kind of wait with it.
- `LingeringStream` and `HeldStream` hold the end of a read or write until the test releases it.

## Tunnels

- `HostTunnel` has the messages of a host that listens for the client. `FakeTarget` is where the tunnel connects
  to on this computer, and `FakeLink` one side that sends, ends and fails when the test says so.
- `LocalEntrancesTests` gives `LocalEntrances` its look-up, the addresses of the computer and its sockets, so no test
  needs DNS. `FakeEntrance` is an address without a socket.
- Call `IPv6.SkipWhereMissing` in a test that uses `::1`: many containers have no IPv6.
- A test that uses an address again after it was closed belongs to the collection `AddressReuseTests` and takes its port
  from `UnusedPort`. A program that another test starts has the sockets of the test process open for a moment.
- To reset a connection, set `LingerState` and close the socket. `TcpClient.Dispose` shuts it down first, which the
  other side sees as an end in order.
- To check for a reset, let the client wait in a read (`TunnelClient.ResetAsync`). A socket that is closed with unread
  data sends a reset in any case, so such a test passes without the abort.
- `TunnelClient.ReplaceAsync` connects to a full tunnel and moves the clock until a connection gives way.

## Logins

- `LoginScene` runs one login against `ScriptedHost`, one message for each call. `FailAsync` also asserts
  that the client sent nothing more.
- `scene.Watch()` keeps the array of every secret the login makes. Look at the bytes after the login has ended.
- `ScriptedAgent` plays an agent in memory; `OpenSsh/AgentTests` runs a real one in the test's folder. No test uses the
  user's agent.

## Programs that connect

- `TestProgram` in `qportico-core/test/Support` is the test assembly itself, started with a mark. It prints what it got,
  relays to a port, or misbehaves in one of several ways. Use it in place of a tool of the system. Give it the text of an
  error through `TestProgram.Hidden`: QPortico masks arguments in the errors.
- `ProgramRunTests` checks after every test that each program has ended and its pipes are closed.
- `OpenSsh/ProxyCommandTests` logs in to a real `sshd` through a relay, also as the first of two hosts.

## Agent forwarding

- `ForwardingScene` plays the host and `ScriptedAgent` the user's agents. `AgentMessages` has the requests and
  the data to sign.
- `OpenSsh/ForwardingTests` and `AgentRouteTests` run `ssh-add`, `ssh` and `ssh-keygen` through real `sshd` processes.
  Both skip from OpenSSH 10.1: its server puts the socket into the account's home folder.

## Kerberos

`KerberosLoginTests` play the tickets and the host. `ScriptedKerberos` is the default of every `LoginScene`, so no
test uses the user's tickets.

`kerberos/run.sh` runs `KerberosTests` against MIT Kerberos and `sshd`, in a container without a network. Build the tests
first. The gate does not run it. Run it after a change in `Client.Kerberos` or `KerberosLogin`: only a real `sshd` shows
which settings it takes.

## Proxies

- `Talk` puts a proxy's whole answer and the host's first bytes into the stream before the request. `ProxyDialerTests`
  play the proxy one connection after the other, and `TestProxy` is one on a loopback port.
- The second example of RFC 7616 has wrong values, for a SHA-512 cut to 256 bits. Do not correct `HttpDigestTests` by it.
- The tests of TLS use certificates of a `MockAuthority`, which only `TlsClient.Policy` of the test trusts. Do not put
  one into a store of the system.
- Do not use `SslStream` as a server: Windows writes its key to a file of the account, and the file can stay.
  `MockAuthority.Serve` makes a `MockTlsServer` instead.

## Known hosts

- `HostKeyVerdictTests` has the rows in their order and tries each pair in one file and in two. Add a new
  row to its list.
- `WatchedFiles` runs a step right before a known-hosts file is opened: another program's write that no
  timing could hit.
- `KnownHostsNameTests` compares names with `ssh-keygen -H` and `-F`. Always pass `-f`: without it the
  program uses the account's own file.
- `OpenSsh/KnownHostsComparisonTests` has the verdict of `ssh` 9.6 beside ours for the same server and file. A case
  where the two differ has to be a decision, not an accident.
- A new setting that changes the check gets a case in `HostKeySettingsTests` that shows that a revoked or changed key
  is still refused.

## Certificates

`data/certificates.txt` has 36 certificates by `ssh-keygen` 9.6, one a line: a name, the type and the Base64 text.
Their private keys are gone.

- `MockCertificate` builds a certificate with any field wrong, and signs it, so that only the form or the check
  under test can refuse it.
- `CertificateCheckTests` has each check alone and with all later ones failing too. Add a new check to its list.
- `OpenSsh/CertificateTests` logs in to the system's `sshd` with certificates for the host and the user.

## Random damage

The classes named `*FuzzTests` damage messages, packets, certificates and proxy answers, or send valid messages in any
order; `HostServiceTests`, `KnownHostsLineTests`, `IdentificationTests`, `PacketTests` and `KeyTextTests` have such cases
too. They take `QPORTICO_FUZZ_CASES` (100,000) and `QPORTICO_FUZZ_SEED` through `Mutator`; a class whose cases are slow
runs a part of the number. A failure names its seed and case.

A run of `ChannelFuzzTests` has the seed and its number together. To repeat one, set `QPORTICO_FUZZ_SEED` to the seed
it names and `QPORTICO_FUZZ_CASES` to 650.

## Cleared secrets

`SecretTests` follows each `Secret` its thread makes, through `Secret.Made`, and fails when a method
leaves one uncleared. `ClearingTests` has what is no `Secret`.
