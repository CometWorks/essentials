# Docker end-to-end suite

This suite runs Essentials on a real, headless Space Engineers Dedicated Server in Docker and checks
what the commands do to a world, through the doors an administrator has: Quasar's HTTP API, the server
console, and the Essentials page of Quasar in a headless browser (Playwright and axe). It complements
the unit tests; it does not replace a look at the plugin on a test server.

**Status: verified.** The full suite - the server operations and the browser layer - passes on
the current branch (538 tests against Quasar 1.8.15 and Magnetar 2.4.3.16 in the last full run).
A run leaves `artifacts/e2e` with the logs, screenshots and axe reports; the sections below
explain what it covers and what stays manual.

## What it never does

Nothing here automates gameplay or drives a game client: there is no game client of any kind, no
simulated keyboard or mouse for a game, and no fake player that connects or acts like a human. What is
used instead:

- a headless Dedicated Server, started and supervised by Quasar, with Magnetar loading the plugins;
- grids spawned from blueprints, NPC identities, factions and bank accounts, created through server
  APIs by the helper plugin (`tests/docker/helper`);
- commands run as the server console through Quasar's `chat.command.run` or Essentials'
  `commands.run` operation (both with Owner rights);
- `!e2e as <identity> <level> <command>`, which hands a made-up caller (plain data: a fake Steam id,
  no character, nothing connects) to the command dispatcher inside the server;
- one headless Chromium **inside the runner container**, which opens the Essentials page of Quasar
  (`http://127.0.0.1:8080/essentials-test`) like an administrator's browser and clicks and types on
  that web page only. It opens no window on your desktop, takes no focus and sends nothing to your
  keyboard or mouse.

## What you need

Docker with Linux containers and the compose plugin. On Windows that is Docker Desktop in Linux
container mode; on Linux, Docker Engine. Nothing else is installed on the host: not .NET, not
Python, not SteamCMD, not a browser. The scripts check `docker version` and `docker compose version`
and stop with a pointer to https://docs.docker.com/get-docker/ when something is missing.

## Run it

```powershell
./tests/docker/run.ps1                       # Windows
./tests/docker/run.ps1 -Filter 'economy'     # only tests whose name matches (pytest -k)
./tests/docker/run.ps1 -NoUi                 # skip the browser tests (pytest -m "not ui")
./tests/docker/run.ps1 -Update               # install or update the Dedicated Server first
./tests/docker/run.ps1 -KeepData             # keep the world and data of the previous run
./tests/docker/run.ps1 -NoPull               # build from what is installed (offline use)
```

```sh
bash tests/docker/run.sh                     # Linux and macOS
bash tests/docker/run.sh --filter economy
bash tests/docker/run.sh --no-ui
bash tests/docker/run.sh --update
bash tests/docker/run.sh --keep-data
bash tests/docker/run.sh --no-pull
```

A run builds the images (fetching the newest Quasar and Magnetar, see below), removes the data volume
(unless `-KeepData`), fills the volumes (`e2e-prepare`), starts Quasar and the runner with
`docker compose up --abort-on-container-exit --exit-code-from tests`, copies the logs and
`docker compose down -t 180`. The script's exit code is the runner's. Logs and results are written to
`artifacts/e2e` (git-ignored):

| File | Content |
|---|---|
| `junit.xml` | pytest results |
| `prepare.log` | versions, SteamCMD, the world that was chosen, the compile check, seeding |
| `quasar-container.log`, `tests-container.log` | the containers' output |
| `logs/` | Quasar's logs, Magnetar's `info_*.log`, the Dedicated Server's logs, `supervisor-state.json` |
| `ui/` | per browser test: screenshots (`*.png`) and the full axe report of each state (`*.axe.json`) |

Nothing is published to the host: the runner container shares the Quasar container's network and
talks to it on its own loopback, where Quasar's trusted-network sign-in applies.

## Live preview of the Essentials page

To click through the page yourself, start Quasar from the same images and volumes without the test
runner. `compose.preview.yaml` publishes Quasar's UI on the host's loopback, port **8090** by default
(not 8080, so it does not collide with a Quasar installed on the same machine):

```powershell
./tests/docker/preview.ps1                   # rebuild from the working copy, prepare, start Quasar
./tests/docker/preview.ps1 -Fresh            # the same with a fresh world and the default config
./tests/docker/preview.ps1 -Port 8095        # another host port
./tests/docker/preview.ps1 -Stop             # stop and remove the containers (the volumes stay)
```

