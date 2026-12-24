# Essentials Documentation

Documentation for the Essentials Magnetar server plugin for Space Engineers.

## Contents

- **[Auto Commands](AutoCommands.md)** — timed, scheduled and triggered server
  command sequences: restart countdowns, cleanup passes, MOTD reminders, player
  votes and shell-script hooks.
- **[Chat Commands](Commands.md)** — generated reference for every player and
  admin command: auto-command/server control, voting, presets, cleanup, voxels,
  grids, combat regions, economy, ship fixer and PCU/ownership.
- **[Migrating](Migration.md)** — moving from the main branch of Essentials:
  what imports and the command changes.

## Configuration

All settings are edited in the Quasar web UI, generated from the plugin's
`PluginConfig` schema (`ServerPlugin/Config`). The Essentials page opens on **Overview**
and has nine tabs:

| Tab | What it covers |
|---|---|
| **Overview** | Summary cards, server details, **Validate saved config** and quick tasks that open the other tabs. |
| **Auto Commands** | Commands (the auto-command list), Countdowns (restart/shutdown sequences), Sim speed (the Simulation speed view of the same list) and Live status — see [Auto Commands](AutoCommands.md). |
| **Info Commands** | Custom player commands with chat, center-screen notification, dialog and URL responses — see the [player commands](Commands.md#player-commands). |
| **Presets** | Cleanup and Blocks: saved operations with per-item delays and cleanup conditions. |
| **Settings** | The plugin's schema tabs in a rail, grouped under Server, Players, Integrations and Manage (Profiles). |
| **Homes** | Players (list, delete and copy a player's homes), Backup (back up and restore) and Sync (the central homes of plain servers). |
| **Discord** | Handlers (test a saved handler) and Log buffer (drain, filter and post entries). |
| **Tools** | Console (run a server command and browse the command list) and Legacy import. |
| **Help** | How the settings, lists, auto commands, presets, permissions, Discord and profiles work. |

**Settings** holds these schema tabs:

| Group | Tab | What it covers |
|---|---|---|
| Server | **General** | Enable the plugin, matchmaking tags, grid-list output, stop-on-start, voxel deformation controls and combat region visibility. |
| Server | **MOTD** | Connect messages and the Steam-overlay URL, with new-user variants. |
| Server | **Cleanup** | Empty-backpack limit and grid look notifications. |
| Server | **PCU Tools** | PCU transfer limit checking (BlockLimits integration). |
| Server | **Ship Fixer** | `fixship` cooldown, confirmation window, transfer switch, safe spawn and projector behaviour. Pilots are always ejected. Admin mode (Alt+F10, Space Master or higher) skips the cooldown, the confirmation and the ownership check of `fixship`, but not of `fixship transfer`. |
| Server | **Admin Tools** | Suit refill. |
| Players | **Homes** | Player homes, cooldown, combat block, per-rank limits and admin commands. |
| Players | **Permissions** | Master switch and player, game-role and Discord-role command rules. |
| Integrations | **Discord** | Log relay switch, rate limit, stack traces and channel handlers. |
| Integrations | **Migration** | What to do with a legacy config after a verified import. |
| Manage | **Profiles** | Named config profiles, saved from the editor and loaded back or assigned to servers. |

The companion Quasar plugin adds the **Essentials** page and the `/essentials` Discord
command. The page uses Quasar's own theme tokens, so it follows the theme the administrator
sets in Quasar. A search box at the top of every tab finds settings, list fields, settings
pages and tools; Enter opens the best hit, Escape closes the list. A save bar keeps
**Apply changes** and **Reset** in reach and shows whether the editor matches the server.
Lists use a master-detail editor: an entry is picked on the left and edited on the right,
with Add, Clone, drag-to-reorder (or Alt+Up/Down) and **Undo** for a removed row until the
next edit. A row that will not run shows a warning with the reason, and a time that cannot be
read is marked in the list. An auto command shows only the fields its trigger uses. Profiles
can be renamed and duplicated, a profile that someone else saved first is not overwritten,
assigning one to servers asks first and shows each server's result, and leaving the page with
unsaved edits asks first.

![Config dialog example](ConfigDialogExample.png)

### Discord log relay

The relay posts log entries to Discord channels so you hear about errors without watching the
console. There are no webhooks: the server buffers the entries each handler selects, and the
Quasar bot posts them to the handler's channel, so the Quasar plugin and a connected bot are
needed. Open **Settings › Integrations › Discord**, switch the relay on and add a handler for each channel.

- **Handlers.** A handler sends to one channel and picks entries by level and logger name. An
  entry goes to every handler that wants it. A handler added in the editor starts on, from
  Warning to Fatal, with no channel; it posts nothing until its channel ID (a number) is set,
  and `!ess admin discord` lists every handler that cannot post and why. Handlers imported from
  the main branch keep their channel, levels and on/off state; a handler with no channel posts nothing.
- **What is relayed.** Essentials' own log and the log of every other Magnetar plugin (everything
  written through the PluginSdk logger). The logger name of an entry is the name of the plugin that
  wrote it. "Only these loggers" and "Never these loggers" take names separated by commas; a name
  ending in `*` matches by prefix, and case does not matter. The relay's own messages are never
  relayed. A host whose Magnetar has no PluginSdk log event relays Essentials' own log only, and
  `!ess admin discord` says so.
- **Server name.** Every post starts with the server's name, so several servers can share a
  channel. It is the name in the dedicated server configuration, or the name Quasar knows the
  server by while that is empty.
- **Long entries.** A message is cut at 1500 characters, an exception message at 500, an inner
  exception message at 300, and a stack trace longer than the **stack trace inline limit** (0 to
  2500, 2000 by default; 0 never shows it in the first message) is left out of the first message. Whenever something was cut, or the exception has an inner exception, the whole entry
  follows in up to three more messages (about 5700 characters; what is beyond that is cut and
  counted). Stack traces are shown only for handlers with **Include stack trace**.
- **Rate limit.** At most one entry per channel every N seconds (0 turns the limit off). Entries
  over the limit are dropped, and once the limit has passed the channel is told how many. The same
  notice reports entries lost because the server's buffer (1000 entries) was full.
- **Pings.** Role and user IDs are written at the top of each post. Quasar's bot posts every
  message with mentions switched off, so the mention is shown but nobody is notified until Quasar
  lets a plugin send allowed mentions.
- **Test message.** `!ess admin discord test [handler]` queues a test message for one handler (by
  name, or by its number in the list) or for every handler; **Discord › Handlers** of the Quasar page lists
  the handlers saved on the server with a **Send test message** button for each, and says whether
  Discord accepted it. A test ignores the level filters, the rate limit and the
  handler's on/off switch, but the handler needs a usable channel.
- **Shutdown.** When the server stops, the relay waits up to 3 seconds for the bot to collect what is
  waiting, provided the bot polled in the last 15 seconds. Entries still waiting after that are not
  guaranteed to arrive.

### Voxel deformation

The **Settings › Server › General → Voxel Deformation** section has independent switches for missile
explosions, meteor impacts on grids, and grid collisions. All are off by default,
so vanilla deformation remains enabled. The switches suppress voxel cutouts while
leaving explosion damage, grid damage, and collision physics to the game. A hard
impact can therefore still damage or embed a grid; test collision protection with
your server's usual ships and speeds before enabling it broadly. Admins can also
change the switches in game, for example with `!ess admin voxels protect missiles on`,
and inspect them with `!ess admin voxels protect status`.

### Acting on players of the same or a higher rank

`!ess admin kick`, `ban`, `mute` and `setrank` refuse to act on a player whose promote
level is the same as or higher than the caller's, whether that player is online or not.
The reply names both ranks and nothing changes, for example `You cannot kick Bob: their
rank (Admin) is the same as or higher than yours (Moderator).`. The console is never
refused. An Owner can act on every rank below Owner, and cannot act on another Owner.
`setrank` refuses to change an Owner's rank for every caller, the console and auto commands
included, and a numeric rank is refused. `kick` acts on online players only and says `Player not
found.` otherwise.

`setrank` also refuses to grant a rank that is the same as or higher than the caller's
own, unless the caller is the console or the Owner. No command can grant a rank above
Admin, and a rank must be one name from the list (`None`, `Scripter`, `Moderator`,
`SpaceMaster`, `Admin`). `unban` and `unmute` undo harm and are not restricted.

The same rule covers the other commands that can harm a player, with the same reply
and no change made. It is checked against the player named, or against the owners or
the occupants of the grid named:

- `admin tp`, `tpto` and `tphere` (the player, or whoever sits in the grids, that is moved:
  a grid moves with everything attached to it by rotors, hinges and pistons, and with the
  grids docked by connectors only when `true` is added).
- `admin entities kill`, `eject` (one player) and `delete` and `poweroff` (the owners of
  the grid and of everything attached to it, and for `delete` whoever sits in it), and
  `admin updatename`.
- `admin homes delete` and `admin homes clear`.
- `admin identity clear`, `admin faction remove` (every member of the faction).
- `admin transfer`, `forcetransfer`, `transferowner` and `transfernobody`,
  `transferownernobody` (the owners the grid is taken from), and `admin fixship`,
  `admin fixship id`, `admin fixship transfer` and `admin fixship forcetransfer`
  (whoever sits in the grid, and for the transfers its owners). `fixship` with admin mode
  on follows the same rule.
- `admin makeship` and `admin makestation` (the owners of the grids that would be
  converted), `admin unprotect` and `admin protect ... -allowDamage` (the owners and
  occupants of the grids that would stop blocking damage; `protect` without
  `-allowDamage` only makes a grid safer and is not restricted).

Commands that act on many players at once skip the players the caller does not outrank
and say how many they skipped: `admin entities eject all`, `admin grids ejectall`,
`admin identity clean`, `admin identity purge`, `admin faction clean`, `admin sandbox
clean` (which keeps their identities) and `admin rep wipe` (which keeps their reputation).
`admin entities delete` and `admin setgridowner` act on the grid and everything attached to it by
rotors, hinges and pistons, and the owners and occupants of every one of those grids are
checked. `admin blocks on`, `off`, `remove` and `count` leave piloted grids alone unless the
`haspilot` condition is given, as the cleanup conditions do. `admin voxels reset area` and
`reset gps` take a radius of at most 1000 m (use `reset planet` for a whole planet),
`admin voxels cleanup distant` needs a distance above 0, `admin identity clean` and `purge`
need 1 to 36500 days, and `admin playercount` needs at least 2, because the game raises a lower
limit to 2. Players can be named by Steam ID wherever an online player is expected.

Commands that act on many grids skip the grids whose owners or occupants the caller does
not outrank, and say how many grids they skipped: `admin cleanup delete`, `admin blocks
remove type` / `subtype`, `admin blocks off type` / `subtype` / `general` (which would
switch off weapons and power blocks) and `admin grids static large`. A grid linked to such
a grid (for example through a rotor or a piston) is skipped with it, so a group is never
cut in half. `admin cleanup delete floatingobjects` touches no player's grid and `admin
blocks on` undoes harm, so neither is restricted. A command that asks for a confirmation
(`admin entities delete`, `admin cleanup delete`, the fixship and transfer commands)
checks the ranks again when it is run a second time to confirm, so a change of rank or
owner during the confirmation window is caught. The console, which runs the scheduled
auto commands, is never refused or skipped.
A caller is never refused for acting on their own player, and an identity that has no
Steam id, such as an NPC, counts as rank `None`. Commands that only read, move the PCU
without taking a grid from anyone, or undo harm are not restricted.
