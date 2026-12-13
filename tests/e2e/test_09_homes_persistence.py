# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Homes through Quasar and the console, and what survives a restart.

A home needs a character to be added, so the image seeds a backup file
(tests/docker/seed/homes-backup.json) that Quasar's ``homes.restore`` imports.
Two fake players own the homes: 76561198000000101 has ``alpha`` and ``bravo``,
76561198000000102 has ``charlie``. The three homes carry ``updatedUtc`` 2099-01-01.
That is deliberate. The merge (ServerPlugin/Features/Administration/HomeMerge.cs) keeps a deletion
when its tombstone is at least as new as the home, so a home dated before a
delete never returns, and every delete in these tests (and in an earlier run on
the same data volume) leaves a tombstone dated now. A home dated 2099 is newer
than any of them, so ``homes.restore`` brings it back every time.

Quasar's central copy (EssentialsHomesSyncService, every 15 seconds) pushes
the merged homes back to the server when it changed or when the server
connects. Each test therefore seeds through ``seed``, which waits until the
central copy holds all three homes and lets the push finish, before it
deletes anything.

Homes are not reset between tests (the baseline resets grids and config only),
so every test starts with ``seed``. ``homes.backup`` writes the file that
``homes.restore`` reads; a test takes it only while all three seed homes exist,
so the file stays equal to the seed.

The restart test is the slowest test of the suite and the only caller of
``world.restart()``.

Not covered: ``!ess home add`` / ``del`` / ``list`` / ``goto`` (they need a
character), home cooldown and combat block (``goto``), the homes
``homes.export`` / ``homes.import`` companion calls (no Quasar operation
reaches them).
"""

from __future__ import annotations

import re
import time
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .harness import wait_for
from .quasar import QuasarError, as_dict, as_float, as_int, as_list, as_str

if TYPE_CHECKING:
    from collections.abc import Callable

    from .harness import Grid, World

pytestmark = pytest.mark.e2e

PLAYER_ONE = "76561198000000101"
PLAYER_TWO = "76561198000000102"
PLAYER_UNKNOWN = "76561198000000999"
Position = tuple[float, float, float]
SEED: dict[str, dict[str, Position]] = {
    PLAYER_ONE: {
        "alpha": (1000.5, 2000.25, 3000.125),
        "bravo": (-4000.0, 5000.5, 6000.75),
    },
    PLAYER_TWO: {"charlie": (7000.75, -8000.5, 9000.25)},
}
SEED_HOME_COUNT = 3
POSITION_TOLERANCE = 0.01
GRID_TOLERANCE = 5.0
CENTRAL_TIMEOUT = 120.0
CENTRAL_POLL_SECONDS = 1.0
SETTLE_SECONDS = 3.0
RESTORE_PATTERN = re.compile(
    r"Restored (\d+) home change\(s\) from (\d+) backup home\(s\)"
)
BACKUP_FILE = "essentials-homes-backup-"


def player_names(player: str) -> list[str]:
    """Return the names of the seed homes of a player."""
    return sorted(SEED[player])


def homes_of(world: World, player: str) -> dict[str, Position]:
    """Return ``homes.list`` of a player as ``name -> position``."""
    answer = world.client.essentials(
        "homes.list", {"serverId": world.server_id, "player": player}
    )
    found: dict[str, Position] = {}
    for row in as_list(answer.get("homes"), "homes"):
        data = as_dict(row, "home")
        found[as_str(data.get("name"), "name")] = (
            as_float(data.get("x"), "x"),
            as_float(data.get("y"), "y"),
            as_float(data.get("z"), "z"),
        )
    return found


def expect_homes(world: World, player: str, names: list[str]) -> None:
    """Expect a player to have exactly these seed homes, at their seed positions."""
    found = homes_of(world, player)
    expect_equal(sorted(found), sorted(names), f"homes of {player}")
    for name in names:
        for actual, wanted in zip(found[name], SEED[player][name], strict=True):
            expect(
                abs(actual - wanted) <= POSITION_TOLERANCE,
                f"{player}/{name}: position {found[name]} is not {SEED[player][name]}",
            )


def expect_seeded(world: World) -> None:
    """Expect both fake players to have all of their seed homes."""
    expect_homes(world, PLAYER_ONE, player_names(PLAYER_ONE))
    expect_homes(world, PLAYER_TWO, player_names(PLAYER_TWO))


def restore(world: World) -> tuple[int, int, str]:
    """Run ``homes.restore``; return the changes, the offered homes and the notice."""
    answer = world.client.essentials("homes.restore", {"serverId": world.server_id})
    notice = as_str(answer.get("notice"), "notice")
    found = RESTORE_PATTERN.search(notice)
    if found is None:
        message = f"unexpected homes.restore notice: {notice!r}"
        raise AssertionError(message)
    return int(found.group(1)), int(found.group(2)), notice


def central_home_count(world: World) -> int:
    """Return how many homes Quasar's central copy holds."""
    return as_int(world.state().get("centralHomeCount"), "centralHomeCount")