```sh
bash tests/docker/preview.sh [--port PORT] [--fresh] [--pull] [--stop]
```

Then open `http://127.0.0.1:8090/essentials-test`. Quasar runs in private LAN mode, so the browser's
requests, which arrive through Docker's bridge, get the trusted-network session with no sign-in. The
Dedicated Server needs a few minutes after the start before the page shows the server state. Run the
script again after a change to rebuild and restart. A test run (`run.ps1`) stops the preview, and the
preview stops a test run, because both use the same containers.

## Always the latest Quasar and Magnetar

The suite is meant to find breakage against what is published now, so a run **always tests the newest
Quasar and Magnetar**, whatever you have installed locally:

- the Quasar and Magnetar images are built from `ghcr.io/cometworks/quasar:latest` and
  `ghcr.io/cometworks/magnetar:latest`, and the run scripts build with `docker compose build --pull`,
  so the tags are fetched on every run (a local image that was never pulled does not hide a newer one);
- the Essentials Quasar plugin is compiled against the **Quasar source**, not against a DLL of the
  image: the Dockerfile has a build stage that does `git clone --depth 1
  https://github.com/CometWorks/quasar` and builds the plugin with the
  `QuasarPluginAbstractionsProject` and `QuasarUiAbstractionsProject` MSBuild properties pointing
  at those projects in that clone, so it always compiles against the contract. `QUASAR_REF`
  defaults to `auto`, which takes the tag `v<version>` of the Quasar image (read from its
  `release.json`), so the plugin is built against the libraries the running Quasar ships; a
  missing tag falls back to `main`, and `QUASAR_REF=main` compiles against the newest source.
  `QUASAR_FROM=local` (`-QuasarSource` / `QUASAR_SOURCE`) uses a local checkout for both the
  contract and the running Quasar instead.
  **The first run, and every run that pulls, clones from GitHub.** The run scripts pass a new
  `SOURCE_STAMP` each time so Docker does not reuse an old clone;
- Magnetar's `PluginSdk.dll` comes from the Magnetar image's install tree
  (`/opt/magnetar/Libraries/MagnetarInterim`), so Magnetar's source is not needed; Magnetar compiles
  the Essentials and helper sources itself when the server starts;
- the Quasar version that the plugin's manifest asks for (`quasar-plugin.json`: `quasarVersion`,
  `>=1.8.15`) is checked against the image's version in `/opt/quasar/release.json`. The build
  stops with `the Quasar image is X but Essentials needs Quasar >= Y` when the image is older;
  when the file is missing, the build prints a warning and skips the check. A source version that
  differs from the image's only produces a warning;
- the code under test is **your working copy**: the Essentials sources (`ServerPlugin`, `Shared`,
  `QuasarPlugin`, `Contracts`) and the helper are copied into the image from the checkout. Only the
  dependencies are fetched fresh.

To pin a version (to reproduce a failure, or to test an older release), set the environment variable
before the run script, and the image is built from it:

```sh
QUASAR_VERSION=1.8.15 MAGNETAR_VERSION=2.4.3.13 QUASAR_REF=v1.8.15 bash tests/docker/run.sh
```
```powershell
$env:QUASAR_VERSION = '1.8.15'; $env:MAGNETAR_VERSION = '2.4.3.13'; $env:QUASAR_REF = 'v1.8.15'
./tests/docker/run.ps1
```

`prepare.log` starts with the Quasar and Magnetar versions of the run, and the build output names the
Quasar source commit that was cloned. The Dedicated Server itself is whatever Steam serves;
`-Update` / `--update` moves it, and without that flag an installed one is used as it is. Use
`-NoPull` / `--no-pull` to build from what is installed (no pull, no new clone), for example offline.

## What the first run downloads

All of it is public and anonymous. Nothing needs a login, a token or a maintainer-private image.

| What | From | Size |
|---|---|---|
| The Space Engineers Dedicated Server, app 298740, by SteamCMD, into a volume | Steam | about 8 GB |
| Images: Quasar (the .NET 10 SDK image plus Quasar) and Magnetar, `debian:bookworm-slim` (for the clone), `node:22-bookworm-slim` (for axe-core) | `ghcr.io/cometworks/quasar`, `ghcr.io/cometworks/magnetar`, Docker Hub | large |
| The Playwright image `mcr.microsoft.com/playwright/python:v1.64.1-noble` (Chromium and its libraries) | Microsoft's container registry | large |
| The Quasar source (depth 1 clone, `QUASAR_REF`) | GitHub (`CometWorks/quasar`) | small |
| NuGet packages for the Essentials Quasar plugin (SimpleDiscordNet, ASP.NET Core components) at image build, and for the compile check of the Essentials server plugin (Harmony, Mono.Cecil) when the data is prepared | nuget.org | small |
| `pytest` and `playwright` (pip), `axe-core` (npm), at image build | PyPI, npm | small |
| SteamCMD's own update, on its first run | Steam | small |
| Magnetar Hub's plugin list and Magnetar's own compatibility plugins, when the server starts | GitHub (`CometWorks`) | small |

