# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""PCU and ownership: the pcu checks and the admin transfers, by grid name.

``!ess admin pcu checkowner|checkauthor <grid>`` report who owns and who built a
grid group. ``!ess admin transfer*`` and ``forcetransfer*`` move ownership (the
blocks' owner) and/or PCU (the blocks' ``BuiltBy`` author) to an identity, and
``transfer*nobody`` removes them. Every transfer asks for a second run of the
same command within 30 seconds; the tests run it twice, as the console would.
The grids belong to NPC identities made by the helper, so no player connects.

Not covered: the forms without a grid name (they use the caller's look target,
which needs a character), ``!ess pcucount``, ``claim`` and ``sellgrid`` (they
need a character), the BlockLimits plugin path, and the expiry of the
30 second confirmation.
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .harness import WaitTimeoutError, wait_for

if TYPE_CHECKING:
    from collections.abc import Callable

    from .harness import Grid, World

pytestmark = pytest.mark.e2e

POLL_TIMEOUT = 60.0
POLL_INTERVAL = 1.0
NOBODY = 0

# PcuTransferCommands.cs lines 182 and 210: the prompt of the first run.
CONFIRM = "Enter the command again within 30 seconds to confirm."
# PcuTransferCommands.cs lines 35, 42 and 52; PcuCheckCommands.cs line 40.
USAGE = "Correct Usage is !ess admin transfer <playerName> [gridName]"
PLAYER_NOT_FOUND = "Player not Found!"
CONSOLE_TRANSFER = (
    "Console has no Character so cannot use this command. "
    "Use !ess admin transfer <playerName> <gridname> instead!"
)
CONSOLE_CHECK = "Console has no Character so cannot use this command."
# EssentialsCommandModule.TryGetSingleGroup (EssentialsCommandModule.cs 209, 216).
NOT_FOUND = "Could not find the Grid."
DUPLICATE = "Found multiple Grids with same Name. Make sure the name is unique."

HEADER = re.compile(r"^(?:Owners|Authors) at grid: (?P<grid>.+?)\s*$")
ENTRY = re.compile(r"^\s+(?P<who>.+?) = (?P<amount>\d+) (?:blocks|PCU)\s*$")

# (blueprint, static input)
SHAPES = [
    pytest.param("ship-small", False, id="ship-small"),
    pytest.param("station-small", True, id="station-small-static"),
    pytest.param("ship-rotor", False, id="ship-rotor"),
]
CHECK_SHAPES = [
    *SHAPES,
    pytest.param("ship-large", False, id="ship-large"),
]


@dataclass(frozen=True)
class TransferCase:
    """One admin transfer command and what it changes (PcuTransferCore.cs)."""

    command: str
    ownership: bool
    authorship: bool
    start: str
    done: str


# PcuTransferCommands.StartMessage (lines 226-235), PcuTransferCore.Transfer (113-119).
TRANSFERS = [
    pytest.param(
        TransferCase(
            command="transferowner",
            ownership=True,
            authorship=False,
            start="Start transferring Ownership to {}!",
            done="Ownership was transferred to {}!",
        ),
        id="transferowner",
    ),
    pytest.param(
        TransferCase(
            command="forcetransfer",
            ownership=True,
            authorship=True,
            start="Start transferring PCU and Ownership to {}!",
            done="PCU and Ownership was transferred to {}!",
        ),
        id="forcetransfer",
    ),
    pytest.param(
        TransferCase(
            command="forcetransferpcu",
            ownership=False,
            authorship=True,
            start="Start transferring PCU to {}!",
            done="PCU was transferred to {}!",
        ),
        id="forcetransferpcu",
    ),
    pytest.param(
        TransferCase(
            command="transfer",
            ownership=True,
            authorship=True,
            start="Start transferring PCU and Ownership to {}!",
            done="PCU and Ownership was transferred to {}!",
        ),
        id="transfer",
    ),
    pytest.param(
        TransferCase(
            command="transferpcu",
            ownership=False,
            authorship=True,
            start="Start transferring PCU to {}!",
            done="PCU was transferred to {}!",
        ),
        id="transferpcu",
    ),
]
# PcuTransferCommands.StartNobodyMessage (237-246), PcuTransferCore.TransferNobody.
NOBODY_TRANSFERS = [
    pytest.param(
        TransferCase(
            command="transfernobody",
            ownership=True,
            authorship=True,
            start="Start transferring PCU and Ownership to nobody!",
            done="PCU and Ownership was removed!",
        ),
        id="transfernobody",
    ),
    pytest.param(
        TransferCase(
            command="transferpcunobody",
            ownership=False,
            authorship=True,
            start="Start transferring PCU to nobody!",
            done="PCU was removed!",
        ),
        id="transferpcunobody",
    ),
    pytest.param(
        TransferCase(
            command="transferownernobody",
            ownership=True,
            authorship=False,
            start="Start transferring Ownership to nobody!",
            done="Ownership was removed!",
        ),
        id="transferownernobody",
    ),
]


