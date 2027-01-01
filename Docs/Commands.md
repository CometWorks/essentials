# Chat Commands

Essentials has two main command forms: `!ess <command>` for players and
`!ess admin <command>` for Moderator, SpaceMaster, Admin and Owner.
The player short roots `!fixship`, `!stone` are kept as well.

This file is generated from the `[Command]` and `[CommandRoot]` attributes by
`python -m tests.generate_commands_doc`. Do not edit it by hand.

**Arguments:** `<required>`, `[optional]`. Quote `"multi word"` values.
Booleans accept `true/false`, `yes/no`, `on/off`, `1/0`.

**Permissions** use Space Engineers promote levels, lowest to highest:
`None` < `Scripter` < `Moderator` < `SpaceMaster` < `Admin` < `Owner`.
Commands without an explicit level require **Admin**.

**209 commands**: 40 player under `!ess`, 2 short-root player, 167 admin.

## Player commands

| Command | Permission | Description |
|---|---|---|
| `!ess acceptgrid` | None | Accept a pending grid sale offer. |
| `!ess claim` | None | Claim a faction-shared looked-at grid group. |
| `!ess convert` | None | Toggle the looked-at grid group between ship and station. |
| `!ess denygrid` | None | Deny a pending grid sale offer. |
| `!ess eco` | None | List economy alias commands. |
| `!ess eco deposit` | None | Deposit physical SpaceCredit items into your account. |
| `!ess eco pay` | None | Economy alias for econ pay, with faction support. |
| `!ess eco withdraw` | None | Withdraw credits as physical SpaceCredit items into a cargo container. |
| `!ess econ check` | None | Check a player's balance. |
| `!ess econ pay` | None | Pay another online player from your account. |
| `!ess econ top` | None | Return player balances sorted highest to lowest. |
| `!ess entities refresh` | None | Send all entities to the caller again, in portions. |
| `!ess ez delete` | None | Delete GPS signals whose names contain the input. |
| `!ess ez hide` | None | Hide GPS signals whose names contain the input. |
| `!ess ez show` | None | Show GPS signals whose names contain the input. |
| `!ess fixship` | None | Cuts and pastes a ship you are looking at or with the given name. |
| `!ess fixship transfer` | None | Cuts and pastes a ship and transfers ownership and PCU to you. Uses PCU limits. |
| `!ess getsteamid` | None | Look up Steam and identity ids for matching identities. |
| `!ess grids list` | None | List grids owned by the caller. |
| `!ess gridtype` | None | Report whether the target grid group is ships or stations. |
| `!ess home add` | None | Save your current position as a home. |
| `!ess home del` | None | Delete a saved home. |
| `!ess home goto` | None | Teleport to a saved home. |
| `!ess home list` | None | List your saved homes. |
| `!ess info` | None | Show a configured info command by name, for example !ess info rules. |
| `!ess info list` | None | List configured info commands. |
| `!ess isecon` | None | Report whether nearby NPC station grids are economy stations. |
| `!ess listids` | None | List online player Steam IDs. |
| `!ess listnames` | None | List online players whose Steam and identity names differ. |
| `!ess motd` | None | Show the server Message of the Day. |
| `!ess msg` | None | Message another online player. |
| `!ess pcucount` | None | Count PCU on the looked-at connected grid group. |
| `!ess rename` | None | Rename a grid you own or have faction access to. |
| `!ess sellgrid` | None | Offer the looked-at grid group to a nearby player. |
| `!ess stone` | None | Remove Stone ore from the controlled or looked-at grid group. |
| `!ess vote` | None | Start a vote for a configured vote command. |
| `!ess vote list` | None | List the configured vote commands. |
| `!ess vote no` | None | Take back your yes vote on the current vote. |
| `!ess vote yes` | None | Vote yes on the current vote. |
| `!ess whis` | None | Message another online player. |

## Top-level player commands

| Command | Permission | Description |
|---|---|---|
| `!fixship` | None | Cuts and pastes a ship you are looking at or with the given name. |
| `!stone` | None | Remove Stone ore from the controlled or looked-at grid group. |