The Playwright version is pinned in `tests/e2e/Dockerfile` (`PLAYWRIGHT_VERSION`, also a variable of
the compose file) and is the version of both the image and the `playwright` package, which must be
the same: the image carries the browsers that exact version drives. **1.64.1** was picked because
PyPI lists it (uploaded 2026-10-22, requires Python 3.10 or newer) and Microsoft's registry lists the
tag `v1.64.1-noble`; newer releases existed when it was written (1.65.x), but were less than two
weeks old. `AXE_CORE_VERSION` (npm, default 4.10.2) is the axe-core whose `axe.min.js` is injected
into the page; it knows the `wcag22aa` tag. Pin others with `PLAYWRIGHT_VERSION` and
`AXE_CORE_VERSION` in the environment.

What is deliberately **not** downloaded or sent:

- Magnetar's release check is pointed at an address nothing listens on
  (`QUASAR_MAGNETAR_RELEASE_API_URL`), so Quasar keeps the Magnetar that came with the image;
- Quasar's updater is off (`QUASAR_UPDATES_ENABLED=false`, set by the image);
- the Dedicated Server update on launch is `Skip`;
- the MagnetarMod companion mod is not loaded (`disableImplicitMagnetarModLoad` in the server
  definition), so the Steam Workshop is not used;
- telemetry consent is never accepted: with no decision stored Quasar starts Magnetar with
  `-consent deny`, and `DOTNET_CLI_TELEMETRY_OPTOUT` is set in the images.

## The world

The server runs one world, `e2e`, copied from a template that the Dedicated Server itself ships in
`Content/CustomWorlds` (the owner's Torch install ships 18: Alien Planet, Alien System, Asteroid
Armory, Crashed Red Ship, Dead Drop Arena, Distant Moons, Earth Planet, Empty World, Green Station,
Home System, Lone Survivor, Mars Planet, Moon Base, Pertam Orbiter, Red Ship, Red Ship 2, Rival
Platforms, Star System).

- **`E2E_WORLD`** names the template, default **`Empty World`** (no planets, no voxels, no grids).
  Set it in the environment of the run script.
- After the Dedicated Server is installed, `e2e-prepare` checks that
  `<DS>/Content/CustomWorlds/$E2E_WORLD/Sandbox.sbc` exists. If it does not, it lists what the
  Dedicated Server ships and falls back, deterministically, to the first that exists of `Empty World`,
  `Lone Survivor`, `Red Ship`, `Green Station`, `Crashed Red Ship`, and then to the alphabetically
  first folder that holds a `Sandbox.sbc`. It logs which world it chose and why (look for `World:` in
  `prepare.log`). It stops only when the Dedicated Server ships no world at all. Worlds with planets
  or voxel maps (anything but `Empty World` here) can make tests that spawn grids in open space fail;
  the log says when the chosen world holds voxel maps.
- How the world reaches the server: Quasar's own world-template store is not needed. What Quasar's
  "Create From Template" does for a server is copy the template's world files, without the `Backup`
  folder, into a new folder of the server's saves path
  (`<data>/Magnetars/e2e/DedicatedServer/Saves/e2e`), which the server definition selects by name
  (`worldSaveName`). `e2e-prepare` does exactly that with the chosen world. A save needs a
  `Sandbox.sbc`, and Quasar rewrites its `Sandbox_config.sbc` on every start (skipping it with a
  warning when the file is missing; the log says if the chosen world has none).
- The helper's `!e2e clear` (and `!e2e reset`, which the tests run before every test) removes every
  grid and floating object of the world, whatever the template placed there, plus the identities,
  factions, bank accounts and safe zones that the helper created. Voxels, planets and what the
  template defines as factions or safe zones stay.

The config profile (`tests/docker/seed/profile.json.tmpl`) is offline, creative, with the economy on
and nothing that spawns by itself, and loads two plugins as Magnetar dev folders: Essentials with the
test identity (`tests/test-identity`, so ids, routes and data never collide with a production
install) and the helper. The helper is never listed in `Essentials.xml` and opens no socket.