def group_of(world: World, name: str) -> list[Grid]:
    """Return every grid of the named grid's mechanical group, ordered by name."""
    main = world.require_grid(name)
    ids = {main.entity_id, *main.group}
    found = [grid for grid in world.grids() if grid.entity_id in ids]
    return sorted(found, key=lambda grid: grid.name)


def wait_group(
    world: World, name: str, check: Callable[[Grid], bool], what: str
) -> list[Grid]:
    """Wait until every grid of the named group satisfies ``check``."""

    def ready() -> bool:
        if world.find_grid(name) is None:
            return False
        return all(check(grid) for grid in group_of(world, name))

    try:
        wait_for(ready, what, POLL_TIMEOUT, POLL_INTERVAL)
    except WaitTimeoutError as error:
        message = f"{error}; the group is {group_of(world, name)!r}"
        raise AssertionError(message) from error
    return group_of(world, name)


def owned_by(grid: Grid, identity_id: int) -> bool:
    """Return whether the identity owns the grid (big owner and a block owner)."""
    return grid.big_owners == (identity_id,) and identity_id in grid.owners


def built_only_by(grid: Grid, identity_id: int) -> bool:
    """Return whether every block of the grid was built by the identity."""
    return set(grid.built_by) == {identity_id}


def state_of(grids: list[Grid]) -> list[tuple[str, tuple[int, ...], tuple[int, ...]]]:
    """Return what a transfer may change: the owners and the authors per grid."""
    return [(grid.name, grid.big_owners, grid.built_by) for grid in grids]


def parse_report(text: str) -> dict[str, dict[str, int]]:
    """Parse a checkowner or checkauthor reply: grid name -> person -> amount."""
    report: dict[str, dict[str, int]] = {}
    current: dict[str, int] | None = None
    for line in text.splitlines():
        header = HEADER.match(line)
        if header is not None:
            current = report.setdefault(header.group("grid"), {})
            continue
        entry = ENTRY.match(line)
        if entry is not None and current is not None:
            current[entry.group("who")] = int(entry.group("amount"))
    return report


def run_confirmed(
    world: World, line: str, after_prompt: Callable[[], None] | None = None
) -> tuple[str, str]:
    """Run a command twice, as its confirmation asks; check the world between the runs."""
    first = world.ess_text(line)
    expect_in(CONFIRM, first, f"first reply of {line}")
    if after_prompt is not None:
        after_prompt()
    second = world.ess_text(line)
    return first, second


def spawn(
    world: World, blueprint: str, owner_id: int, *, static: bool
) -> tuple[str, list[Grid]]:
    """Spawn a grid for an owner and return its name and its group."""
    name = world.unique("pcu")
    world.grid(blueprint, name, owner_id, static=static)
    return name, group_of(world, name)


