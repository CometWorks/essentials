# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The ship fixer by name: ``!ess admin fixship <grid>`` run as the console.

The fixer cuts the grid group and pastes it again (the group is rebuilt from its
object builders, closed and spawned). The console has no ownership to check, no
cooldown (that is the player form), and the command asks for a second run of
the same line within the confirmation window. The tests run each command twice,
as the console would, and then compare the dump before and after.

The test grids are at rest, so the safe-spawn search for moving ships (a speed
above ``ShipFixerSpeedThresholdMps``) is never used; the grids come back in
place.

Not covered: the look-at form and every player form (they need a character),
the safe-spawn search for a moving ship (the helper cannot give a grid a speed),
pilots being ejected (no seated character), safe zone blocks restored after the
paste (no helper support for a zone block), cluster routing, and the expiry of
the confirmation window.
"""

from __future__ import annotations

import time
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .harness import WaitTimeoutError, wait_for

if TYPE_CHECKING:
    from .harness import Grid, World

pytestmark = pytest.mark.e2e

POLL_TIMEOUT = 90.0
POLL_INTERVAL = 1.0
HEAD_START_SECONDS = 5.0
SETTLE_SECONDS = 3.0
LOG_TIMEOUT = 30.0
SUBGRID_SUFFIX = "-sub1"
ROTOR_GROUP = 2
STATIC_TOLERANCE = 0.1
DYNAMIC_TOLERANCE = 2.0
UNUSED_ENTITY_ID = 1

# ShipFixerCommands.CheckConfirmation (ShipFixerCommands.cs line 418). The window
# in seconds is a config value, so the number is not part of the fragment.
CONFIRM = "Are you sure you want to continue? Enter the command again within"
CONFIRM_ON = "seconds to confirm fixship on {}."
# ShipFixerCommands.WriteResponse (ShipFixerCommands.cs lines 479 and 482).
FIXED = "Ship was fixed!"
GRID_NOT_FOUND = "Grid not found"
# ShipFixerCommands.FixShipModeratorByLookOrName (ShipFixerCommands.cs line 159).
CONSOLE_NEEDS_NAME = (
    "Console has no Character so cannot use this command. "
    "Use !ess admin fixship <Gridname> instead!"
)
# ShipFixerModule (ShipFixerCommands.cs lines 544, 550 and 571).
TRANSFER_DISABLED = (
    "Admin ownership transfer during fixship is disabled on this server."
)
FORCE_DISABLED = "Force transfer is disabled on this server."
# ShipFixerCore.FixGroup logs this warning for every grid (ShipFixerCore.cs 423-425).
LOG_NEEDLE = "used ShipFixer on Grid {} for cut & paste."

# Config names are the property names of ServerPlugin/Config/PluginConfig.cs.
OPTION_ADMIN_TRANSFER = "ShipFixerAdminTransferEnabled"
OPTION_FORCE_TRANSFER = "ShipFixerTransferForceEnabled"
OPTION_TRANSFER_LIMITS = "ShipFixerTransferRequiresPcu"

# (blueprint, static input)
SHAPES = [
    pytest.param("ship-small", False, id="ship-small"),
    pytest.param("ship-large", False, id="ship-large"),
    pytest.param("station-small", True, id="station-small-static"),
    pytest.param("ship-large", True, id="ship-large-static"),
    pytest.param("ship-rotor", False, id="ship-rotor"),
]


def group_of(world: World, name: str) -> list[Grid]:
    """Return every grid of the named grid's mechanical group, ordered by name."""
    main = world.require_grid(name)
    ids = {main.entity_id, *main.group}
    found = [grid for grid in world.grids() if grid.entity_id in ids]
    return sorted(found, key=lambda grid: grid.name)


def configure(world: World, options: dict[str, object]) -> None:
    """Apply the default config with some options changed."""
    config = world.default_config()
    for option in options:
        expect_in(option, config, "option of the plugin's config schema")
    config.update(options)
    world.apply_config(config)


def spawn(
    world: World, blueprint: str, *, static: bool
) -> tuple[str, int, list[Grid]]:
    """Spawn one grid of a fresh owner and return its name, owner and group."""
    owner = world.identity(world.unique("own"))
    name = world.unique("fix")
    world.grid(blueprint, name, owner.identity_id, static=static)
    return name, owner.identity_id, group_of(world, name)


def pasted_group(world: World, name: str, names: list[str]) -> list[Grid]:
    """Wait for the grids of a fix to be back, once each, and return them.

    The fixer closes the old grids and spawns new ones (in parallel by default),
    so the command's reply comes first. This waits a head start, then until the
    dump holds exactly the expected names once, then checks again after a pause.
    """
    wanted = sorted(names)

    def current() -> list[Grid]:
        found = [grid for grid in world.grids(name) if grid.name in wanted]
        return sorted(found, key=lambda grid: grid.name)

    def ready() -> bool:
        return [grid.name for grid in current()] == wanted

    time.sleep(HEAD_START_SECONDS)
    try:
        wait_for(ready, f"the fixed grids {wanted}", POLL_TIMEOUT, POLL_INTERVAL)
    except WaitTimeoutError as error:
        message = f"{error}; the dump has {[g.name for g in world.grids(name)]}"
        raise AssertionError(message) from error
    time.sleep(SETTLE_SECONDS)
    final = current()
    expect_equal([grid.name for grid in final], wanted, "grids after settling")
    return final