The Quasar access files are seeded as well: `rbac.json` maps `QUASAR_ADMIN_STEAM_ID` (the image
sets the default, `76561198000000000`) as admin, and `HostedPanel/enrollment.json` records a
completed self setup. The dashboard therefore starts signed in on loopback and never opens its
setup dialog over a browser test. The run scripts do not change the test administrator; set the
variable in the `prepare` service if a different 17-digit SteamID64 is needed.

Before every test the world is emptied (`!e2e reset`) and the default Essentials config is applied
again, so tests (the browser tests included) do not depend on each other. Essentials' own data files
(homes) are not reset.

## The compile check

Magnetar ignores `.csproj` files and compiles the `.cs` files of a dev folder itself when the server
starts, so a compile error in the helper or in the Essentials sources would only show up as a plugin
that silently does not load. After the Dedicated Server download and before Quasar starts,
`e2e-prepare` therefore builds, in a scratch copy:

- `tests/docker/helper/E2EHelper.csproj` (net10.0 only), and
- `ServerPlugin/ServerPlugin.csproj` with `-p:EssentialsTestIdentity=true`,

with `dotnet build`, against the Dedicated Server's assemblies (`-p:Dedicated64=/ds/DedicatedServer64`)
and Magnetar's PluginSdk (`-p:Magnetar=/opt/magnetar`, which holds `Libraries/MagnetarInterim`): the
property names of the repository's `Directory.Build.props`. A failure stops the run in `prepare.log`
with the compiler's message. `E2E_SKIP_PRECOMPILE=1` skips the step.

## Volumes and how to clean them

| Volume | Holds | Removed by the run script |
|---|---|---|
| `essentials-e2e-ds` | the Dedicated Server | never |
| `essentials-e2e-steamcmd` | SteamCMD and its home folder | never |
| `essentials-e2e-data` | Quasar's data: the world, profiles, plugins, logs | at the start of a run, unless `-KeepData` |

To start over completely:

```sh
docker compose -f tests/docker/compose.yaml down -v -t 180
```

removes all three (the next run downloads the Dedicated Server again). `docker image rm
essentials-e2e-quasar:local essentials-e2e-tests:local` removes the two built images.

## What is where

| Path | Purpose |
|---|---|
| `tests/docker/Dockerfile` | the Quasar image: the Quasar source clone, the Essentials Quasar plugin built against it with the test identity, Magnetar and SteamCMD from the Magnetar image, the sources and the seeds |
| `tests/docker/compose.yaml` | services `prepare` (one shot), `quasar`, `tests`; the three volumes |
| `tests/docker/scripts/e2e-prepare` | installs the Dedicated Server, chooses the world, compiles the helper and Essentials, seeds the data volume (POSIX sh) |
| `tests/docker/seed/` | templates of the server definition, the config profile, the dev-folder list, the completed access setup (`enrollment.json`), the RBAC (access) file and a homes backup |
| `tests/docker/helper/` | the E2E helper plugin (a Magnetar dev folder) and its blueprints |
| `tests/e2e/` | the Python tests, the Quasar client (`quasar.py`) and the world model (`harness.py`) |
| `tests/e2e/ui/` | the browser tests of the Essentials page (Playwright, axe) |
| `tests/e2e/Dockerfile` | the runner: the public Playwright Python image, `pytest`, `playwright`, axe-core's `axe.min.js` |

There is one runner container. It runs the operation tests (`@pytest.mark.e2e`) and the browser tests
(`@pytest.mark.e2e` and `@pytest.mark.ui`, in `tests/e2e/ui`) in the same pytest session. `-Filter` /
`--filter` is a pytest `-k` expression; `-NoUi` / `--no-ui` runs `-m "not ui"`. A plain `uv run
pytest` ignores `tests/e2e` (and so the browser tests).

## What is covered