@pytest.mark.parametrize(("blueprint", "static"), CHECK_SHAPES)
def test_checkowner_names_the_owner_of_every_grid(
    world: World, blueprint: str, *, static: bool
) -> None:
    """``pcu checkowner <name>`` lists the owner with a block count per grid."""
    owner = world.identity(world.unique("owner"))
    other = world.identity(world.unique("bystander"))
    name, grids = spawn(world, blueprint, owner.identity_id, static=static)
    world.grid("ship-small", world.unique("other"), other.identity_id)

    text = world.ess_text(f"!ess admin pcu checkowner {name}")

    report = parse_report(text)
    expect_equal(sorted(report), [grid.name for grid in grids], "grids in the report")
    for grid in grids:
        blocks = report[grid.name].get(owner.name)
        expect(blocks is not None, f"{owner.name} missing for {grid.name}: {text!r}")
        expect(
            blocks is not None and 0 < blocks <= grid.blocks,
            f"{grid.name}: {blocks} owned blocks of {grid.blocks}",
        )
        # Blocks a blueprint leaves unowned belong to nobody; the report shows them
        # as 0, and the test only cares that no other player is named.
        owners = [name for name in report[grid.name] if name != "0"]
        expect_equal(owners, [owner.name], "owners listed")
    expect_not_in(other.name, text, "the other owner's name")


@pytest.mark.parametrize(("blueprint", "static"), CHECK_SHAPES)
def test_checkauthor_names_the_author_with_the_grids_pcu(
    world: World, blueprint: str, *, static: bool
) -> None:
    """``pcu checkauthor <name>`` lists the builder and the PCU of each grid."""
    owner = world.identity(world.unique("author"))
    name, grids = spawn(world, blueprint, owner.identity_id, static=static)

    text = world.ess_text(f"!ess admin pcu checkauthor {name}")

    report = parse_report(text)
    expect_equal(sorted(report), [grid.name for grid in grids], "grids in the report")
    for grid in grids:
        expect_equal(list(report[grid.name]), [owner.name], "authors listed")
        expect_equal(report[grid.name][owner.name], grid.pcu, f"PCU of {grid.name}")


def test_checks_tell_two_owners_apart(world: World) -> None:
    """Grids of different owners each report their own owner and author only."""
    first = world.identity(world.unique("first"))
    second = world.identity(world.unique("second"))
    first_name, _ = spawn(world, "ship-small", first.identity_id, static=False)
    second_name, _ = spawn(world, "ship-large", second.identity_id, static=False)

    for name, mine, theirs in (
        (first_name, first, second),
        (second_name, second, first),
    ):
        for command in ("checkowner", "checkauthor"):
            text = world.ess_text(f"!ess admin pcu {command} {name}")
            expect_in(f"   {mine.name} = ", text, f"{command} of {name}")
            expect_not_in(theirs.name, text, f"{command} of {name}")


@pytest.mark.parametrize("command", ["checkowner", "checkauthor"])
def test_check_of_an_unknown_grid(world: World, command: str) -> None:
    """A name that matches no grid is reported."""
    missing = world.unique("nogrid")
    expect_in(NOT_FOUND, world.ess_text(f"!ess admin pcu {command} {missing}"), "reply")


@pytest.mark.parametrize("command", ["checkowner", "checkauthor"])
def test_check_of_a_duplicated_name(world: World, command: str) -> None:
    """Two separate grids with one name are refused instead of guessed."""
    owner = world.identity(world.unique("owner"))
    name = world.unique("twin")
    world.grid("ship-small", name, owner.identity_id)
    world.grid("ship-small", name, owner.identity_id)
    expect_in(DUPLICATE, world.ess_text(f"!ess admin pcu {command} {name}"), "reply")


@pytest.mark.parametrize("command", ["checkowner", "checkauthor"])
def test_check_without_a_name_from_the_console(world: World, command: str) -> None:
    """The console has no look target, so the command asks for a grid name."""
    text = world.ess_text(f"!ess admin pcu {command}")
    expect_in(CONSOLE_CHECK, text, "reply")
    expect_in(f"!ess admin pcu {command} <gridname>", text, "reply")


