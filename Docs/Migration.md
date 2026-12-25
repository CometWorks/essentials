# Migrating to Essentials

This page is for servers that run the main branch of Essentials and move to this version. Only
the config of the main branch imports; configs of other plugins are not read.

Torch is not supported. Essentials runs on Magnetar.

## Before you start

1. Stop the server and back up `UserData` (`Essentials.cfg`, `Essentials.Homes.xml` and
   `Essentials.KnownSteamIds.txt`).
2. Install this version in place of the old one.

## What imports

On the first start with no `UserData/Essentials/Essentials.cfg`, Essentials imports
`UserData/Essentials.cfg`, the config the main branch saves (root element `PluginConfig`). Every
setting comes over as it was. A file with any other root element is refused with an error and
left where it is. A file whose XML declaration names another encoding than the one it was saved
in (`utf-16` in a UTF-8 file) is still read.

To import by hand:

```
!ess admin importconfig
!ess admin importconfig check [path]
!ess admin importconfig apply [path]
```

`check` changes nothing and reports what would import. `apply` saves the new config, reads it back
to verify it, applies it to the running server, and only then archives the old file in
`UserData/Essentials/Imported/<timestamp>/`. Set `ImportMode` to `Delete` to remove it instead.
Any error keeps the old file. The report is written to
`UserData/Essentials/Essentials.import-report.txt`.

`Essentials.Homes.xml` and `Essentials.KnownSteamIds.txt` move into `UserData/Essentials/` on
their own the first time the plugin starts.

`!ess admin configcheck` validates the config that is running, for example after you edit it.

### Importing from the Quasar page

**Tools › Legacy import** on the Quasar page imports a config on demand. Drop the old file on the
page, or click the drop zone to pick it, then **Check** and **Import**. The file comes from the
admin's own computer: it is sent to the game server and read there in memory, and it is never
stored on the server. That is the way to import into a server in Docker or on another machine,
whose disk cannot see a path such as `C:\Users\...\Desktop\Essentials.cfg`. A dropped file is not
archived, because there is no server copy; files of up to 4 MB are accepted.

**Use a file already on the game server** finds `UserData/Essentials.cfg` (**Find legacy
configs**) or takes a path as the game server sees it. A path the server cannot find is reported as
"File not found on the game server". A server file is archived after the import as described above.

### On a cluster

A cluster that Quasar manages hands every node its settings, so nothing is imported there and an
import or an apply from the Essentials page is refused. Quasar keeps the values of the cluster's
plugin configuration only while a plugin's options stay the same. This version has more options, so
the cluster starts it on the defaults: note your values before the update and set them again in the
cluster's plugin configuration. The same goes for the way back.

The players' homes stay where they are in the cluster's shared storage. The exception is a cluster
with several hosts: versions up to 1.1.5 kept the homes set on a host without the shared folder in
that node's own `Essentials.Homes.xml`. This version reads only the shared storage, so players
have to set those homes again.

### Sens Essentials

Sens Essentials is a separate plugin with its own settings in `UserData/SensEssentials/`. They are
not imported: set what you need again on the Essentials page. Remove Sens Essentials from the
server's plugins then. With both, each shows its own message of the day, limits backpacks and runs
its own auto commands.

## Command changes

The main branch used the same `!ess` prefix, so only the admin commands move: `!ess kick` becomes
`!ess admin kick`, `!ess cleanup ...` becomes `!ess admin cleanup ...`, and so on for every command
that needs Moderator or higher. The player short roots `!fixship` and `!stone` are kept; there are
no other aliases or short roots. So `!reload` is now `!ess admin reload`, `!fixshipmod` is
`!ess admin fixship` and `!fixshipmodid` is `!ess admin fixship id`. The complete list is in the [command reference](Commands.md).

An auto command step that runs a command line keeps its text. An `!ess` line runs in Essentials;
any other line, such as `!PBLimiter requestpbshutdown 300`, is handed to Magnetar, which runs it as a
chat command of the server. Steps that ran an admin command under its old form must be edited to the
`!ess admin` form.

## Behaviour changes

- A Vote command now lasts as long as its `Interval` (blank still means `VoteDurationSeconds`),
  counts yes votes against the players online instead of against the votes cast, and holds a player
  back for `TriggerCount` seconds.
- A `PlayerCount` or `GridCount` command needs an `Interval` of at least `00:00:01` and checks the
  count that often.
- Times are `HH:MM:SS` or `D:HH:MM:SS`, so `24:00:00` is 24 hours and not 24 days, and a time that
  cannot be read stops its command or preset instead of becoming zero. See
  [Auto Commands](AutoCommands.md).
- `admin identity clean`, `purge` and `clear` return a player to a brand-new state, where the main
  branch removed the identity and left the grids without an owner:
  - The grids the player mostly owns (the most blocks across the ship, with rotors, hinges and
    pistons counted as one ship) are deleted. Their blocks on a ship somebody else mostly owns go
    to that owner.
  - Their offline character is removed, they leave their faction, and their GPS markers,
    reputation and credits are cleared.
  - `clean` and `clear` keep the identity; `purge` removes it, together with its Steam ID link, so
    a returning player starts fresh.
  - `clean` and `purge` need at least 1 day, never touch players who are online, and touch
    non-player identities only with `includeNpcs`. Every one of them still asks for the same
    command again to confirm, still skips players of the same or a higher rank, and keeps a ship
    that such a player owns blocks on.
- `admin faction remove` and the cleanup of empty factions kick the members (the founder last) and
  remove the faction's bank account.
- `admin sandbox clean` also removes the offline character of each identity it removes, and gives
  the blocks of removed identities to the owner of the ship, or to nobody when no owner is left.
- `admin econ take` reports the credits it really took, `admin econ give` says how many accounts
  stopped at the largest balance, `admin econ reset` uses the starting balance of the world, and
  `econ pay` refuses a payment the receiver cannot hold. Players are told on screen when their
  balance changes.

## Going back

Stop the server first.

1. The old config is in `UserData/Essentials/Imported/<timestamp>/`. Delete
   `UserData/Essentials/Essentials.cfg` and copy the old file back to `UserData/Essentials.cfg`.
2. Copy `Essentials.Homes.xml` from `UserData/Essentials/` back to `UserData/`, or the old version
   starts without the players' homes.
3. Start the old version.