| Test file | Covers |
|---|---|
| `test_01_boot.py` | boot smoke: status, `commands.list` count equals `Docs/Commands.md`, no `[ERROR]` lines in Magnetar's log, helper status |
| `test_02_quasar_ops.py` | Quasar operations round trip: `state.read`, `config.check`, `config.apply`, profiles save/load/delete |
| `test_03_cleanup.py` | `!ess admin cleanup scan/list/delete` on grids that differ in owner, NPC, block count and name |
| `test_04_blocks.py` | `!ess admin blocks count/on/off/remove` by general, type and subtype |
| `test_05_pcu_ownership.py` | PCU and ownership checks, admin transfer to an NPC identity |
| `test_06_fixship.py` | `!ess admin fixship <name>`, subgrids included |
| `test_07_conversion.py` | `!ess admin makeship` / `makestation` by grid name |
| `test_08_economy.py` | `!ess admin econ give/take/set/reset` on player accounts and the `eco` forms on faction accounts, `econ top`, `eco pay` (amount suffixes such as `5k` do not exist in the source; the test asserts the error) |
| `test_09_homes_persistence.py` | homes restore/list/delete/clear through the Essentials operations, a world save, a server restart through Quasar, and that the state persists |
| `test_10_permissions.py` | made-up callers at promote levels None, Moderator, Admin against a few commands; refusals reply `You do not have permission to use that command.` |

The module docstring of each file lists what it leaves out (`Not covered: ...`). The helper also has
a `!e2e safezone` creator and `!e2e dump safezones`; no voxel helper exists. The Legacy import
tests write and inspect a main-branch config with `!e2e legacy write` and `!e2e legacy status`.

### The browser tests of the Essentials page (`tests/e2e/ui`)

They open the page of the **test identity** (`/essentials-test`, from `quasar-plugin.test.json`),
wait for the Blazor WebAssembly app to boot and the server state to arrive, and use it like an
administrator: every workflow is done through the page and then checked on the server through the
operations (`state.read`, `profiles.list`, `homes.list`, `automation.read`) and the console
(`!ess admin presets`, `!ess admin permissions`, `!e2e dump ...`). Each test starts from the same
baseline as the operation tests (the autouse reset: `!e2e reset` and the default config applied
through `config.apply`). The browser is Chromium. One browser context is created for the whole UI
session and each test gets a fresh page: Quasar caps the browser sessions of one owner (32), so a
context per test would fail the later tests with an HTTP 429. The clipboard is allowed (the page's
Copy buttons are read back) and the page's content security policy is bypassed so axe can be
injected. A failed test leaves `failed.png`.

| Test file | Covers |
|---|---|
| `test_ui_01_page.py` | boot with no console error and no failed request; the clickable summary cards and the server menu; for every top tab: a screenshot at 1920x1080, 1366x768 and 390x844, the axe report (tags `wcag2a`, `wcag2aa`, `wcag21a`, `wcag21aa`, `wcag22aa`, `best-practice`) and no horizontal scroll at 390 px |
| `test_ui_02_config.py` | Settings: the global search, the rail groups, unsaved state in the save bar and the Settings badge, Reset, Apply of a number, a switch and a choice, refusal of an invalid value, Validate on Overview, the refresh-server discard dialog |
| `test_ui_03_profiles.py` | Settings › Profiles: save, overwrite dialog, load (with the discard dialog), the assignment checkbox, delete and its dialog |
| `test_ui_04_automation.py` | Auto Commands › Commands: the auto command editor (command and nested steps, a clone that starts disabled, a Sim Speed clone that keeps its trigger); Live status: snapshot, filter and empty state; a text setting under Countdowns |
| `test_ui_05_presets.py` | Presets › Blocks and Cleanup, including Clone with nested items/targets and Clone from the keyboard, checked with `!ess admin presets` |
| `test_ui_06_permissions_discord.py` | Settings › Permissions: the switch and the three rule editors (a rule is enforced for a made-up caller); Settings › Discord: the relay settings and a channel entry |
| `test_ui_07_homes.py` | Homes › Players (load, delete with a dialog, delete all, copy), Backup (back up and restore with a dialog) and Sync (the central homes card) |
| `test_ui_08_other_tabs.py` | Discord › Log buffer (drain), Tools › Legacy import (find, check, import of a file that does not exist; an uploaded config checked and imported in memory; a server-path config checked, imported and archived; a server-path config without read permission refused), Tools › Console (list, filter, Use, Run, history, Enter), Overview |
| `test_ui_09_keyboard.py` | Tab order, visible focus, Enter and Space on tabs, the server menu, the confirm dialog's focus handling |
| `test_ui_10_sim_speed.py` | Auto Commands › Sim speed: the note, Add with the defaults, every field, Apply and the stored values, Clone, the shared list behind Commands, refused values, keyboard use, axe, phone width |

Axe runs on every tab and on every dialog and state the tests open, scoped to the page's own root
element (`.ess-app`), not to Quasar's dashboard around it. A violation fails the test with the rule
id, impact, selector and help URL of each element; the full JSON of every run is kept in
`artifacts/e2e/ui`. The suite currently runs clean, so a new axe finding is a regression or a new
state the page did not cover before.

