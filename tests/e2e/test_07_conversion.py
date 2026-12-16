# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Grid conversion: ``!ess admin makeship`` and ``!ess admin makestation``.

Both admin forms take a grid name, so the console can run them. They convert
every grid of the physical group (a rotor head counts) that is of the opposite
type and say how many they converted; ``!ess gridtype <name>`` is used as a second
witness next to the dump's ``static`` flag.

Not covered: ``!ess convert`` (needs the caller's character and its look target),
the "moving too fast" and "natural gravity" refusals (they belong to that player
command), and a station in voxels (the test world has no voxels).
"""

from __future__ import annotations

import math
import re
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in

from .harness import WaitTimeoutError, wait_for

if TYPE_CHECKING:
    from collections.abc import Callable

    from .harness import Grid, World

pytestmark = pytest.mark.e2e

POLL_TIMEOUT = 60.0
POLL_INTERVAL = 1.0
POSITION_TOLERANCE = 1.0
SUBGRID_SUFFIX = "-sub1"
ROTOR_GROUP = 2

# GridConversionAdminCommands.cs lines 46, 52, 81 and 82.
NO_STATIONS = "No station grids found in the target group."
NO_SHIPS = "No ship grids found in the target group."
CONVERTED = re.compile(r"Converting ([\d,]+) grid\(s\) to (ships|stations)\.")
# EssentialsCommandModule.TryGetSingleGroup (EssentialsCommandModule.cs lines 209, 216).
NOT_FOUND = "Could not find the Grid."
DUPLICATE = "Found multiple Grids with same Name. Make sure the name is unique."
# GridConversionAdminCommands.TryResolveConversionGroup (line 215).
NEED_NAME = "Console has to input a grid name."

# (blueprint, most grids a conversion may report); the rotor head may or may not
# be counted as its own converted grid.
DYNAMIC_CASES = [
    pytest.param("ship-small", 1, id="ship-small"),
    pytest.param("ship-large", 1, id="ship-large"),
    pytest.param("ship-rotor", ROTOR_GROUP, id="ship-rotor"),
]
STATIC_CASES = [
    pytest.param("ship-small", 1, id="ship-small-static"),
    pytest.param("ship-large", 1, id="ship-large-static"),
    pytest.param("station-small", 1, id="station-small-static"),
    pytest.param("ship-rotor", ROTOR_GROUP, id="ship-rotor-static"),
]


def converted_count(text: str, kind: str) -> int:
    """Return the number a ``Converting N grid(s) to <kind>.`` reply names."""
    found = CONVERTED.search(text)
    expect(found is not None, f"no 'Converting N grid(s) to {kind}.' in {text!r}")
    if found is None:
        return 0
    expect_equal(found.group(2), kind, "what the reply converts to")
    return int(found.group(1).replace(",", ""))


def gridtype(world: World, name: str) -> str:
    """Return the reply of ``!ess gridtype <name>`` (line 201 of the command file)."""
    return world.ess_text(f"!ess gridtype {name}")


def moved_by(first: Grid, second: Grid) -> float:
    """Return the distance in metres between two grids' positions."""
    pairs = zip(first.position, second.position, strict=True)
    squares: float = sum((a - b) ** 2 for a, b in pairs)
    return math.sqrt(squares)


def wait_grid(
    world: World, name: str, check: Callable[[Grid], bool], what: str
) -> Grid:
    """Wait until the named grid satisfies ``check`` and return it."""

    def ready() -> bool:
        grid = world.find_grid(name)
        return grid is not None and check(grid)

    try:
        wait_for(ready, what, POLL_TIMEOUT, POLL_INTERVAL)
    except WaitTimeoutError as error:
        message = f"{error}; the grid is {world.find_grid(name)!r}"
        raise AssertionError(message) from error
    return world.require_grid(name)


def spawn(
    world: World, blueprint: str, *, static: bool
) -> tuple[str, int, Grid]:
    """Spawn one grid of a fresh owner and return its name, owner and dump entry."""
    owner = world.identity(world.unique("own"))
    name = world.unique("conv")
    world.grid(blueprint, name, owner.identity_id, static=static)
    grid = world.require_grid(name)
    expect_equal(grid.static, static, "the spawned grid's static flag")
    return name, owner.identity_id, grid


def same_grid_data(before: Grid, after: Grid) -> None:
    """Check that a conversion changed nothing but the static flag."""
    expect_equal(after.name, before.name, "name")
    expect_equal(after.size, before.size, "size")
    expect_equal(after.blocks, before.blocks, "block count")
    expect_equal(after.pcu, before.pcu, "pcu")
    expect_equal(after.owners, before.owners, "owners")
    expect_equal(after.big_owners, before.big_owners, "big owners")
    expect_equal(after.built_by, before.built_by, "built by")
    expect_equal(after.types, before.types, "block types")
    expect(
        moved_by(before, after) <= POSITION_TOLERANCE,
        f"the grid moved from {before.position} to {after.position}",
    )


def check_subgrid(world: World, name: str, owner_id: int) -> None:
    """Check that the rotor head is still a grid of the same group and owner."""
    main = world.require_grid(name)
    sub = world.require_grid(f"{name}{SUBGRID_SUFFIX}")
    expect_equal(len(main.group), ROTOR_GROUP, "grids in the mechanical group")
    expect_in(sub.entity_id, main.group, "the head's group")
    expect_in(owner_id, sub.owners, "the head's owners")


@pytest.mark.parametrize(("blueprint", "most"), DYNAMIC_CASES)
def test_makestation_makes_a_ship_static(
    world: World, blueprint: str, most: int
) -> None:
    """``makestation <name>`` turns a dynamic grid static and keeps its data."""
    name, owner_id, before = spawn(world, blueprint, static=False)
    expect_in(f"{name}: SHIP", gridtype(world, name), "gridtype before")

    text = world.ess_text(f"!ess admin makestation {name}")
    count = converted_count(text, "stations")
    expect(1 <= count <= most, f"converted {count} grids, expected 1 to {most}")

    after = wait_grid(world, name, lambda grid: grid.static, "the grid to turn static")
    same_grid_data(before, after)
    expect_in(f"{name}: STATION", gridtype(world, name), "gridtype after")
    if blueprint == "ship-rotor":
        check_subgrid(world, name, owner_id)


@pytest.mark.parametrize(("blueprint", "most"), STATIC_CASES)
def test_makeship_makes_a_station_dynamic(
    world: World, blueprint: str, most: int
) -> None:
    """``makeship <name>`` turns a static grid dynamic and keeps its data."""
    name, owner_id, before = spawn(world, blueprint, static=True)
    expect_in(f"{name}: STATION", gridtype(world, name), "gridtype before")

    text = world.ess_text(f"!ess admin makeship {name}")
    count = converted_count(text, "ships")
    expect(1 <= count <= most, f"converted {count} grids, expected 1 to {most}")

    after = wait_grid(
        world, name, lambda grid: not grid.static, "the grid to turn dynamic"
    )
    same_grid_data(before, after)
    expect_in(f"{name}: SHIP", gridtype(world, name), "gridtype after")
    if blueprint == "ship-rotor":
        check_subgrid(world, name, owner_id)


@pytest.mark.parametrize("blueprint", ["ship-small", "ship-large"])
def test_conversion_round_trip(world: World, blueprint: str) -> None:
    """A ship made a station and then a ship again is the grid it was."""
    name, _owner_id, before = spawn(world, blueprint, static=False)

    converted_count(world.ess_text(f"!ess admin makestation {name}"), "stations")
    wait_grid(world, name, lambda grid: grid.static, "the grid to turn static")
    # Now it is a station: the same command has nothing left to convert.
    expect_in(NO_SHIPS, world.ess_text(f"!ess admin makestation {name}"), "reply")

    converted_count(world.ess_text(f"!ess admin makeship {name}"), "ships")
    after = wait_grid(
        world, name, lambda grid: not grid.static, "the grid to turn dynamic"
    )
    same_grid_data(before, after)
    expect_in(NO_STATIONS, world.ess_text(f"!ess admin makeship {name}"), "reply")


@pytest.mark.parametrize(
    "blueprint", ["ship-small", "ship-large", "ship-rotor"]
)
def test_makeship_on_a_ship_converts_nothing(world: World, blueprint: str) -> None:
    """A group with no static grid answers that it has no station grids."""
    name, _owner_id, before = spawn(world, blueprint, static=False)

    text = world.ess_text(f"!ess admin makeship {name}")
    expect_in(NO_STATIONS, text, "reply")

    after = world.require_grid(name)
    same_grid_data(before, after)
    expect(not after.static, "the ship stayed dynamic")


@pytest.mark.parametrize("blueprint", ["station-small", "ship-large"])
def test_makestation_on_a_station_converts_nothing(
    world: World, blueprint: str
) -> None:
    """A group with no dynamic grid answers that it has no ship grids."""
    name, _owner_id, before = spawn(world, blueprint, static=True)

    text = world.ess_text(f"!ess admin makestation {name}")
    expect_in(NO_SHIPS, text, "reply")

    after = world.require_grid(name)
    same_grid_data(before, after)
    expect(after.static, "the station stayed static")


@pytest.mark.parametrize("command", ["makeship", "makestation"])
def test_conversion_of_an_unknown_grid(world: World, command: str) -> None:
    """A name that matches no grid is reported, and nothing is converted."""
    missing = world.unique("nogrid")
    expect_in(NOT_FOUND, world.ess_text(f"!ess admin {command} {missing}"), "reply")


@pytest.mark.parametrize("command", ["makeship", "makestation"])
def test_conversion_without_a_name_from_the_console(
    world: World, command: str
) -> None:
    """The console has no look target, so the name is required."""
    expect_in(NEED_NAME, world.ess_text(f"!ess admin {command}"), "reply")


@pytest.mark.parametrize("command", ["makeship", "makestation"])
def test_conversion_of_a_duplicated_name(world: World, command: str) -> None:
    """Two separate grids with one name are refused instead of guessed."""
    owner = world.identity(world.unique("own"))
    name = world.unique("twin")
    static = command == "makeship"
    world.grid("ship-small", name, owner.identity_id, static=static)
    world.grid("ship-small", name, owner.identity_id, static=static)

    text = world.ess_text(f"!ess admin {command} {name}")
    expect_in(DUPLICATE, text, "reply")
    states = {grid.static for grid in world.grids(name) if grid.name == name}
    expect_equal(states, {static}, "both grids kept their type")