@pytest.mark.parametrize("case", TRANSFERS)
@pytest.mark.parametrize(("blueprint", "static"), SHAPES)
def test_transfer_to_an_identity(
    world: World, case: TransferCase, blueprint: str, *, static: bool
) -> None:
    """Each transfer command moves owner and/or author and keeps the rest."""
    old = world.identity(world.unique("old"))
    new = world.identity(world.unique("new"))
    name, before = spawn(world, blueprint, old.identity_id, static=static)

    line = f"!ess admin {case.command} {new.name} {name}"
    _, second = run_confirmed(
        world,
        line,
        lambda: expect_equal(
            state_of(group_of(world, name)), state_of(before), "after the prompt"
        ),
    )

    expect_in(case.start.format(new.name), second, "second reply")
    expect_in(case.done.format(new.name), second, "second reply")
    expect_not_in(CONFIRM, second, "second reply")

    owner = new if case.ownership else old
    author = new if case.authorship else old
    after = wait_group(
        world,
        name,
        lambda grid: owned_by(grid, owner.identity_id)
        and built_only_by(grid, author.identity_id),
        f"{case.command} to change the group",
    )
    for grid, was in zip(after, before, strict=True):
        expect_equal(grid.blocks, was.blocks, f"blocks of {grid.name}")
        expect_equal(grid.pcu, was.pcu, f"pcu of {grid.name}")
        expect_equal(grid.static, was.static, f"static of {grid.name}")
    if not case.ownership:
        expect_not_in(new.identity_id, after[0].owners, "owners of an untouched grid")


@pytest.mark.parametrize("how", ["name", "id"])
def test_transfer_names_the_identity_by_name_or_id(world: World, how: str) -> None:
    """The player argument is looked up by display name or by identity id."""
    old = world.identity(world.unique("old"))
    new = world.identity(world.unique("new"))
    name, _ = spawn(world, "ship-small", old.identity_id, static=False)

    who = new.name if how == "name" else str(new.identity_id)
    _, second = run_confirmed(world, f"!ess admin transferowner {who} {name}")

    expect_in(f"Ownership was transferred to {new.name}!", second, "second reply")
    wait_group(
        world,
        name,
        lambda grid: owned_by(grid, new.identity_id),
        "the grid to change owner",
    )


@pytest.mark.parametrize("case", NOBODY_TRANSFERS)
@pytest.mark.parametrize(("blueprint", "static"), SHAPES)
def test_transfer_to_nobody(
    world: World, case: TransferCase, blueprint: str, *, static: bool
) -> None:
    """The nobody forms remove owner and/or author and keep the rest."""
    old = world.identity(world.unique("old"))
    name, before = spawn(world, blueprint, old.identity_id, static=static)

    line = f"!ess admin {case.command} {name}"
    _, second = run_confirmed(
        world,
        line,
        lambda: expect_equal(
            state_of(group_of(world, name)), state_of(before), "after the prompt"
        ),
    )

    expect_in(case.start, second, "second reply")
    expect_in(case.done, second, "second reply")

    def settled(grid: Grid) -> bool:
        owner_ok = (
            old.identity_id not in grid.big_owners
            if case.ownership
            else grid.big_owners == (old.identity_id,)
        )
        author_ok = built_only_by(grid, NOBODY if case.authorship else old.identity_id)
        return owner_ok and author_ok

    after = wait_group(world, name, settled, f"{case.command} to change the group")
    for grid, was in zip(after, before, strict=True):
        expect_equal(grid.blocks, was.blocks, f"blocks of {grid.name}")