def same_grid(before: Grid, after: Grid, *, owners_kept: bool = True) -> None:
    """Check that a fixed grid has the data it had before."""
    expect_equal(after.name, before.name, "name")
    expect_equal(after.size, before.size, "size")
    expect_equal(after.static, before.static, f"static of {before.name}")
    expect_equal(after.blocks, before.blocks, f"blocks of {before.name}")
    expect_equal(after.pcu, before.pcu, f"pcu of {before.name}")
    expect_equal(after.types, before.types, f"block types of {before.name}")
    rows_before = sorted((r.type, r.subtype, r.enabled) for r in before.functional)
    rows_after = sorted((r.type, r.subtype, r.enabled) for r in after.functional)
    expect_equal(rows_after, rows_before, f"terminal blocks of {before.name}")
    if owners_kept:
        expect_equal(after.owners, before.owners, f"owners of {before.name}")
        expect_equal(after.big_owners, before.big_owners, f"big owners {before.name}")
        expect_equal(after.built_by, before.built_by, f"built by of {before.name}")
    tolerance = STATIC_TOLERANCE if before.static else DYNAMIC_TOLERANCE
    offsets = zip(before.position, after.position, strict=True)
    worst = max(abs(a - b) for a, b in offsets)
    expect(
        worst <= tolerance,
        f"{before.name} moved from {before.position} to {after.position}",
    )


def run_confirmed(world: World, line: str, name: str) -> str:
    """Run a fixship line twice, as its confirmation asks; return the second reply."""
    first = world.ess_text(line)
    expect_in(CONFIRM, first, f"first reply of {line}")
    expect_in(CONFIRM_ON.format(name), first, f"first reply of {line}")
    expect_not_in(FIXED, first, f"first reply of {line}")
    return world.ess_text(line)


def logged(world: World, name: str) -> int:
    """Return how many ShipFixer log lines name a grid in the server log."""
    lines = world.client.log_lines(
        "server",
        LOG_NEEDLE.format(name),
        lines=5000,
        server_id=world.server_id,
    )
    return len(lines)


@pytest.mark.parametrize(("blueprint", "static"), SHAPES)
def test_fixship_by_name_keeps_the_grid(
    world: World, blueprint: str, *, static: bool
) -> None:
    """The fixed group is back with the same name, owner, blocks, PCU and place."""
    name, owner_id, before = spawn(world, blueprint, static=static)
    names = [grid.name for grid in before]
    line = f"!ess admin fixship {name}"

    prompt = world.ess_text(line)
    expect_in(CONFIRM, prompt, "first reply")
    expect_in(CONFIRM_ON.format(name), prompt, "first reply")
    # The first run only asked: the very same grids are still there.
    untouched = group_of(world, name)
    expect_equal(
        [grid.entity_id for grid in untouched],
        [grid.entity_id for grid in before],
        "entity ids after the prompt",
    )

    second = world.ess_text(line)
    expect_in(FIXED, second, "second reply")
    expect_not_in(CONFIRM, second, "second reply")

    after = pasted_group(world, name, names)
    for was, now in zip(before, after, strict=True):
        same_grid(was, now)
        expect_in(owner_id, now.owners, f"owners of {now.name}")
    main = world.require_grid(name)
    expect_equal(main.static, static, "static flag of the main grid")
    expect_equal(sorted(main.group), sorted(g.entity_id for g in after), "group ids")
    if blueprint == "ship-rotor":
        expect_equal(names, [name, f"{name}{SUBGRID_SUFFIX}"], "rotor grid names")
        expect_equal(len(main.group), ROTOR_GROUP, "grids in the rotor's group")


def test_fixship_twice_has_no_console_cooldown(world: World) -> None:
    """The cooldown belongs to the player form; the console can fix again at once."""
    name, _owner_id, before = spawn(world, "ship-small", static=False)
    names = [grid.name for grid in before]

    first = run_confirmed(world, f"!ess admin fixship {name}", name)
    expect_in(FIXED, first, "first fix")
    pasted_group(world, name, names)

    second = run_confirmed(world, f"!ess admin fixship {name}", name)
    expect_in(FIXED, second, "second fix")
    expect_not_in("cooldown", second, "second fix")
    after = pasted_group(world, name, names)
    same_grid(before[0], after[0])


def test_fixship_by_entity_id(world: World) -> None:
    """``admin fixship id <entity id>`` asks, names the grid, then fixes it."""
    name, _owner_id, before = spawn(world, "ship-large", static=False)
    names = [grid.name for grid in before]
    line = f"!ess admin fixship id {before[0].entity_id}"

    second = run_confirmed(world, line, name)

    expect_in(FIXED, second, "second reply")
    after = pasted_group(world, name, names)
    same_grid(before[0], after[0])