def seed(world: World) -> None:
    """Restore the seed homes and wait until Quasar's central copy has them.

    When the central copy already holds them, nothing is pending and the wait
    is skipped.
    """
    known = central_home_count(world) >= SEED_HOME_COUNT
    restore(world)
    if not known:
        wait_for(
            lambda: central_home_count(world) >= SEED_HOME_COUNT,
            "the central homes copy to hold the seed homes",
            CENTRAL_TIMEOUT,
            CENTRAL_POLL_SECONDS,
        )
        time.sleep(SETTLE_SECONDS)
    expect_seeded(world)


def refusal_of(action: Callable[[], object]) -> str:
    """Run ``action``, which Quasar must refuse, and return the refusal text."""
    try:
        action()
    except QuasarError as error:
        return str(error)
    message = "the call was accepted but Quasar had to refuse it"
    raise AssertionError(message)


def delete_home(world: World, player: str, home: str) -> str:
    """Run ``homes.delete`` and return its notice."""
    answer = world.client.essentials(
        "homes.delete", {"serverId": world.server_id, "player": player, "home": home}
    )
    return as_str(answer.get("notice"), "notice")


def clear_homes(world: World, player: str) -> str:
    """Run ``homes.clear`` and return its notice."""
    answer = world.client.essentials(
        "homes.clear", {"serverId": world.server_id, "player": player}
    )
    return as_str(answer.get("notice"), "notice")


def config_value(world: World, name: str) -> object:
    """Return a value of the live config as ``state.read`` shows it."""
    config = as_dict(world.state().get("config"), "config")
    for key, value in config.items():
        if key.lower() == name.lower():
            return value
    message = f"the config has no value {name!r}"
    raise AssertionError(message)


# Restore and list ------------------------------------------------------------


def test_restore_imports_the_seed_homes(world: World) -> None:
    """``homes.restore`` imports the backup file: names and positions are listed."""
    changed, offered, notice = restore(world)
    expect_equal(offered, SEED_HOME_COUNT, "homes in the backup file")
    expect(0 <= changed <= SEED_HOME_COUNT, f"unexpected change count: {notice}")
    expect_not_in("rank limit", notice, "homes.restore notice")
    expect_seeded(world)
    expect_equal(world.state().get("homesWarning", ""), "", "homesWarning")


def test_restore_twice_changes_nothing(world: World) -> None:
    """A second restore finds every home already as new as the file."""
    seed(world)
    changed, offered, _ = restore(world)
    expect_equal(changed, 0, "changes of the second restore")
    expect_equal(offered, SEED_HOME_COUNT, "homes in the backup file")


def test_list_of_an_unknown_steam_id_is_empty(world: World) -> None:
    """A Steam id without homes lists nothing."""
    expect_equal(homes_of(world, PLAYER_UNKNOWN), {}, "homes of an unknown player")


def test_list_of_an_unknown_name_is_refused(world: World) -> None:
    """A name that matches no identity is refused."""
    name = world.unique("nobody")
    text = refusal_of(lambda: homes_of(world, name))
    expect_in("was not found", text, "refusal of homes.list")


# Delete and clear through Quasar ---------------------------------------------


