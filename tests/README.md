# Tests

Essentials has these checks. The unit, region, static and Docker checks run on any machine that can build the plugin; the in-game suite also needs the game client and the Remote/DirectTransport workspaces.

| Kind | Where | Needs | Run |
|---|---|---|---|
| Unit tests | `tests/Essentials.Tests` | Dedicated Server and Magnetar assemblies | `dotnet test tests/Essentials.Tests/Essentials.Tests.csproj` |
| Region geometry tests | `tests/regions` | Dedicated Server assemblies | `dotnet test tests/regions/Regions.Tests.csproj` |
| Static checks | `scripts/static_checks.py` | Python 3.12 | `python scripts/static_checks.py` |
| Command reference check | `tests/test_commands_doc.py` | Python 3.12 and pytest | `uv run pytest` |
| Shell lint | every `*.sh` and `tests/docker/scripts/e2e-prepare` | `shellcheck`, or Docker | `bash scripts/shellcheck.sh` |
| Docker end-to-end suite | `tests/e2e`, `tests/e2e/ui`, `tests/docker` | Docker with Linux containers, nothing else | `./tests/docker/run.ps1` or `bash tests/docker/run.sh` |
| In-game suite | `tests/in-game` | A game client, the `se` workspace, Remote and DirectTransport | `uv run pytest tests/in-game -n 6` |
| Ship fixer links | `tests/in-game/test_shipfixer_links.py` | As above, without a game client | `uv run pytest tests/in-game/test_shipfixer_links.py` |
| Ship fixer on stuck ships | `tests/in-game/test_shipfixer_stuck.py` | As above, without a game client | `uv run pytest tests/in-game/test_shipfixer_stuck.py` |
| Ship fixer on a cluster | `tests/cluster/fixship_scenario.py` | A `cluster` checkout with its test bench set up | `python tests/cluster/fixship_scenario.py <cluster checkout>` with the bench's virtualenv |
| `!ess entities refresh` next to a large base, with network delay | `tests/cluster/refresh_scenario.py` | The same, and `tc` (Linux only) | `unshare -rn python tests/cluster/refresh_scenario.py <cluster checkout>` with the bench's virtualenv. The plugins must be in the bench's cache: the namespace has no internet |

`scripts/test.ps1` (Windows) and `scripts/test.sh` (Linux) lint the shell scripts, build the
solution and run the unit tests, the region tests and the static checks.

The shell lint is `shellcheck` from `PATH` when it is installed; otherwise the public image
`koalaman/shellcheck-alpine:v0.11.0` through Docker (`docker run --rm -v <repo>:/mnt -w /mnt ...
shellcheck <files>`); otherwise a warning that the lint was skipped, never a silent pass.
`scripts/shellcheck.sh` does this for `test.sh`, and `test.ps1` has the same steps in PowerShell.
The `static` job of `.github/workflows/ci.yml` runs `scripts/shellcheck.sh` with the `shellcheck`
that `ubuntu-latest` has installed. The files are every `*.sh` of the repository plus the
extensionless `tests/docker/scripts/e2e-prepare`; a new extensionless shell script goes into the
`extensionless` list of `scripts/shellcheck.sh` and into `$ExtensionlessShellScripts` of
`scripts/test.ps1`.

## Prerequisites

The build finds the Space Engineers Dedicated Server and Magnetar on its own, or reads their
folders from `Directory.Build.props.user` (`setup.py` writes it). The Quasar UI projects also need
`Quasar.Plugin.Abstractions` and `Quasar.Ui.Abstractions`: they look for them under
`../quasar` beside the repository, and the `QuasarPluginAbstractionsProject` /
`QuasarUiAbstractionsProject` (projects) or their `*Assembly` DLL overrides in
`Directory.Build.props.user` point at another copy. The unit tests read `PluginSdk.dll`
from `$(Magnetar)/Libraries/MagnetarInterim` (net10) and `MagnetarLegacy` (net48).

The Quasar tests run on net10 only; the server tests run on both targets. net48 runs on Windows only.

## What the static checks guard

- every command that needs Moderator or higher is under `!ess admin`, and every command under it
  needs Moderator or higher;
- every command is under the one `ess` root, with no alias attribute;
- `Docs/Commands.md` is exactly what the source generates (`python -m tests.generate_commands_doc`);
- the command counts in the README match the source;
- no webhook code, no `async void`, no blocking `Task.Wait` and no machine path in the shipped source.

## Docker end-to-end suite

`tests/docker` runs Essentials on a real headless Dedicated Server in Docker: Quasar supervises a
real Magnetar and the Dedicated Server, Magnetar compiles the plugin from source, and the Python
tests in `tests/e2e` call Quasar over HTTP and run commands as the server console. A helper plugin
(`tests/docker/helper`) spawns grids from blueprints and creates NPC identities, factions and bank
accounts through server APIs, so the tests assert on the world through `!e2e dump ...` and on the
command replies. Docker is the only thing to install. See [docker/README.md](docker/README.md) for
what the first run downloads, the flags, the volumes and what stays manual.

Every run tests the newest published Quasar and Magnetar (the images are pulled and the Quasar source
is cloned from GitHub for the Essentials Quasar plugin); `QUASAR_VERSION`, `MAGNETAR_VERSION` and
`QUASAR_REF` pin them, `-NoPull` / `--no-pull` builds from what is installed. The world is a template
of the Dedicated Server's own `Content/CustomWorlds` (`E2E_WORLD`, `Empty World` by default, with a
fixed fallback order). Before Quasar starts, `e2e-prepare` compiles the helper and the Essentials
server plugin with `dotnet build`, so a compile error stops the run with the compiler's message.

The same runner also runs a browser layer, `tests/e2e/ui`: Playwright and axe-core drive the Essentials
page of Quasar (`/essentials-test`) in a headless Chromium inside the runner container, through its
real workflows (config editor, profiles, auto commands, presets, permissions, Discord settings, homes,
sim speed, commands, keyboard use), take screenshots at three window sizes and run axe on every tab
and dialog. That layer only drives a web page in the container: it opens no window on your desktop.
Its tests are marked `ui`; `-NoUi` / `--no-ui` skips them. The Playwright image is large, but the
full run, browser tests included, is verified and passes in Docker.

It is not part of `./scripts/test.ps1`, and a plain `uv run pytest` skips it (`tests/e2e`, with the
browser tests, is ignored in `pyproject.toml`). See [docker/README.md](docker/README.md) for the
flags, what the run downloads, the volumes and what stays manual.

The Docker suite does not drive a game client: commands run as the server console through
Quasar's `chat.command.run` and Essentials' `commands.run`, and `!e2e as` hands a made-up caller
to the command dispatcher inside the server. The in-game suite in `tests/in-game` does drive two
headless game clients through the Remote plugin; it needs the `se` workspace and is run
explicitly, and its tests are still being ported to the merged `!ess` command surface (see its
README). Behaviour that needs a player's own character (looking at a grid, sitting in a cockpit,
setting or using a home, teleporting) is still checked by hand on a test server.
`tests/test-identity` describes the test build that runs next to a production install without
sharing its ids, routes or data.
