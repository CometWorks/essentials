# Auto Commands

Auto commands are named sequences of server actions that run on a schedule or in
response to a condition — timed restarts, cleanup passes, MOTD reminders,
warning countdowns before a shutdown, player votes, and so on.

Everything is configured from the **Auto Commands** tab in the Quasar web UI
(rendered from the `PluginConfig` schema). There are **no auto commands by
default** — a fresh install runs nothing until you add some.

## Concepts

An **auto command** has a name, a **trigger** that decides when it starts, and an
ordered list of **steps**. When the trigger fires, the steps run top to bottom.

A **step** does one thing — announce a message, run a server command, save,
restart, etc. — and may run an optional **shell script** first. Between steps the
sequence waits the step's **delay**.

```
AutoCommand "Restart"           ← name (used by !ess admin runauto and RunAuto steps)
  Trigger   = Scheduled          ← when it starts
  Interval  = 04:00:00           ← 4 AM (time of day for Scheduled)
  DayOfWeek = All
  Steps:
    1. Announce "Restart in 5 minutes"   delay 04:00
    2. Announce "Restart in 1 minute"    delay 00:50
    3. Notify   "Saving and restarting"  delay 00:10
    4. Restart                            (structured action — restarts now)
```

## Cloning an auto command

Every list in the Quasar config editor (auto commands, block presets, cleanup presets and the
lists inside them) has a **Clone** button next to **Add** and the trash button. Clone puts a
deep copy of the entry directly below it and moves the focus to the copy. Nothing is saved
until you click **Apply changes**.

- The copy of an auto command is named like the original plus ` copy` (` copy 2`, ` copy 3`
  and so on when that name is taken), so names stay unique. Its id is left empty and the
  server generates a new one.
- A cloned auto command **starts disabled**: its trigger is set to `Disabled`, so two
  identical triggers never fire twice. Its steps, interval, `Compare`, `TriggerRatio`,
  `TriggerCount`, `HysteresisEnabled` and `HysteresisRatio` are copied unchanged; pick a
  trigger again to turn the copy on.