def test_owner_and_author_differ_after_an_ownership_only_transfer(
    world: World,
) -> None:
    """Owner and author differ once the second transfer moves only the ownership."""
    first = world.identity(world.unique("first"))
    second = world.identity(world.unique("second"))
    third = world.identity(world.unique("third"))
    name, before = spawn(world, "ship-small", first.identity_id, static=False)

    run_confirmed(world, f"!ess admin forcetransfer {second.name} {name}")
    wait_group(
        world,
        name,
        lambda grid: owned_by(grid, second.identity_id)
        and built_only_by(grid, second.identity_id),
        "the first transfer",
    )
    run_confirmed(world, f"!ess admin transferowner {third.name} {name}")
    after = wait_group(
        world,
        name,
        lambda grid: owned_by(grid, third.identity_id),
        "the second transfer",
    )

    for grid in after:
        expect(built_only_by(grid, second.identity_id), f"author of {grid.name}")
        expect_not_in(first.identity_id, grid.built_by, f"author of {grid.name}")
    owners = world.ess_text(f"!ess admin pcu checkowner {name}")
    authors = world.ess_text(f"!ess admin pcu checkauthor {name}")
    expect_in(f"   {third.name} = ", owners, "checkowner")
    expect_not_in(second.name, owners, "checkowner")
    expect_in(f"   {second.name} = ", authors, "checkauthor")
    expect_not_in(third.name, authors, "checkauthor")
    expect_equal(
        parse_report(authors)[after[0].name][second.name],
        before[0].pcu,
        "the author's PCU is the grid's PCU",
    )


def test_transfer_without_a_player_shows_the_usage(world: World) -> None:
    """The bare command prints its syntax."""
    expect_in(USAGE, world.ess_text("!ess admin transfer"), "reply")


@pytest.mark.parametrize("command", ["transfer", "forcetransferpcu", "transferowner"])
def test_transfer_to_an_unknown_player(world: World, command: str) -> None:
    """A player that matches no identity is refused before anything moves."""
    old = world.identity(world.unique("old"))
    name, before = spawn(world, "ship-small", old.identity_id, static=False)

    text = world.ess_text(f"!ess admin {command} {world.unique('ghost')} {name}")

    expect_in(PLAYER_NOT_FOUND, text, "reply")
    expect_equal(state_of(group_of(world, name)), state_of(before), "the grid")


@pytest.mark.parametrize("command", ["transfer", "forcetransfer", "transferowner"])
def test_transfer_of_an_unknown_grid(world: World, command: str) -> None:
    """A grid name that matches nothing is reported on the first run."""
    new = world.identity(world.unique("new"))
    text = world.ess_text(f"!ess admin {command} {new.name} {world.unique('nogrid')}")
    expect_in(NOT_FOUND, text, "reply")


@pytest.mark.parametrize("command", ["transfernobody", "transferownernobody"])
def test_transfer_to_nobody_of_an_unknown_grid(world: World, command: str) -> None:
    """The nobody forms report a missing grid the same way."""
    text = world.ess_text(f"!ess admin {command} {world.unique('nogrid')}")
    expect_in(NOT_FOUND, text, "reply")


def test_transfer_without_a_grid_name_from_the_console(world: World) -> None:
    """The console has no look target, so a grid name is required."""
    new = world.identity(world.unique("new"))
    text = world.ess_text(f"!ess admin transferowner {new.name}")
    expect_in(CONSOLE_TRANSFER, text, "reply")


def test_transfer_of_a_duplicated_name(world: World) -> None:
    """Two separate grids with one name are refused instead of guessed."""
    old = world.identity(world.unique("old"))
    new = world.identity(world.unique("new"))
    name = world.unique("twin")
    world.grid("ship-small", name, old.identity_id)
    world.grid("ship-small", name, old.identity_id)

    text = world.ess_text(f"!ess admin forcetransfer {new.name} {name}")

    expect_in(DUPLICATE, text, "reply")
    owners = {grid.big_owners for grid in world.grids(name) if grid.name == name}
    expect_equal(owners, {(old.identity_id,)}, "both grids kept their owner")