@pytest.mark.parametrize("typed", ["bravo", "BRAVO"], ids=["exact", "upper-case"])
def test_delete_removes_one_home(world: World, typed: str) -> None:
    """``homes.delete`` removes one home, whatever the case, and no other."""
    seed(world)
    notice = delete_home(world, PLAYER_ONE, typed)
    expect_in(f"Deleted home '{typed}'", notice, "homes.delete notice")
    expect_homes(world, PLAYER_ONE, ["alpha"])
    expect_homes(world, PLAYER_TWO, ["charlie"])
    text = refusal_of(lambda: delete_home(world, PLAYER_ONE, typed))
    expect_in("has no home named", text, "second homes.delete")


def test_clear_removes_every_home_of_one_player(world: World) -> None:
    """``homes.clear`` empties one player and leaves the other alone."""
    seed(world)
    notice = clear_homes(world, PLAYER_ONE)
    expect_in("Deleted every home", notice, "homes.clear notice")
    expect_homes(world, PLAYER_ONE, [])
    expect_homes(world, PLAYER_TWO, ["charlie"])
    again = clear_homes(world, PLAYER_ONE)
    expect_in("Deleted every home", again, "second homes.clear notice")


# Backup and restore ----------------------------------------------------------


def test_backup_then_restore_brings_deleted_homes_back(world: World) -> None:
    """A restore re-adds homes that are newer than the tombstone of their delete."""
    seed(world)
    saved = world.client.essentials("homes.backup", {"serverId": world.server_id})
    notice = as_str(saved.get("notice"), "notice")
    expect_in("Homes backed up to", notice, "homes.backup notice")
    expect_in(f"{BACKUP_FILE}{world.server_id}.json", notice, "homes.backup path")
    expect_in("essentials-homes-backups", notice, "homes.backup folder")

    delete_home(world, PLAYER_ONE, "alpha")
    clear_homes(world, PLAYER_TWO)
    expect_homes(world, PLAYER_ONE, ["bravo"])
    expect_homes(world, PLAYER_TWO, [])

    changed, offered, _ = restore(world)
    expect_equal(changed, 2, "homes the restore brought back")
    expect_equal(offered, SEED_HOME_COUNT, "homes in the backup")
    expect_seeded(world)


def test_restore_respects_the_rank_limit(
    world: World, default_config: dict[str, object]
) -> None:
    """A player over the home limit gets the first homes; the rest are reported."""
    seed(world)
    config = dict(default_config)
    config["MaxHomesPerPlayer"] = 1
    world.apply_config(config)
    clear_homes(world, PLAYER_ONE)

    changed, offered, notice = restore(world)
    expect_equal(offered, SEED_HOME_COUNT, "homes in the backup")
    expect_equal(changed, 1, "homes the restore added")
    expect_in("were not applied", notice, "homes.restore notice")
    expect_in("rank limit", notice, "homes.restore notice")
    expect_homes(world, PLAYER_ONE, ["alpha"])
    expect_homes(world, PLAYER_TWO, ["charlie"])


# The admin commands, run as the console --------------------------------------


def test_admin_homes_list_names_the_homes(world: World) -> None:
    """``!ess admin homes list <steam id>`` lists a player's homes with positions."""
    seed(world)
    text = world.ess_text(f"!ess admin homes list {PLAYER_ONE}")
    expect_in(f"({PLAYER_ONE})", text, "header of the list")
    expect_in("alpha: ", text, "alpha with its position")
    expect_in("bravo: ", text, "bravo with its position")
    expect_not_in("charlie", text, "the list of the other player")


def test_admin_homes_list_of_a_player_without_homes(world: World) -> None:
    """A Steam id without homes gets the empty answer."""
    text = world.ess_text(f"!ess admin homes list {PLAYER_UNKNOWN}")
    expect_in("has no homes.", text, "list of a player without homes")


def test_admin_homes_delete_removes_one_home(world: World) -> None:
    """``!ess admin homes delete`` removes the home; Quasar's list shows it gone."""
    seed(world)
    text = world.ess_text(f"!ess admin homes delete {PLAYER_ONE} alpha")
    expect_in("Deleted home 'alpha' of", text, "delete reply")
    expect_homes(world, PLAYER_ONE, ["bravo"])
    again = world.ess_text(f"!ess admin homes delete {PLAYER_ONE} alpha")
    expect_in("has no home named 'alpha'", again, "second delete reply")