## What stays manual

These need a caller's own character, which this suite does not create:

- commands that act on the grid a player is looking at or sitting in (`fixship` without a name,
  `claim`, `convert`, look-at forms of `cleanup` and `blocks`);
- `home add`, `home goto`, `tp` and every teleport;
- anything that depends on a player joining or leaving, MOTD on connect, and chat-mute behaviour;
- voxel and planet resets, GPS and safe-zone commands that need the player's position (the helper
  has no voxel support);
- the Quasar dashboard around the Essentials page (the page itself is tested);
- the Discord bot and the log relay to Discord.

## How the browser layer signs in and finds the page

- **Sign-in.** The runner shares Quasar's network namespace, so its requests come from loopback
  and Quasar's trusted-network sign-in applies with the default `admin` role. The seeded access
  files (see "The world") record a completed setup and map the test administrator, so the
  dashboard does not open its setup dialog over the page. The page's own SDK session
  (`/_quasar/sdk/v1/session`) then works as in `quasar.py`.
- **Boot signal.** The app is booted when `.ess-app` and `nav.ess-tabs` are visible (the tabs only
  render after the server state arrived). One server means the page selects it by itself.
- **Dashboard dialogs.** The setup is already complete; the fixture still dismisses a consent or
  notice overlay (Close, Cancel, Dismiss, Skip, Not now, Later or Got it) if one appears.
- **Selectors.** Top tabs are `#ess-tab-<name>`, sub tabs `#ess-sub-<tab>-<sub>` and Settings
  groups `#ess-group-<schemaTabId>` (or `#ess-group-profiles`); the current one has
  `aria-current=page`. Options are found by `#ess-opt-<OptionName>` (the property name of
  `PluginConfig`); the helper opens the option's view through the global search first. List
  entries are `.ess-split-item` rows (master-detail) or `.ess-list-table-row` rows (tables), and
  their controls are found by `aria-label`, the member's caption split into words (`ChannelId`
  is `Channel Id`). Enum captions are those of the `EnumCaption` attributes.
- **Values.** How `state.read` writes enums (the name or the number) is not fixed: the tests
  accept both. The `Presets: ...` and `Game role '...': deny '...' [Both]` console lines are those
  that the operations suite already asserts.
- **Browser console and requests.** "No problems" means no console error, no uncaught exception, no
  failed request and no HTTP status of 400 or more from Quasar, apart from `favicon.ico`. If
  Quasar's dashboard itself logs an error on load, the tests report it; tests that provoke a refusal
  on purpose (an invalid value, an unknown player, a missing file) allow refusal statuses.
- **The horizontal scroll check** reads the whole document, so a dashboard that scrolls sideways at
  390 px on its own would fail it.
- **The browser runtime.** The Playwright image's system Python accepts
  `pip install --break-system-packages`; the image keeps its browsers where the package expects
  them; Chromium runs as the invoking user with `--no-sandbox` (Playwright's default) and 1 GB of
  shared memory. One browser context serves the whole UI session, with a fresh page per test.

## When a run fails

1. `artifacts/e2e/junit.xml` names the test and shows its assertion.
2. `artifacts/e2e/prepare.log` covers the build, download and compile phase; a failure there
   stops the run before Quasar starts.
3. `quasar-container.log` and `tests-container.log` hold the containers' output. In Quasar's log,
   `essentials.quasar.test` loading without an error and the server `e2e` starting are the first
   things to check.
4. `artifacts/e2e/logs/` holds Quasar's logs, Magnetar's `info_*.log`, the server log and
   `supervisor-state.json`. Look for `[ERROR]`, the last `Game ready` and the last command reply.
5. A UI failure leaves `<test>-failed.png` and the `*.axe.json` of every axe run under
   `artifacts/e2e/ui`; read the screenshot and the violation's selector and contrast colours.
6. Timeouts are variables of the runner container (`E2E_BOOT_TIMEOUT`, `E2E_RESTART_TIMEOUT`,
   `E2E_HEALTH_TIMEOUT`, `E2E_UI_BOOT_TIMEOUT`, `E2E_UI_OPERATION_TIMEOUT`, in seconds).

## A hosted runner

`.github/workflows/e2e.yml` starts the suite by hand (`workflow_dispatch`) on a hosted runner. It
frees some disk space first, but a hosted runner may still not have room for the Dedicated Server
and the images (the Playwright image included); the workflow is a starting point, not a promise.