def test_fixship_by_unknown_entity_id(world: World) -> None:
    """An entity id that is no grid is reported as not found."""
    text = world.ess_text(f"!ess admin fixship id {UNUSED_ENTITY_ID}")
    expect_in(GRID_NOT_FOUND, text, "reply")


def test_fixship_of_an_unknown_name(world: World) -> None:
    """A name that matches no grid is reported and nothing is asked."""
    text = world.ess_text(f"!ess admin fixship {world.unique('nogrid')}")
    expect_in(GRID_NOT_FOUND, text, "reply")
    expect_not_in(CONFIRM, text, "reply")


def test_fixship_without_a_name_from_the_console(world: World) -> None:
    """The console has no look target, so the command asks for a grid name."""
    expect_in(CONSOLE_NEEDS_NAME, world.ess_text("!ess admin fixship"), "reply")


def test_fixship_is_logged_as_a_cut_and_paste(world: World) -> None:
    """The fix writes one log warning per grid; the prompt alone writes none."""
    name, _owner_id, before = spawn(world, "ship-rotor", static=False)
    names = [grid.name for grid in before]
    line = f"!ess admin fixship {name}"

    world.ess_text(line)
    for grid_name in names:
        count = logged(world, grid_name)
        expect_equal(count, 0, f"log lines after the prompt: {grid_name}")

    second = world.ess_text(line)
    expect_in(FIXED, second, "second reply")
    pasted_group(world, name, names)

    def written() -> bool:
        return all(logged(world, grid_name) >= 1 for grid_name in names)

    wait_for(written, "the ShipFixer log lines", LOG_TIMEOUT, POLL_INTERVAL)


@pytest.mark.parametrize(
    ("command", "options"),
    [
        pytest.param("transfer", {OPTION_TRANSFER_LIMITS: False}, id="transfer"),
        pytest.param(
            "forcetransfer", {OPTION_FORCE_TRANSFER: True}, id="forcetransfer"
        ),
    ],
)
@pytest.mark.parametrize("blueprint", ["ship-small", "ship-rotor"])
def test_fixship_transfer_gives_the_grid_to_an_identity(
    world: World, command: str, options: dict[str, object], blueprint: str
) -> None:
    """The transfer forms rebuild the grid with a new owner and a new author."""
    configure(world, options)
    target = world.identity(world.unique("target"))
    name, _owner_id, before = spawn(world, blueprint, static=False)
    names = [grid.name for grid in before]

    second = run_confirmed(
        world, f"!ess admin fixship {command} {target.name} {name}", name
    )

    expect_in(FIXED, second, "second reply")
    after = pasted_group(world, name, names)
    for was, now in zip(before, after, strict=True):
        same_grid(was, now, owners_kept=False)
        expect_equal(now.big_owners, (target.identity_id,), f"big owners of {now.name}")
        expect_in(target.identity_id, now.owners, f"owners of {now.name}")
        expect_equal(set(now.built_by), {target.identity_id}, f"authors of {now.name}")


def test_fixship_force_transfer_is_off_by_default(world: World) -> None:
    """``forcetransfer`` says it is disabled and the grid stays as it was."""
    target = world.identity(world.unique("target"))
    name, _owner_id, before = spawn(world, "ship-small", static=False)

    text = world.ess_text(f"!ess admin fixship forcetransfer {target.name} {name}")

    expect_in(FORCE_DISABLED, text, "reply")
    expect_not_in(CONFIRM, text, "reply")
    same_grid(before[0], world.require_grid(name))
    expect_equal(world.require_grid(name).entity_id, before[0].entity_id, "entity id")


def test_fixship_transfer_can_be_disabled(world: World) -> None:
    """With the admin transfer option off, ``transfer`` says so and changes nothing."""
    configure(world, {OPTION_ADMIN_TRANSFER: False})
    target = world.identity(world.unique("target"))
    name, _owner_id, before = spawn(world, "ship-small", static=False)

    text = world.ess_text(f"!ess admin fixship transfer {target.name} {name}")

    expect_in(TRANSFER_DISABLED, text, "reply")
    expect_not_in(CONFIRM, text, "reply")
    same_grid(before[0], world.require_grid(name))


@pytest.mark.parametrize("command", ["transfer", "forcetransfer"])
def test_fixship_transfer_to_an_unknown_player(world: World, command: str) -> None:
    """A player that matches no identity is refused before anything is asked."""
    configure(world, {OPTION_FORCE_TRANSFER: True})
    name, _owner_id, before = spawn(world, "ship-small", static=False)
    ghost = world.unique("ghost")

    text = world.ess_text(f"!ess admin fixship {command} {ghost} {name}")

    expect_in(f"Player '{ghost}' not found.", text, "reply")
    expect_not_in(CONFIRM, text, "reply")
    same_grid(before[0], world.require_grid(name))
