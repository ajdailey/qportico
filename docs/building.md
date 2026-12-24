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
4. A Release build. Compiler, analyzer and code style warnings are errors.
5. Every test, the [architecture rules](../qportico-launcher/docs/architecture-rules.md)
   included. A coverage run starts with those rules, because the coverage
   collector adds its own code to the assemblies.

The view tests use Avalonia's headless platform and need no display. On a slow
host, set `QPORTICO_TEST_WAIT_SECONDS` to raise the 30 s a test waits for an
event.

| Command | Does |
|---|---|
| `dotnet csharpier format .` | Formats every C# and XML project file; run `dotnet tool restore` once first |
| `dotnet restore QPortico.slnx --force-evaluate` | Rewrites the lock files after a package change |
| `COVERAGE=1 scripts/check.sh` | The gate, plus an HTML and Cobertura coverage report in `dist/coverage/` |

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

Add `--rebuild` before the command after a change to `docker/Dockerfile`.

## Icons

`tools/icons.sh` renders the PNG, `.ico` and `.icns` files from
`qportico-dist/src/icons/qportico.svg` and `qportico-light.svg`. It needs
ImageMagick 6 and Python 3 with Pillow. The build uses the committed files.
