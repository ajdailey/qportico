# Building

QPortico builds with the .NET SDK version pinned in `global.json`; another
version fails the gate. CI jobs are in [ci.md](ci.md).

## The gate

`scripts/check.sh` runs, in order:

1. `dotnet restore --locked-mode`, which fails when a `packages.lock.json` does
   not match the project files.
2. `dotnet csharpier check .`
3. `scripts/check-text.sh`, which fails when a view holds user-facing text
   instead of reading it from `Messages.resx`.
4. On Linux, `scripts/check-semgrep.sh`: the [Semgrep rules](#semgrep-rules).
5. A Release build. Compiler, analyzer and code style warnings are errors.
6. Every test, the [architecture rules](../qportico-launcher/docs/architecture-rules.md)
   included. A coverage run starts with those rules, because the coverage
   collector adds its own code to the assemblies.

The view tests use Avalonia's headless platform and need no display. On a slow
host, set `QPORTICO_TEST_WAIT_SECONDS` to raise the 30 s a test waits for an
event.

A test that runs four times as long, 120 s by default, hangs. `HangWatchdog` then
prints `HANG:` with the name of the test and ends the test process, so the run
fails. The report of `dotnet test` can take another minute.

Every test project compiles the files in `qportico-core/test/Support/`. Use these in a new test:

| Class | Task |
|---|---|
| `TemporaryFolder` | A folder that is deleted after the test |
| `Wait` | Waits for an effect that raises no event, with the shared limit |
| `SpecialFiles` | Makes files that are no regular ones, such as a pipe |
| `PassThroughTraits` | The running system with a part changed |
| `ChildTest` | Runs a test or program in its own process, with 90 s to its end. A failure shows its output. `Temporary` puts its temporary files into the folder of the test |
| `ChildProcess` | Runs a program beside the test |
| `HeldFiles` | After the end of a child, waits on Windows until its files are free. On Linux and macOS a held file fails the test at once |

These commands are for a change of the code or the packages:

| Command | Does |
|---|---|
| `dotnet csharpier format .` | Formats every C# and XML project file; run `dotnet tool restore` once first |
| `dotnet restore QPortico.slnx --force-evaluate` | Rewrites the lock files after a package change |
| `COVERAGE=1 scripts/check.sh` | The gate, plus an HTML and Cobertura coverage report in `dist/coverage/` |

`FullDriveTests` saves on a drive that is really full. It is skipped unless
`QPORTICO_TEST_SMALL_DRIVE` names a folder on a drive of at most 1 GiB, which it fills:

| System | A small drive |
|---|---|
| Linux | `mount -t tmpfs -o size=16m tmpfs <folder>` as root, or `docker run --tmpfs` |
| macOS | `hdiutil create -size 64m -fs APFS -volname small small.dmg`, then `hdiutil attach small.dmg` |
| Windows | A virtual drive (VHDX) of 64 MB with NTFS |

`OpenDriveTests` has one test for a real drive that stores no access rights. It is skipped unless
`QPORTICO_TEST_OPEN_DRIVE` names a folder on one:

| System | A drive without access rights |
|---|---|
| Linux | As root: `mount -o loop,uid=<your number> fat.img <folder>` for an image from `mkfs.vfat` |
| macOS | `hdiutil create -size 64m -fs "MS-DOS FAT32" -volname OPEN open.dmg`, then `hdiutil attach open.dmg` |

On Windows, the tests of tunnels that listen at every address are skipped unless `QPORTICO_TEST_ALL_ADDRESSES` is `1`.
Windows then asks whether to allow the test program through its firewall. CI sets the variable.

The .NET SDK and Avalonia's build package report each build to their vendors.
The scripts, the container and CI turn that off. For a build started by hand, set
`DOTNET_CLI_TELEMETRY_OPTOUT=1` and `AVALONIA_TELEMETRY_OPTOUT=1`.

## Semgrep rules

`.semgrep/` holds one rule for each file, `<rule>.yaml`, with its test cases beside
it. `scripts/check-semgrep.sh` runs the test cases, checks that a `nosemgrep`
comment hides nothing, and scans every C#, shell and Python file. It fails on a
finding, on a file Semgrep cannot read and on a rule that runs into its time
limit. The scan opens no network connection.

| Rule | Finds |
|---|---|
| `child-path` | A path put together from a name that is not a constant |
| `process-shell` | A process started through a shell or with one command string |
| `accept-all` | A certificate, host key or signature check that always succeeds |
| `regex-limit` | A fixed regular expression without `NonBacktracking` or a time limit; any other one without a time limit, or with `NonBacktracking` |
| `secret-compare` | A secret, tag or fingerprint compared by a call that stops early |
| `secret-text` | A secret in a log, an exception or a text |
| `silent-catch` | A `catch` that hides a failure without a comment that says why |
| `shared-temp` | A temporary file outside a folder of ours |
| `open-create` | A file created through a link or with default permissions |
| `unsafe-parse` | XML or serialized data that can name a file, an address or a type |
| `suppression-reason` | An analyzer warning suppressed without a reason or for a whole project |
| `shell-safety`, `shell-temp`, `python-safety` | The same mistakes in scripts |

- A finding is repaired. An exception is a change of the rule, with a test case.
- Semgrep cannot read the pattern `is var (a, b)`. Write `is (var a, var b)`.
- The rules read text, so one platform's result holds for all. Semgrep has no build
  for macOS on x86_64 or Windows on ARM64, and the step is skipped off Linux.
- `scripts/install-tools.sh DIR` installs the pinned version on Linux; put `DIR` on
  `PATH`. It needs Python 3 with `venv`.
- To change the version, edit `scripts/tools.env` and regenerate
  `scripts/semgrep-requirements.txt` with the command in it.

## Bundles

`scripts/publish.sh` writes a self-contained bundle for each of the six targets
to `dist/bundle/<target>/`. Name targets to build only those:

```sh
scripts/publish.sh linux-x86_64 windows-aarch64
```

Any host publishes every target. The bundles are unsigned.

`.github/scripts/check-bundle.sh <target>` (Linux and macOS) and
`check-bundle.ps1 <target>` (Windows) start a bundle on its own platform and
check that it opens.

## Container build

`scripts/container.sh` (Linux and WSL) and `scripts/container.bat` (Windows)
run the same scripts in the image `docker/Dockerfile` defines. They need Docker
or Podman with compose, and no .NET SDK.

| Command | Runs |
|---|---|
| `scripts/container.sh` | The gate, then all six bundles into `dist/` |
| `scripts/container.sh check` | The gate, stopped after 90 minutes with exit status 124 |
| `scripts/container.sh shell` | A shell in the build image |

Add `--rebuild` before the command after a change to `docker/Dockerfile`,
`scripts/install-tools.sh`, `scripts/tools.env` or `scripts/semgrep-requirements.txt`.

## Icons

`tools/icons.sh` renders the PNG, `.ico` and `.icns` files from
`qportico-dist/src/icons/qportico.svg` and `qportico-light.svg`, and the 16 pixel size from
`qportico-16.svg` and `qportico-light-16.svg`. It needs `icotool` (icoutils) and Python 3 with
Pillow, PyGObject and the SVG loader of librsvg. The build uses the committed files. The script
stops when a picture lacks the green ring: some renderers leave out strokes without an error.