## Admin commands

| Command | Permission | Description |
|---|---|---|
| `!ess admin` | Moderator | List admin commands available to you. |
| `!ess admin FullEconSync` | Admin | Refresh all local player economy accounts. |
| `!ess admin SingleEconSync` | Admin | Refresh one local player economy account. |
| `!ess admin TestEconSync` | Admin | Refresh the caller's local economy account. |
| `!ess admin ban` | Moderator | Ban a player from the game. |
| `!ess admin blocks count category` | Admin | Count the blocks of the specified category (same as general). |
| `!ess admin blocks count general` | Admin | Count the blocks of the specified category. |
| `!ess admin blocks count subtype` | Admin | Count the blocks of the given subtype. |
| `!ess admin blocks count type` | Admin | Count the blocks of the given type. |
| `!ess admin blocks off category` | Admin | Turn off all blocks of the specified category (same as general). |
| `!ess admin blocks off general` | Admin | Turn off all blocks of the specified category. |
| `!ess admin blocks off subtype` | Admin | Turn off all blocks of the given subtype. |
| `!ess admin blocks off type` | Admin | Turn off all blocks of the given type. |
| `!ess admin blocks on category` | Admin | Turn on all blocks of the specified category (same as general). |
| `!ess admin blocks on general` | Admin | Turn on all blocks of the specified category. |
| `!ess admin blocks on subtype` | Admin | Turn on all blocks of the given subtype. |
| `!ess admin blocks on type` | Admin | Turn on all blocks of the given type. |
| `!ess admin blocks remove category` | Admin | Not supported for categories. Remove by type or subtype instead. |
| `!ess admin blocks remove general` | Admin | Not supported for categories. Remove by type or subtype instead. |
| `!ess admin blocks remove subtype` | Admin | Remove all blocks of the given subtype. |
| `!ess admin blocks remove type` | Admin | Remove all blocks of the given type. |
| `!ess admin broadcast` | Admin | Broadcast a highlighted chat message to all players. |
| `!ess admin cancelauto` | Admin | Cancel a running auto command by name. |
| `!ess admin cancelautobyindex` | Admin | Cancel a running auto command by list index. |
| `!ess admin cancelpreset` | Admin | Cancel the running instances of a preset. |
| `!ess admin cleanup delete` | Admin | Delete grids matching cleanup conditions. |
| `!ess admin cleanup delete floatingobjects` | Admin | Delete floating objects. |
| `!ess admin cleanup help` | Admin | List cleanup conditions. |
| `!ess admin cleanup list` | Admin | List grids matching cleanup conditions. |
| `!ess admin cleanup scan` | Admin | Find grids matching cleanup conditions. |
| `!ess admin configcheck` | Admin | Validate the current Essentials configuration and report problems. |
| `!ess admin discord` | Admin | Show the Discord log relay settings. |
| `!ess admin discord test` | Admin | Send a test message to one Discord log handler (by name or number), or to every handler. |
| `!ess admin eco balance` | Admin | Show a player or faction balance. |
| `!ess admin eco give` | Admin | Economy alias for econ give, with faction support. |
| `!ess admin eco givefac` | Admin | Add credits to a faction account. |
| `!ess admin eco giveplayer` | Admin | Economy alias for econ give. |
| `!ess admin eco resetbalances` | Admin | Reset player balances to the starting balance and faction balances to zero. |
| `!ess admin eco resetfac` | Admin | Set a faction balance to zero. |
| `!ess admin eco resetfactions` | Admin | Reset faction balances to zero. |
| `!ess admin eco resetplayer` | Admin | Set a player's balance to zero. |
| `!ess admin eco resetplayers` | Admin | Reset player balances to the starting balance. |
| `!ess admin eco take` | Admin | Economy alias for econ take, with faction support. |
| `!ess admin eco takefac` | Admin | Remove credits from a faction account. |
| `!ess admin eco takeplayer` | Admin | Economy alias for econ take. |
| `!ess admin eco top` | Admin | Return top player or faction balances. |
| `!ess admin eco withdrawall` | Admin | Disabled legacy full withdrawal command. |
| `!ess admin econ debug account` | Admin | Show account state for a player or faction tag. |
| `!ess admin econ give` | Admin | Add credits to a player's account. Use '*' to affect all players. |
| `!ess admin econ reset` | Admin | Reset credits in a player's account to the world's starting balance. Use '*' to affect all players. |
| `!ess admin econ set` | Admin | Set a player's account balance. Use '*' to affect all players. |
| `!ess admin econ sync all` | Admin | Refresh all local player economy accounts. |
| `!ess admin econ sync player` | Admin | Refresh one local player economy account. |
| `!ess admin econ take` | Admin | Take credits from a player's account. Use '*' to affect all players. |
| `!ess admin entities delete` | SpaceMaster | Delete an entity after confirmation. |
| `!ess admin entities eject` | Admin | Eject one player from a seat, or all seated players with 'all'. |
| `!ess admin entities find` | SpaceMaster | Find entities with matching text in their name. |
| `!ess admin entities kill` | SpaceMaster | Kill a player or character entity. |
| `!ess admin entities poweroff` | SpaceMaster | Power off generators on a grid. |
| `!ess admin entities poweron` | SpaceMaster | Power on generators on a grid. |
| `!ess admin entities stop` | SpaceMaster | Stop an entity from moving. |
| `!ess admin faction clean` | Admin | Remove factions with fewer than the given number of valid members. |
| `!ess admin faction info` | Admin | List factions and members. |
| `!ess admin faction remove` | Admin | Remove a faction by tag. |
| `!ess admin fixallstations` | Admin | Delete duplicate NPC station grids around registered stations after confirmation. |
| `!ess admin fixship` | Moderator | Cuts and pastes a ship by look target or grid name. |
| `!ess admin fixship forcetransfer` | Admin | Fixes a grid and transfers ownership and PCU to a player, ignoring limits. |
| `!ess admin fixship id` | Moderator | Cuts and pastes a ship by entity id. |
| `!ess admin fixship transfer` | Admin | Fixes a grid and transfers ownership and PCU to a player. |
| `!ess admin fixstation` | Admin | Delete duplicate NPC station grids near the caller after confirmation. |
| `!ess admin forcetransfer` | SpaceMaster | Transfers PCU and ownership to a player, ignoring limits. |
| `!ess admin forcetransferpcu` | SpaceMaster | Transfers PCU to a player, ignoring limits. |
| `!ess admin fulleconsync` | Admin | Refresh all local player economy accounts. |
| `!ess admin getfacid` | Admin | Get a faction id from its tag. |
| `!ess admin give` | Admin | Give an item to a player, or to every online player with '*'. The type may be typed with or without MyObjectBuilder_. |
| `!ess admin grids ejectall` | SpaceMaster | Eject all pilots from a named or targeted mechanical grid group. |
| `!ess admin grids export` | SpaceMaster | Export a grid to an XML file. |
| `!ess admin grids import` | SpaceMaster | Import a grid XML file near a target entity or player. |
| `!ess admin grids static large` | SpaceMaster | Convert all large ship grids to stations after confirmation. |
| `!ess admin grids stopall` | SpaceMaster | Stop all non-projected grids from moving. |
| `!ess admin help` | Moderator | List admin commands available to you. |
| `!ess admin homes clear` | Admin | Delete every saved home of a player. |
| `!ess admin homes delete` | Admin | Delete one of a player's saved homes. |
| `!ess admin homes list` | Admin | List a player's saved homes. |
| `!ess admin identity clean` | Admin | Reset identities that have not logged on in the given number of days to a brand-new state: grids they mostly own are deleted, and their faction, GPS markers, reputation and credits are cleared. The identities stay. |
| `!ess admin identity clear` | Admin | Reset one player's identity to a brand-new state: grids they mostly own are deleted, and their faction, GPS markers, reputation and credits are cleared. The identity stays. |
| `!ess admin identity purge` | Admin | Reset identities that have not logged on in the given number of days like identity clean, and remove the identities too. |
| `!ess admin importconfig` | Admin | List the legacy configs found on this server. |
| `!ess admin importconfig apply` | Admin | Import a main-branch Essentials config, then archive or delete it. |
| `!ess admin importconfig check` | Admin | Show what a main-branch Essentials config would import. Defaults to UserData\Essentials.cfg. |
| `!ess admin isnpc` | Admin | Report whether an identity is an NPC. |
| `!ess admin kick` | Moderator | Kick a player from the game. |
| `!ess admin lastlogin` | Admin | Show when an identity last logged in. |
| `!ess admin list mute` | Admin | List muted players and remaining mute time. |
| `!ess admin listauto` | Admin | List configured and running auto commands. |
| `!ess admin makeship` | Admin | Convert a station grid group to ships. |
| `!ess admin makestation` | Admin | Convert a ship grid group to stations. |
| `!ess admin mute` | Admin | Mute a player in chat for minutes, or indefinitely with 0. |
| `!ess admin notify` | Admin | Show a HUD notification to all players. |
| `!ess admin pcu checkauthor` | Moderator | Checks PCU authorship on a grid. |
| `!ess admin pcu checkowner` | Moderator | Checks block ownership on a grid. |
| `!ess admin permissions` | Admin | Show whether command permissions are enabled and how many rules exist. |
| `!ess admin permissions check` | Admin | Check whether a player may run a command. |
| `!ess admin permissions list` | Admin | List the configured command permission rules. |
| `!ess admin permissions off` | Admin | Disable command permission enforcement. |
| `!ess admin permissions on` | Admin | Enable command permission enforcement. |
| `!ess admin place station` | Admin | Register an NPC economy station at the caller position. |
| `!ess admin playercount` | Admin | Get or set the max player count. |
| `!ess admin playerlist` | Admin | List current online players. |
| `!ess admin presets` | Admin | List the saved block and cleanup presets. |
| `!ess admin protect` | SpaceMaster | Protect a named or looked-at mechanical grid group from damage and/or editing. |
| `!ess admin refill` | Admin | Keep a player's suit topped up for the given minutes. Use 0 to stop. |
| `!ess admin refillsuit` | Admin | Keep a player's suit topped up for the given minutes, by Steam ID: the Senxs Utilities name of admin refill. |
| `!ess admin region box` | Admin | Create an axis-aligned box between two GPS points. |
| `!ess admin region delete` | Admin | Remove a named region from this world. |
| `!ess admin region inspect` | Admin | Show regions and restrictions at a GPS point or your position. |
| `!ess admin region list` | Admin | List all regions in this world with their dimensions and rules. |
| `!ess admin region rules` | Admin | Set a region's rules to firing, incoming, peace, or none. |
| `!ess admin region skin` | Admin | Choose a safe-zone skin or Grid and optionally set the pattern size in metres. |
| `!ess admin region sphere` | Admin | Create a sphere at a GPS point or your position. Radius is in kilometres. |
| `!ess admin reload` | Admin | Save the world and reload the dedicated server config. |
| `!ess admin rename` | Admin | Rename a grid without ownership checks. |
| `!ess admin rep wipe` | Admin | Reset reputation relations on the server. |
| `!ess admin reserve` | Admin | Add a player to the reserved slots list. |
| `!ess admin restart` | Admin | Run the configured restart sequence, or restart now with 'now'. |
| `!ess admin runauto` | Admin | Run a configured auto command by name. |
| `!ess admin runcleanup` | Admin | Run a saved cleanup preset. |
| `!ess admin runpreset` | Admin | Run a saved block preset. |
| `!ess admin sandbox clean` | Admin | Clean stale identities, factions, GPS/camera/procedural data, and block ownership. |
| `!ess admin save` | Admin | Save the world. |
| `!ess admin say` | Admin | Broadcast a plain chat message to all players. |
| `!ess admin setgridowner` | Admin | Sets the owner of a grid, found by name or entity id, and of everything attached to it by rotors, hinges and pistons, to any player (online or not) or to 0 for nobody. Grids docked by connectors are not touched. |
| `!ess admin setrank` | Admin | Set a player's promote level. |
| `!ess admin singleeconsync` | Admin | Refresh one local player economy account. |
| `!ess admin stats` | Admin | Show server runtime statistics. |
| `!ess admin stop` | Admin | Run the configured shutdown sequence, or stop now with 'now'. |
| `!ess admin sywavefix` | Admin | Report whether nearby NPC station grids are economy stations. |
| `!ess admin tp` | SpaceMaster | Teleport one entity to another. A grid moves with everything attached by rotors, hinges and pistons; add true to move connector-docked grids too. |
| `!ess admin tphere` | SpaceMaster | Teleport an entity to you. |
| `!ess admin tpto` | SpaceMaster | Teleport yourself or another entity to an entity. |
| `!ess admin transfer` | SpaceMaster | Transfers PCU and ownership to a player. |
| `!ess admin transfernobody` | SpaceMaster | Removes PCU and ownership. |
| `!ess admin transferowner` | SpaceMaster | Transfers ownership to a player. |
| `!ess admin transferownernobody` | SpaceMaster | Removes ownership. |
| `!ess admin transferpcu` | SpaceMaster | Transfers PCU to a player. |
| `!ess admin transferpcunobody` | SpaceMaster | Removes PCU. |
| `!ess admin unban` | Moderator | Unban a player from the game. |
| `!ess admin unmute` | Admin | Remove a chat mute from a player. |
| `!ess admin unprotect` | SpaceMaster | Remove damage and edit protection from a named or looked-at mechanical grid group. |
| `!ess admin unreserve` | Admin | Remove a player from the reserved slots list. |
| `!ess admin updatename` | Admin | Update an identity display name. |
| `!ess admin vote cancel` | Admin | Cancel the current vote. |
| `!ess admin vote debug` | Admin | Show vote state for admins. |
| `!ess admin vote reset` | Admin | Reset current and previous vote state. |
| `!ess admin voxels cleanup asteroids` | Admin | Reset asteroids without grids or players nearby. |
| `!ess admin voxels cleanup distant` | Admin | Reset asteroids without grids or players inside the radius. |
| `!ess admin voxels protect collisions` | Admin | Enable or disable protection from grid collision voxel deformation. |
| `!ess admin voxels protect meteors` | Admin | Enable or disable protection from meteor voxel deformation. |
| `!ess admin voxels protect missiles` | Admin | Enable or disable protection from missile voxel deformation. |
| `!ess admin voxels protect status` | Admin | Show voxel deformation protection settings. |
| `!ess admin voxels reset all` | Admin | Reset all voxel maps and planets. |
| `!ess admin voxels reset area` | Admin | Reset voxel damage in a radius around the caller. |
| `!ess admin voxels reset gps` | Admin | Reset voxel damage in a radius around a point: x y z, x:y:z or a pasted GPS string, then the radius. |
| `!ess admin voxels reset planet` | Admin | Reset one planet by storage name. |
| `!ess admin voxels reset planets` | Admin | Reset all planets. |
| `!ess admin worldpcu` | Admin | Show total world PCU. |
| `!ess admin zone` | Admin | Add or remove a player/faction from a nearby safe zone. |

## Notes

- `!ess admin` and `!ess admin help` list the admin commands available to the caller.
- `!ess help` lists every command available to the caller.
- `!help` is the host's cross-plugin command list.
- Command permission rules can further restrict any path; see the Permissions tab.
- If Essentials cannot apply its permission rules on a server, the log says so. While the rules are
  switched on, only Admins and Owners can then use commands, including those of other plugins.
  If that is not possible either, `!ess admin permissions on` leaves the rules off.
- The server console may run every command.
