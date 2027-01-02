# Essentials

Essentials is a Space Engineers dedicated server plugin for Magnetar with a
companion Quasar UI plugin and a Discord bot. Player commands live under `!ess`,
with the player short roots `!fixship` and `!stone`; every Moderator-or-higher
command lives under `!ess admin`. There are no other aliases or legacy roots.

Version 1.1.3 and later need Space Engineers 1.211.018 or later.

## Features

- **Auto commands** — timed, scheduled and triggered server command sequences:
  restart/shutdown countdowns, cleanup passes, MOTD reminders, player votes, and
  shell-script hooks. Sim speed events (an auto command with the Simulation speed trigger,
  optionally with hysteresis) also have a filtered **Sim speed** sub tab under
  **Auto Commands** in the Quasar page, next to the full list on
  **Auto Commands › Commands**. See [Docs/AutoCommands.md](Docs/AutoCommands.md).
- **Server control** — save, reload config, restart and stop, with `!ess admin`
  chat commands and warning sequences.
- **MOTD** — connect messages and a Steam-overlay URL, with first-time variants.
- **Homes** — quick travel with a cooldown, optional enemy-proximity block,
  per-rank limits, admin list/delete commands and a Quasar backup/restore.
  In a cluster the homes live in the cluster's shared storage, so every node
  sees the same homes.
- **Ship fixer** — cut/paste a grid to clear physics issues, with cooldowns. The
  base command (`!fixship` or `!ess fixship`) preserves ownership; `!ess fixship
  transfer`, `!ess admin fixship transfer` and `forcetransfer` also transfer
  ownership and PCU. Stations and slow ships keep their position; a ship faster
  than `ShipFixerSpeedThresholdMps` moves to a free spot nearby if its place is
  taken. A ship stuck in another grid or in the ground moves to the nearest free
  spot within `ShipFixerSafeSearchRadius`. That spot is always outside of the
  grids around it, with an open way out, and never in a safe zone the ship isn't
  in already. A small grid in a hollow block of the ship, like a cart in a
  passage, doesn't make it stuck. Without such a spot, or when the ship is locked to something, it
  stays and the reply says so. `ShipFixerAlwaysRespawnInPlace` turns both moves
  off. Pilots are always ejected. Subgrids, connector locks and landing gear locks are restored in the
  same tick, and a ship locked to something that isn't fixed keeps its place and
  speed. A Space Master or higher with admin mode on (Alt+F10) fixes any grid
  with one `!fixship`, without a cooldown.
- **Command permissions** — per-player, per-game-role and per-Discord-role rules,
  enforced before the command runs. A rule for a command also covers its chat aliases.
- **Discord** — a `/essentials` slash command with autocomplete, role rules and
  confirmation buttons, plus a filtered log relay of every Magnetar plugin's log that posts
  under the server's name and sends long entries in full. No webhooks; the Quasar bot posts.
- **Voxel deformation controls** — independent switches for missile, meteor and
  grid collision voxel cutouts.
