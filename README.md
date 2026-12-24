<picture>
  <source media="(prefers-color-scheme: dark)" srcset="qportico-dist/src/icons/qportico.svg">
  <img src="qportico-dist/src/icons/qportico-light.svg" alt="QPortico logo" width="96" height="96">
</picture>

# QPortico

[![CI](https://github.com/ajdailey/qportico/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ajdailey/qportico/actions/workflows/ci.yml)
[![Coverage](https://raw.githubusercontent.com/ajdailey/qportico/badges/coverage.svg)](https://github.com/ajdailey/qportico/actions/workflows/ci.yml?query=branch%3Amain)
[![CodeQL](https://github.com/ajdailey/qportico/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/ajdailey/qportico/security/code-scanning)
[![License](https://img.shields.io/github/license/ajdailey/qportico)](LICENSE)

QPortico is a free, open-source terminal and remote connection manager for
Windows, macOS and Linux. It is in early development: the program opens its
main window and does not connect to a host yet.

QPortico needs no account and has no telemetry. It makes no network calls on
its own.

## Command line

```text
qportico [options]
```

| Option | Effect |
|---|---|
| `-h`, `--help` | Show the options and exit |
| `-v`, `--version` | Show the version and exit |
| `-d`, `--debug <level>` | Log to standard error at this level |
| `-l`, `--log` | Write the debug log file for this run |
| `--settings <dir>` | Keep the settings in this folder |

QPortico exits with status 2 when it does not accept the command line.

## Building

Build with the .NET SDK version in `global.json`. On Linux, run the checks
under a virtual display:

```sh
xvfb-run -a -s "-screen 0 1280x1024x24 -noreset" scripts/check.sh
```

[docs/building.md](docs/building.md) covers formatting, coverage, bundles and
the container build; [docs/ci.md](docs/ci.md) covers the CI jobs.

## Targets

| Target | .NET runtime identifier |
|---|---|
| linux-x86_64 | `linux-x64` |
| linux-aarch64 | `linux-arm64` |
| windows-x86_64 | `win-x64` |
| windows-aarch64 | `win-arm64` |
| macos-x86_64 | `osx-x64` |
| macos-aarch64 | `osx-arm64` |

Each bundle carries the .NET runtime, so it needs no installed .NET.

## Layout

| Path | Contents |
|---|---|
| `qportico-core/` | Settings folder rules, operating system seam, background workers, logs, key exchange classification; no Avalonia |
| `qportico-app/` | Command line, commands, settings, controllers, view contracts, user-facing text; no Avalonia |
| `qportico-ui-avalonia/` | Avalonia views and the UI thread dispatcher |
| `qportico-launcher/` | Entry point, composition, architecture tests |
| `qportico-dist/` | Application icon sources |
| `docker/`, `compose.yaml`, `scripts/` | The gate, bundles and the container build |
| `.github/` | The `ci` and `codeql` workflows, the scripts their steps run, Dependabot configuration |
| `tools/icons.sh` | Renders the application icon from `qportico-dist/src/icons/*.svg` |

## Documents

| Document | Covers |
|---|---|
| [`docs/user-guide.md`](docs/user-guide.md) | Options, themes, settings folder, logs, reporting an issue |
| `<module>/README.md` | The module's contents and contracts |
| [`qportico-launcher/docs/architecture-rules.md`](qportico-launcher/docs/architecture-rules.md) | The architecture rules and their reasons |
| [`docs/building.md`](docs/building.md) | Build commands, formatting, coverage, bundles, container build |
| [`docs/ci.md`](docs/ci.md) | CI jobs and targets, coverage badge |
| [`SECURITY.md`](SECURITY.md) | Reporting a security problem privately |
| [`LICENSE`](LICENSE), [`NOTICE`](NOTICE) | The Apache License 2.0; licenses of shipped components |