def test_admin_homes_clear_removes_every_home(world: World) -> None:
    """``!ess admin homes clear`` empties the player and reports the count."""
    seed(world)
    text = world.ess_text(f"!ess admin homes clear {PLAYER_ONE}")
    expect_in("Deleted 2 home(s) of", text, "clear reply")
    expect_homes(world, PLAYER_ONE, [])
    expect_homes(world, PLAYER_TWO, ["charlie"])
    again = world.ess_text(f"!ess admin homes clear {PLAYER_ONE}")
    expect_in("Deleted 0 home(s) of", again, "second clear reply")


# The test world runs with OnlineMode off, where the game reports every Steam id
# as Owner, so the rank guard refuses an Admin just as it refuses an Owner.
@pytest.mark.parametrize(
    "level", ["None", "Scripter", "Moderator", "SpaceMaster", "Admin", "Owner"]
)
def test_admin_homes_clear_needs_the_admin_level(
    world: World, level: str
) -> None:
    """Clear is refused below Admin, and by the Owner rank of the target above it."""
    seed(world)
    caller = world.identity(world.unique("caller"))
    replies = world.as_caller(
        caller.identity_id, level, f"!ess admin homes clear {PLAYER_TWO}"
    )
    text = "\n".join(replies)
    if level in ("None", "Scripter", "Moderator", "SpaceMaster"):
        expect_in(
            "You do not have permission to use that command.",
            text,
            f"reply of {level}",
        )
    else:
        expect_in(
            "their rank (Owner) is the same as or higher than yours",
            text,
            f"reply of {level}",
        )
    expect_not_in("Deleted", text, "reply of the refused caller")
    expect_homes(world, PLAYER_TWO, ["charlie"])


# Saving and persistence ------------------------------------------------------


def test_admin_save_command_saves_the_world(world: World) -> None:
    """``!ess admin save`` saves the world as the console."""
    text = world.ess_text("!ess admin save")
    expect_in("World saved.", text, "reply of !ess admin save")


def expect_same_grid(before: Grid, after: Grid) -> None:
    """Expect a grid after a restart to be the grid that was saved."""
    expect_equal(after.size, before.size, f"size of {before.name}")
    expect_equal(after.static, before.static, f"static of {before.name}")
    expect_equal(after.blocks, before.blocks, f"blocks of {before.name}")
    expect_equal(after.types, before.types, f"block types of {before.name}")
    expect_equal(after.owners, before.owners, f"owners of {before.name}")
    for left, right in zip(after.position, before.position, strict=True):
        expect(
            abs(left - right) <= GRID_TOLERANCE,
            f"{before.name} moved from {before.position} to {after.position}",
        )


# This is the slowest test of the suite: Quasar saves the world, stops the
# server and starts it again, and the test waits until both plugins answer.
# It is the only test that restarts the server.
def test_homes_grids_and_config_survive_a_restart(
    world: World, default_config: dict[str, object]
) -> None:
    """After a save and a restart the homes, two grids and a config value remain.

    The homes are listed again from the server's own file and from Quasar's
    central copy, which pushes its homes when the server connects, so this
    cannot tell the two apart.
    """
    seed(world)
    owner = world.identity(world.unique("owner"))
    ship = world.unique("persist-ship")
    station = world.unique("persist-station")
    world.grid("ship-small", ship, owner.identity_id)
    world.grid("station-small", station, owner.identity_id, static=True)
    ship_before = world.require_grid(ship)
    station_before = world.require_grid(station)
    expect(station_before.static, "the station was not spawned static")
    expect(ship_before.blocks > 0, "the ship has no blocks")

    config = dict(default_config)
    config["PublicBalances"] = False
    world.apply_config(config)
    expect(
        config_value(world, "PublicBalances") is False, "value before restart"
    )

    world.save()
    world.restart()

    expect_same_grid(ship_before, world.require_grid(ship))
    expect_same_grid(station_before, world.require_grid(station))
    expect_seeded(world)
    expect(
        config_value(world, "PublicBalances") is False, "value after restart"
    )