- **Combat regions** — standalone admins can protect large spheres and boxes from
  firing and incoming vanilla ammunition. Players receive proximity and crossing notices.
  The updated Magnetar companion mod draws nearby borders with configurable safe-zone skins, pattern size and visibility distance. See the [region commands](Docs/Commands.md#admin-commands).
- **Blocks, economy, PCU/ownership transfer, Stone cleanup (`!stone`),
  grid conversion, safezone, GPS and station maintenance** utilities.

See [Docs/](Docs/README.md) for the full documentation and the
[chat command reference](Docs/Commands.md).

## Command Coverage

Essentials exposes **209** commands: 40 player commands under `!ess`, 2
short-root player commands and 167 admin commands under `!ess admin`. The
complete, generated command reference lives in
[Docs/Commands.md](Docs/Commands.md); the main groups are:

- **Admin/player QoL** — MOTD, stats, player count, player list, promote level,
  reserved slots, item give, kick/ban/unban, teleport, mute/unmute and private
  messages. Kick, ban, mute and setrank are refused against a player of the same or a
  higher rank, and so are the other commands that teleport, kill, eject, rename,
  remove, convert, unprotect or take the grids of such a player; commands that act on
  many players or many grids, including `admin blocks off` and `admin grids static large`,
  skip them (see [Docs/](Docs/README.md)).
- **Lookup/admin info** — `getsteamid`, `listids`, `listnames`, `updatename`,
  `lastlogin`, `isnpc`, `getfacid` and `worldpcu`.
- **Homes & info** — `home add`, `home del`, `home list`, `home goto` and
  `info list` and `info <name>`.
  In a cluster a player's homes are one record per player in the cluster's
  shared storage (`homes/<steam id>.xml`), the same on every node: the shared
  directory on one Host, or the cluster's storage service on several Hosts,
  which needs Magnetar 2.4.3.13 or later (Plugin SDK contract 1.2). The files
  are the same either way and as written by earlier versions. A cluster with
  neither, or with a storage service on an older Magnetar, has no homes.
- **Auto commands & voting** — `runauto`, `cancelauto`,
  `admin cancelautobyindex`, `listauto`, `vote`, `vote yes`, `vote no`,
  `vote list`, `vote cancel`, `vote debug` and `vote reset`.
- **Presets** — saved `runpreset` / `runcleanup` block and cleanup operations
  with per-item delays and cleanup conditions, listing and cancellation.
- **Cleanup & world maintenance** — cleanup scan/list/delete, floating object
  cleanup, identity clean/purge/clear, reputation wipe, faction clean/remove/info
  and sandbox cleanup.
- **Voxels** — reset all, cleanup asteroids/distant asteroids, reset planets,
  reset one planet, reset area and reset GPS area.
- **Entities & grids** — entity find/refresh/stop/delete/kill/power/eject, grid
  list/export/import/ejectall/stopall/static-large, plus `admin makeship`,
  `admin makestation`, `admin rename`, `protect`, `unprotect`, `convert` and
  `gridtype`.
- **Safe zones, GPS & NPC stations** — `zone`, `ez hide`, `ez show`,
  `ez delete`, `place station`, `fixallstations`, `fixstation`, `isecon` and
  `sywavefix`. Destructive station cleanup commands require confirmation.
- **Economy** — native `econ give/take/set/reset/top/check/pay`, `eco`
  player/faction aliases, faction wallet aliases (`eco givefac`, `eco takefac`),
  account reset commands (`eco resetbalances`, `eco resetplayers`,
  `eco resetfactions`, `eco resetplayer`, `eco resetfac`), physical
  `SpaceCredit` conversion (`eco deposit`, `eco withdraw`) and local account
  refresh/debug commands (`TestEconSync`, `FullEconSync`, `SingleEconSync`,
  `econ sync all`, `econ sync player`, `econ debug account`). `eco withdrawall`
  is present as a disabled compatibility command; use `eco withdraw <amount>`.
- **Ship fixer, PCU & ownership** — `fixship`, moderator fix commands,
  PCU/author/owner checks, claim/sell/accept/deny grid workflows, rename and
  PCU/ownership transfer commands.

## Prerequisites

- [Space Engineers Dedicated Server](https://store.steampowered.com/app/298740/Space_Engineers_Dedicated_Server/)
- [Magnetar](https://magnetar.se) - the Space Engineers server with plugin support
- [.NET Framework 4.8 Developer Pack](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48)
- [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- Python 3.12 or newer, for `setup.py`
- The [Quasar](https://github.com/CometWorks/quasar) source or its
  `Quasar.Plugin.Abstractions` assemblies (Quasar 1.8.15 or newer), for the companion UI
  projects

## Setup

1. Clone the repository.
2. Build `Essentials.sln`. The Dedicated Server and the Magnetar installation are found
   automatically. If that fails, run `setup.py` or set `Dedicated64` and `Magnetar` in
   `Directory.Build.props.user`.
3. The solution also builds the Quasar companion. Keep a Quasar source checkout in the
   sibling folder `../quasar`, or set `QuasarPluginAbstractionsProject` /
   `QuasarUiAbstractionsProject` (projects) or their `*Assembly` DLL overrides in
   `Directory.Build.props.user`. The prerequisite is described in
   [tests/README.md](tests/README.md).
4. With a Magnetar reference older than 2.4.3.13, pass `-p:PluginSdkContract=1.1`
   to the build. Magnetar 2.4.3.13 and later compiles the default contract.

### Plugin version

The plugin version lives in `Version.Build.props`, which **is** committed and imported by
`Directory.Build.props`. Keeping the version separate from the local path overrides means it
is shared by all contributors and stays under version control. Bump the version there.

### Folder path overrides

`Directory.Build.props` declares the overridable folders with empty defaults: `Dedicated64`
(the Dedicated Server's `DedicatedServer64` folder), `Magnetar` (the Magnetar installation
folder holding `PluginSdk.dll`) and `MagnetarData` (the Magnetar config folder to deploy into).
Empty `Dedicated64` and `Magnetar` values are auto-detected on Windows and Linux.

To override them, put the first `PropertyGroup` of `Directory.Build.props` into
`Directory.Build.props.user`, wrapped into a `<Project>` element. That file is not committed.
`setup.py` writes it with the auto-detected Dedicated Server folder.

### Development and deployment

Load the working copy through a Magnetar development folder: start Magnetar with `-sources`
and add the repository with the Sources button. Magnetar then compiles the plugin from source.

Builds deploy nothing by default. To copy the build into `<MagnetarData>/Local`, set
`MagnetarData` in `Directory.Build.props.user` or pass `-p:MagnetarData=...` to the build.

## Project Layout

- `ServerPlugin` contains the Magnetar plugin entry point and feature code.
- `Shared` contains common plugin code, configuration, logging, core helpers and Harmony patches.
- `QuasarPlugin/Essentials.Quasar` is the Quasar worker adapter: companion channel, Discord commands and the authorized browser SDK operations.
- `QuasarPlugin/Essentials.Quasar.Browser` is the Quasar WebAssembly browser assembly holding the admin page.
- `Contracts/EssentialsQuasarUi.cs` holds the DTOs and operation names shared by those two assemblies.
- `tests/Essentials.Tests` contains the C# unit tests; `tests/regions` the region tests; `tests/test_commands_doc.py` checks the generated command reference.
- `Essentials.xml` is the Magnetar Hub plugin registration template.
- `quasar-plugin.json` is the Quasar plugin descriptor.

## Unit tests

The C# tests cover command paths, permission precedence, the permission guard through the
host dispatcher, configuration validation, legacy config import and detection, the scheduler,
homes sync, the Quasar page's layout and search, and the page's operations:

```powershell
./scripts/test.ps1          # Linux and macOS: ./scripts/test.sh
```

That builds the solution, runs the unit and region tests and the static checks. See
[tests/README.md](tests/README.md) for the prerequisites and the review script.

## Documentation

- [Documentation index](Docs/README.md)
- [Auto Commands](Docs/AutoCommands.md) — scheduled/triggered command sequences
- [Chat Commands](Docs/Commands.md) — the full `!ess` command reference
- [Migrating](Docs/Migration.md) — moving from the main branch of Essentials

## Configuration

Server configuration lives in `ServerPlugin/Config` and uses Magnetar `PluginSdk`.
The `PluginConfig` defaults are applied by the dedicated server plugin, and the
editor UI is rendered by Quasar from the generated schema. See the
[documentation index](Docs/README.md) for a tab-by-tab overview.

A standalone server keeps the settings in `Essentials.cfg` in its data folder. On a Quasar
cluster the nodes take the values the cluster staged instead and never read that file, so
change them in Quasar.

The Quasar UI plugin requires **Quasar 1.8.15 or newer** (the SimpleDiscordNet
Discord contract and the native UI kit). Its page is a separate WebAssembly
browser assembly (`Essentials.Quasar.Browser.dll`); the worker adapter keeps game
state, files, Discord and authorization, and exposes only the browser SDK
operations the page needs. The page uses Quasar's own theme tokens, so it follows
the palette the administrator sets in Quasar instead of shipping a theme of its own.

The page opens on **Overview** and has nine tabs: **Overview**, **Auto Commands**,
**Info Commands**, **Presets**, **Settings**, **Homes**, **Discord**, **Tools** and
**Help**. **Auto Commands** holds Commands, Countdowns, Sim speed and Live status;
**Presets** holds Cleanup and Blocks; **Homes** holds Players, Backup and Sync;
**Discord** holds Handlers and Log buffer; **Tools** holds Console and Legacy
import. **Settings** keeps the schema tabs in a rail grouped into Server (General,
MOTD, Cleanup, PCU Tools, Ship Fixer, Admin Tools), Players (Homes, Permissions)
and Integrations (Discord, Migration), plus Profiles. The search box at the top
finds any setting or tool, and the save bar under an editing view shows whether
the editor matches the server. Lists across the page use the same master-detail
editor, with Add, Clone, drag-to-reorder and an Undo for a removed row.

## Compatibility

Use the `EnsureCode` attribute on Harmony patch methods to safely skip loading the plugin when patched game code changes after a Space Engineers update.
The logged hash can be copied back into the attribute after validating a new game version.

Magnetar's command dispatcher has no such check, because it changes in most Magnetar releases. When the plugin
loads, `GuardSelfCheck` tries the permission guard out on the running dispatcher instead: denied, allowed and
unruled commands, with every character in the places where a new prefix, separator, quote or second command on
the line would matter. If that fails, the log says why and only the permission rules are affected: while they are
switched on, commands need Admin.

## Tests

| Check | Where | Run |
|---|---|---|
| C# unit tests (command paths, permissions, the permission guard, config validation and import, the scheduler, homes sync, the Quasar page's operations) | `tests/Essentials.Tests` | `dotnet test tests/Essentials.Tests/Essentials.Tests.csproj` |
| Region geometry, proximity and world-save tests, no game session needed | `tests/regions` | `dotnet test tests/regions/Regions.Tests.csproj` |
| Static checks: command surface, generated command reference, README counts, source rules | `scripts/static_checks.py` | `python scripts/static_checks.py` |
| Command reference matches the source | `tests/test_commands_doc.py` | `uv run pytest` |
| Shell lint (`shellcheck`, or its public Docker image when it is not installed) | every `*.sh`, `tests/docker/scripts/e2e-prepare` | `bash scripts/shellcheck.sh` |
| Docker end-to-end suite against the newest Quasar and Magnetar: a headless Dedicated Server driven over HTTP and the server console, plus a headless browser (Playwright, axe) on the Essentials page | `tests/e2e`, `tests/e2e/ui`, `tests/docker` | `./tests/docker/run.ps1` (Linux and macOS: `bash tests/docker/run.sh`), needs only Docker |
| In-game suite: a Magnetar server, two headless game clients and the Remote plugin, driven through chat commands | `tests/in-game` | `uv run pytest tests/in-game -n 6`; needs the `se` workspace, Remote and DirectTransport |

`./scripts/test.ps1` (Linux and macOS: `./scripts/test.sh`) lints the shell scripts, builds the solution and
runs the first three. See [tests/README.md](tests/README.md) for the prerequisites.

The Docker end-to-end suite is not part of `./scripts/test.ps1`; see [tests/docker/README.md](tests/docker/README.md).
The unit and Docker suites do not drive a game client: the browser layer only drives the Essentials web page of
Quasar, headless, inside the test container. The restored in-game suite in `tests/in-game` does run two headless
game clients through the Remote plugin; see its README. Behaviour that needs a player's own character is still
checked by hand on a test server.

## Publishing

Register server plugins in [Magnetar Hub](https://github.com/viktor-ferenczi/MagnetarHub), so they become available in Magnetar.