- A **`SimSpeed` command is the exception**: its copy keeps the `SimSpeed` trigger, so a clone
  made on the [Sim speed sub tab](#sim-speed-sub-tab) stays on that tab. The copy has the same
  threshold, duration, cooldown, hysteresis settings and steps as the original and runs as
  soon as it is applied, so change its settings or its trigger if the two are not meant to
  fire together.
- Presets get the same name rule. Steps, targets, conditions and items have no name and are
  copied as they are.

## Triggers

Set the `Trigger` field on each auto command.

`DayOfWeek` is a flags field. `All` means every day; combine names such as
`Tuesday, Wednesday` to run on several days. The Quasar editor shows one
checkbox per day instead of a single-choice dropdown.

| Trigger | When it runs | Relevant fields |
|---|---|---|
| **Disabled** | Never on its own. Still runnable via `!ess admin runauto <name>` or a `RunAuto` step. | — |
| **OnStart** | Once per world load, on its first tick. Adding or editing one while the world runs does not run it; it runs after the next world load. | — |
| **Timed** | Repeatedly, every `Interval`. | `Interval` (at least 1 second) |
| **Scheduled** | At a time of day, on one or more days. | `Interval` (time of day), `DayOfWeek` (flags; `All` or any combination such as `Tuesday, Wednesday`) |
| **Vote** | When a player vote passes (see [Voting](#voting)). Not started automatically. | `TriggerRatio` (share of online players that must vote yes), `Interval` (how long the vote lasts), `TriggerCount` (seconds before the same player may start another vote) |
| **PlayerCount** | When the online player count satisfies `Compare TriggerCount` at a check. | `Compare`, `TriggerCount`, `Interval` (how often the count is checked, at least 1 second, required) |
| **GridCount** | When the grid count satisfies `Compare TriggerCount` at a check. | `Compare`, `TriggerCount`, `Interval` (how often the count is checked, at least 1 second, required) |
| **SimSpeed** | While simulation speed satisfies `Compare TriggerRatio` for `TriggerCount` seconds. | `Compare`, `TriggerRatio`, `TriggerCount` (seconds held), `Interval` (cooldown), `HysteresisEnabled`, `HysteresisRatio` (see [Sim speed hysteresis](#sim-speed-hysteresis)) |

Notes:

- **Compare** is `LessThan`, `GreaterThan` or `Equal`. For `PlayerCount`/`GridCount`
  it compares the live count to `TriggerCount`; for `SimSpeed` it compares the
  simulation ratio (capped at 1.0) to `TriggerRatio`.
- For `PlayerCount` and `GridCount`, `Interval` is **how often the count is
  checked**: once per `Interval`, whatever the answer. It is required and must be
  at least `00:00:01`; a command with a blank or shorter `Interval` does not run, and
  `!ess admin listauto` shows why. A count that matches only between two checks starts
  nothing. A trigger does not start a new run while its previous run is still going.
  Cancelling a run puts the next check one `Interval` later.
- For `SimSpeed`, `Interval` is the **cooldown** after a run (one minute when left blank in
  a config saved earlier; a new event gets `00:00:30`), and `TriggerCount` is the number of
  seconds the condition must hold continuously before the command fires (a debounce
  against momentary lag; a new event gets 5). The hold is counted only after the cooldown has
  passed, and starts over while a run of the command is going. See [Sim speed timing](#sim-speed-timing).
- A trigger does not start a second run while one is going, apart from `Timed` and
  `Scheduled`, which keep their own schedule. A manual start with
  `!ess admin runauto` can have several runs of one command going at once, up to
  **8**; the ninth is refused. Different commands (including ones started via `RunAuto`)
  run concurrently.
- A command with a problem does not run on its own, and says why in `!ess admin listauto`
  and once in the log. Problems are: no steps on a command whose trigger is not `SimSpeed`,
  an `Interval` that is not a time or not
  suitable for the trigger, a step `Delay` that is not a time, and, for `SimSpeed`, a
  `TriggerRatio` or hysteresis ratio outside 0 to 1. A `Timed` command that had no steps
  runs as soon as it has some; a `Scheduled` one does so the same day when its time has
  passed, and otherwise waits for its next time.
- A `SimSpeed` event may be saved without steps so its heuristic can be configured first.
  It does not run until steps are added on its card in **Auto Commands › Commands** or
  **Auto Commands › Sim speed**; the card marks it **Will not run: it has no steps.**
- Triggers are evaluated about once per second; running sequences advance every
  frame.

### Time format

Every time setting, the `Interval` of a command, the `Delay` of a step and the `Delay` of a
preset item or target, is written the same way:

- `HH:MM:SS`, for example `00:05:00`. The hours may pass 23, so **`24:00:00` is 24 hours** and
  `48:00:00` is two days.
- `D:HH:MM:SS` with days in front, for example `1:00:00:00` for one day. The hours are 00 to 23 in
  this form. `1.00:00:00`, as older configs write it, is read as well.
- Minutes and seconds are 00 to 59. There are no fractions of a second, no signs and no
  other text. The smallest step is a second.

A `Delay` may be left blank, which means no wait. Anything else that is not a time is **refused, not
guessed**: a step `Delay` that cannot be read blocks the whole command (a restart countdown with
a typo in one delay would otherwise run all its steps back to back), a preset with such a
delay does not run, and `!ess admin configcheck` reports the field.
Earlier versions read `24:00:00` as 24 days; check any such value.

### Sim speed timing

A `SimSpeed` event runs only after the condition has held for the whole `TriggerCount` seconds.

- After a run, nothing is counted during the cooldown (`Interval`). The hold timer starts when the
  cooldown ends, so after a run at 0 s with a 30 s cooldown and a 5 s hold, the next run is at 35 s at
  the earliest, not at 30 s.
- While a run of the command is going, the hold timer is kept at zero and starts again after the
  run.
- Cancelling a run does not end the cooldown.
- A new event on the Sim speed sub tab starts with a hold of 5 seconds and a cooldown of `00:00:30`.
  Saved events keep their values; one with a blank `Interval` keeps the one minute cooldown.

### Sim speed hysteresis

Hysteresis prevents rapid re-triggering when sim speed hovers near the ratio. It is opt-in: leave
it off unless sim speed fluctuation causes repeated runs, and start with `TriggerCount` and
`Interval` first. With it off, a `SimSpeed` command behaves exactly as described above.

| Field | Meaning | Default |
|---|---|---|
| **HysteresisEnabled** | After the command has run, sim speed must recover past `HysteresisRatio` before the command can run again. | off |
| **HysteresisRatio** | The recovery ratio, 0 to 1 (0.7 = 70%). Used only when hysteresis is enabled. A value of 0 (or unset) means 0.7. | 0.7 |

How it works:

- The command **arms** on its own the first time, with no recovery needed. When it runs with
  hysteresis on, it disarms.
- **Recovery** is the opposite direction of `Compare`: with `LessThan` sim speed must rise **above**
  `HysteresisRatio`, with `GreaterThan` it must fall **below** it. Only a sample that no longer
  satisfies the trigger condition can recover it.
- While disarmed, sim speed that stays past `TriggerRatio`, or hovers between `TriggerRatio` and
  `HysteresisRatio`, never runs the command again, however long it lasts. No hold time builds up
  while it is disarmed.
- A recovery **during the cooldown counts**. The cooldown (`Interval`) only delays the next run: a
  command that recovered at once still waits until the cooldown has passed, and then for the hold
  time (see [Sim speed timing](#sim-speed-timing)).
- A run that could not start because the command was already running does not disarm it.
- Changing the trigger, or a new world, forgets the state, so the command is armed again. Editing
  the cooldown keeps it. Turning hysteresis off releases a command that is waiting for a recovery.
- `HysteresisRatio` must be a number from 0 to 1 on a `SimSpeed` command. Otherwise the Quasar
  editor refuses to save, `!ess admin configcheck` reports it, and the command does not run.

Example: `Compare = LessThan`, `TriggerRatio = 0.4`, `HysteresisRatio = 0.7`. The command runs once
sim speed has stayed below 40% for `TriggerCount` seconds. It cannot run again until sim speed has
risen above 70%, however much it bounces between 30% and 50% meanwhile.

### Sim speed sub tab

**Auto Commands › Sim speed** in the Quasar page lists the auto commands whose trigger is
`SimSpeed`. It is a filtered view of the same auto command list, not a second list: an event
added there appears in **Auto Commands › Commands** with the `SimSpeed` trigger, and changing
the trigger of an auto command there moves it into or out of the Sim speed view. The edits stay
in the editor until you click **Apply changes**, on either view. **Add**, **Clone** and the
trash button work as in the other lists, with one card per event; a clone keeps the `SimSpeed`
trigger (see [Cloning](#cloning-an-auto-command)).

Each event shows these fields, in the same master-detail editor as the other auto commands:

| Field | Stored in | Notes |
|---|---|---|
| **Name** | `Name` | Required and unique among all auto commands. |
| **Compare** | `Compare` | Less than or Greater than; sim speed does not accept Equal. |
| **Threshold ratio (0 to 1)** | `TriggerRatio` | A number from 0 to 1 (0.7 = 70%). |
| **Duration (seconds)** | `TriggerCount` | How long the condition must hold before the event runs, in whole seconds (5 by default; 0 is allowed). |
| **Cooldown (HH:MM:SS)** | `Interval` | The wait before the event can run again, `HH:MM:SS` (hours 00 to 23) or `D:HH:MM:SS`, at least `00:00:01`. `HH:MM:SS` is stored as typed; `D:HH:MM:SS` is stored as `D.HH:MM:SS`. |
| **Enable Hysteresis** | `HysteresisEnabled` | Off by default; see [Sim speed hysteresis](#sim-speed-hysteresis). |
| **Recovery Ratio** | `HysteresisRatio` | A number from 0 to 1 (0.7 by default). |
| **Steps** | `Steps` | The event's steps, the same list the Commands view shows. |

A new event is Less than 0.7 for 5 seconds, with a cooldown of `00:00:30`, no hysteresis,
a recovery ratio of 0.7 and no steps. The view shows the heuristic and the steps of the same
entry; the shared editor also shows the trigger and the advanced `Id`, and each event can be
saved without steps.

A value the server refuses (a ratio outside 0 to 1, a cooldown that is not a time, an empty
or repeated name) stays in the editor and the row shows a warning with the reason. A cooldown
that cannot be read is also marked at the field. **Apply changes** is then refused with the
server's message and the saved config stays as it was; correct the value and apply again.

## Steps and actions

Each step has these fields:

| Field | Meaning |
|---|---|
| **Action** | What the step does (see table below). |
| **Command** | The command line (for `Command`), the message text (for `Announce`/`Notify`), or the auto-command name (for `RunAuto`). |
| **Color** | Optional colour for `Announce` — `R G B` (0–255) or a name like `Red`, `Cyan`, `Yellow`. Existing `Notify` steps use `Red`, `Green`, or `Blue` from this field when `NotifyFont` is `Default`. |
| **NotifyFont** | HUD font for `Notify`: `White`, `Red`, `Green`, `Blue`, `DarkBlue`, or `Monospace`. `Default` keeps existing Color behavior, falling back to White. |
| **NotifyDurationMs** | `Notify` on-screen time in milliseconds (0 = 5000). |
| **ShellScript** | Optional shell command/script run **before** the action. |
| **ShellTimeoutSeconds** | Max seconds to wait for the shell script (0 = wait indefinitely). |
| **Delay** | Time to wait **after** this step before the next one (`HH:MM:SS` or `D:HH:MM:SS`, see [Time format](#time-format)). Blank means no wait. |

The vanilla HUD notification API accepts only a font name, with no RGB tint
parameter. `Monospace` uses its native appearance; `Color` does not tint it.

| Action | Effect |
|---|---|
| **Command** | Runs the `Command` line as a server chat command: an `!ess …` command, or a command of another plugin or the host (see below). |
| **Announce** | Sends `Command` to every player's chat, in `Color` if set. |
| **Notify** | Shows `Command` as a HUD notification to all players for `NotifyDurationMs`, using `NotifyFont`. |
| **Save** | Saves the world (no restart). |
| **ReloadConfig** | Saves, then reloads the dedicated-server config (MOTD etc.). |
| **Restart** | Saves and restarts the server process **immediately**. |
| **Stop** | Saves and stops the server process **immediately**. |
| **RunAuto** | Starts another auto command by name (`Command` holds the name). Chains sequences. |
| **None** | Does nothing — useful for a pure delay or a shell-only step. |

### Command-line steps

The `Command` action runs the line as the server (full permissions). An `!ess …`
line goes through Essentials' own command pipeline. Any other line, such as
`!PBLimiter requestpbshutdown 300`, is handed to Magnetar, which runs it as a chat
command of the server, so the plugin that owns it handles it. A line that nothing
answers is logged as unrecognised. Prefer the structured actions (`Announce`,
`Notify`, `Save`, `Restart`, …) for the common cases. A leading `!` is optional in
the `Command` field.

### Shell scripts

If `ShellScript` is set, it runs before the step's action. The sequence waits for
the process to exit before running the action and moving on — **without blocking
the server** (it is polled across frames). On Linux it runs via `/bin/sh -c`, on
Windows via `cmd.exe /c`. Set `ShellTimeoutSeconds` to bound a hung script; `0`
waits indefinitely. This is the extensibility escape hatch: back up a world,
ping an external API, post to Discord, etc., before continuing.

### Delays and timing

`Delay` is the wait **after** a step, before the next one, so the **first step
runs immediately**. A typical countdown
puts the announcement on the step and the gap on its delay:

```
Announce "Restart in 5 minutes"   Delay 00:04:00
Announce "Restart in 1 minute"    Delay 00:01:00
Restart
```

## Restart and shutdown sequences

The plugin can run a warning/countdown sequence when an admin asks the server to
restart or stop, instead of going down instantly.

1. Create an auto command (any name, trigger `Disabled` is fine) whose steps warn
   players and **end with a `Restart` (or `Stop`) action**.
2. Set **OnRestartSequence** / **OnShutdownSequence** (under **Auto Commands ›
   Countdowns**) to that command's name.

Now `!ess admin restart` runs the named countdown, and its final `Restart` step takes
the server down. `!ess admin stop` works the same way with `OnShutdownSequence`.

- `!ess admin restart now` / `!ess admin stop now` skips the sequence and acts immediately.
- When **no** sequence is configured, both commands act immediately.
- A second `!ess admin restart` (or `stop`) while the countdown is still running does not start
  a second countdown: it restarts (or stops) at once.
- To avoid a loop, the final step uses the structured `Restart`/`Stop` action (or
  `!ess admin restart now`). A plain `!ess admin restart` issued **from inside a sequence**
  always restarts immediately, so it is also safe.

## Voting

`Vote`-triggered commands let players collectively start an auto command.

- `!ess vote <name>` starts a vote for the `Vote` command called `<name>` (names are not case
  sensitive). The player who starts it has voted **yes**. Everyone is told in chat, and on the HUD
  for 15 seconds.
- `!ess vote yes` adds your vote. `!ess vote no` takes your yes back. `!ess vote list` lists the
  configured vote commands. The console cannot vote.
- The vote **lasts `Interval`**. When `Interval` is blank it lasts **VoteDurationSeconds**
  (configurable, default 60, at least 5).
- It passes when the yes votes are at least **`TriggerRatio`** of the players **online when the vote
  ends** (`yes / online`). With a ratio of 0.5 and four players online, two yes votes are needed.
  Staying out of it counts as a no, so a lone starter does not pass a vote when other players
  are online, unless the ratio is 0. The named command then runs.
- **`TriggerCount` is a cooldown in seconds** for the player who started the vote: that player
  cannot start another vote (of any command) until it has passed, and is told how long is left. `0`
  means none. `!ess admin vote reset` clears every cooldown.
- Everyone is told how long is left at each whole minute and for each of the last ten seconds, and
  then whether the vote **succeeded** or **failed**. A vote that passes but cannot start its
  command, because the command was cancelled, switched to another trigger or given a problem since
  the vote began, is announced as passed but not started, and the command does not run.
- If every yes is taken back, the vote is **cancelled** at the next check.
- A command with a [problem](#triggers) (a ratio outside 0 to 1, an `Interval` that is not a time,
  a step `Delay` that is not a time, no steps) cannot be voted on. A command that fails while
  its trigger is evaluated is logged, at most once a minute, and the other commands carry on.

- **Enabled** (the plugin-wide switch) stops only the triggers. Votes and manual runs work while it
  is off.
- A vote that is running when the world unloads is ended, and the cooldowns stay.

Only one vote runs at a time. Admins can use `!ess admin vote cancel`, `!ess admin vote debug` and
`!ess admin vote reset`.

## Admin commands

These `!ess` commands (also usable as `Command` steps) drive auto commands and
server lifecycle. See [Commands.md](Commands.md) for the full reference.

| Command | Purpose |
|---|---|
| `!ess admin runauto <name>` | Start an auto command now, regardless of its trigger. It may be running already: up to 8 runs of one command can go at once. When it does not start, the reply says why: no steps, no world loaded, a step delay that is not a time, too many runs, or an unknown name. |
| `!ess admin cancelauto <name>` | Cancel running instances of an auto command. |
| `!ess admin listauto` | List configured and running auto commands. |
| `!ess admin say <message>` | Broadcast a plain chat message to all players. |
| `!ess admin broadcast <message>` | Broadcast a highlighted chat message. |
| `!ess admin notify <message> [ms] [font]` | Show a HUD notification to all players. |
| `!ess admin save` / `!ess admin reload` | Save the world / save and reload the dedicated config. |
| `!ess admin restart [now]` / `!ess admin stop [now]` | Restart / stop, via the configured sequence or immediately. |
| `!ess vote <name>` / `yes` / `no` / `list` | Player voting. |

## Examples

### Hourly information reminder (Timed)

```
Name     = Info Timer
Trigger  = Timed
Interval = 01:00:00
Steps:
  Action=Announce  Command="Type !ess help to see available commands"  Delay=00:00:00
```

### Nightly restart with a countdown (Scheduled)

```
Name      = Nightly Restart
Trigger   = Scheduled
Interval  = 04:00:00
DayOfWeek = All
Steps:
  Action=Announce Command="Server restarts in 5 minutes" Color="255 200 0" Delay=00:04:00
  Action=Announce Command="Server restarts in 1 minute"  Color="255 120 0" Delay=00:00:50
  Action=Notify   Command="Saving and restarting now"    NotifyFont=Red NotifyDurationMs=10000 Delay=00:00:10
  Action=Restart
```

Point **OnRestartSequence** at `Nightly Restart` to reuse it for `!ess admin restart`.

### Cleanup when simulation drops (SimSpeed → RunAuto)

```
Name         = LowSimCleanup
Trigger      = SimSpeed
Compare      = LessThan
TriggerRatio = 0.6          # fire when sim speed < 60%
TriggerCount = 30           # ...sustained for 30 seconds
Interval     = 00:10:00     # then wait 10 min before it can run again (the hold counts after that)
HysteresisEnabled = true    # optional: after a run, sim speed must first rise above...
HysteresisRatio   = 0.8     # ...80% before it can run again
Steps:
  Action=Announce Command="Low performance detected, running cleanup" Delay=00:00:05
  Action=RunAuto  Command="Cleanup"      # a separate Disabled command with the cleanup steps
```

### Backup before restart (shell script)

```
Steps:
  Action=Announce Command="Backing up the world" ShellScript="/opt/se/backup.sh" ShellTimeoutSeconds=300 Delay=00:00:02
  Action=Restart
```

## Converting Existing Sequences

The model maps almost one-to-one. The main differences:

- **Commands of other plugins keep working** (`!PBLimiter …` and similar): Magnetar
  runs them. Commands that Essentials replaces move to `!ess …` or to the
  structured actions (`Announce`, `Notify`, `Save`, `Restart`, `Stop`).
- Command lines use the same `!ess` / `!ess admin` namespace as chat. A
  `RunAuto` step names another auto command, for example `Command = X`.
- `!say` / `!broadcast` / `!notify` → the `Announce` / `Notify` actions, or
  `!ess admin say` / `!ess admin broadcast` / `!ess admin notify`.
- `!restart` / `!stop` → the `Restart` / `Stop` actions, or `!ess admin restart` /
  `!ess admin stop` (configured as the restart/shutdown sequence).
- Older XML config files do **not** auto-import when their root model differs;
  re-create the sequences under **Auto Commands › Countdowns**.

## Limits

- Auto commands act on the **global** chat channel and on all players.
- A command-line step of another plugin runs only when that plugin is loaded.
- A 20-minute "delay" is a real 20-minute wait inside the sequence — keep an eye
  on overlapping schedules.
