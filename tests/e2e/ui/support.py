# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""What the browser tests read from the server to check what the page says.

The page shows and changes the server through Quasar's operations. These helpers
read the same state through the same operations (``state.read``,
``profiles.list``, ``homes.list``) and the helper plugin's ``!e2e dump``, so a
test can compare what the page claims with what the server holds.
"""

from __future__ import annotations

import contextlib
from typing import TYPE_CHECKING

from tests.e2e.harness import wait_for
from tests.e2e.quasar import QuasarError, as_dict, as_float, as_int, as_list, as_str

if TYPE_CHECKING:
    from tests.e2e.harness import World

PLAYER_ONE = "76561198000000101"
PLAYER_TWO = "76561198000000102"
SEED_HOME_COUNT = 3
SEED_HOMES: dict[str, tuple[str, ...]] = {
    PLAYER_ONE: ("alpha", "bravo"),
    PLAYER_TWO: ("charlie",),
}
CENTRAL_TIMEOUT = 120.0
CENTRAL_POLL_SECONDS = 1.0


def live_config(world: World) -> dict[str, object]:
    """Return the config the server holds, as ``state.read`` reports it."""
    return as_dict(world.state().get("config"), "config")


def config_entry(world: World, name: str) -> object:
    """Return one value of the live config; the case of the name does not matter."""
    for key, value in live_config(world).items():
        if key.lower() == name.lower():
            return value
    message = f"the config has no value {name!r}"
    raise AssertionError(message)


def config_list(world: World, name: str) -> list[dict[str, object]]:
    """Return a list option of the live config as a list of objects."""
    return [as_dict(item, name) for item in as_list(config_entry(world, name), name)]


def member(entry: dict[str, object], name: str) -> object:
    """Return a member of a list entry; the case of the name does not matter."""
    for key, value in entry.items():
        if key.lower() == name.lower():
            return value
    message = f"the entry has no member {name!r}: {entry}"
    raise AssertionError(message)


def profile_names(world: World) -> list[str]:
    """Return the names ``profiles.list`` reports."""
    answer = world.client.essentials("profiles.list")
    return [as_str(name, "profile name") for name in as_list(answer.get("names"))]


def profile_config(world: World, name: str) -> dict[str, object]:
    """Return the config stored in a profile."""
    answer = world.client.essentials("profiles.load", {"name": name})
    return as_dict(answer.get("config"), "config")


def delete_profile_quietly(world: World, name: str) -> None:
    """Delete a profile; one that is already gone is fine."""
    with contextlib.suppress(QuasarError):
        world.client.essentials("profiles.delete", {"name": name})


def assignment_targets(world: World, name: str) -> list[str]:
    """Return the targets a profile is applied to automatically."""
    for row in as_list(world.state().get("profileAssignments"), "profileAssignments"):
        data = as_dict(row, "assignment")
        if data.get("name") == name:
            return [as_str(target, "target") for target in as_list(data.get("targets"))]
    return []


def server_target(world: World) -> str:
    """Return the assignment target of the server: its cluster, else itself."""
    answer = world.client.essentials("servers.list")
    for row in as_list(answer.get("servers"), "servers"):
        data = as_dict(row, "server")
        if data.get("serverId") == world.server_id:
            cluster = as_str(data.get("clusterId", ""), "clusterId")
            return f"cluster:{cluster}" if cluster else f"server:{world.server_id}"
    message = f"servers.list does not name {world.server_id!r}"
    raise AssertionError(message)


def homes_of(world: World, player: str) -> dict[str, tuple[float, float, float]]:
    """Return ``homes.list`` of a player as ``name -> position``."""
    answer = world.client.essentials(
        "homes.list", {"serverId": world.server_id, "player": player}
    )
    found: dict[str, tuple[float, float, float]] = {}
    for row in as_list(answer.get("homes"), "homes"):
        data = as_dict(row, "home")
        found[as_str(data.get("name"), "name")] = (
            as_float(data.get("x"), "x"),
            as_float(data.get("y"), "y"),
            as_float(data.get("z"), "z"),
        )
    return found


def central_home_count(world: World) -> int:
    """Return how many homes Quasar's central copy holds."""
    return as_int(world.state().get("centralHomeCount"), "centralHomeCount")


def seed_homes(world: World) -> None:
    """Restore the seed homes (tests/docker/seed/homes-backup.json) and wait for them.

    The same steps as the homes tests of the operations suite: ``homes.restore``
    imports the backup file, then Quasar's central copy must hold all three homes
    before a test deletes any of them.
    """
    known = central_home_count(world) >= SEED_HOME_COUNT
    world.client.essentials("homes.restore", {"serverId": world.server_id})
    if not known:
        wait_for(
            lambda: central_home_count(world) >= SEED_HOME_COUNT,
            "the central homes copy to hold the seed homes",
            CENTRAL_TIMEOUT,
            CENTRAL_POLL_SECONDS,
        )
    wait_for(
        lambda: all(
            sorted(homes_of(world, player)) == sorted(names)
            for player, names in SEED_HOMES.items()
        ),
        "the seed homes to be listed",
        CENTRAL_TIMEOUT,
        CENTRAL_POLL_SECONDS,
    )
