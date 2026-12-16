# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Blocks: ``!ess admin blocks count | on | off | remove``.

The commands take a selector (``general <category>``, ``type <type>`` or
``subtype <subtype>``) and optional cleanup conditions after it; the grids are
addressed by those conditions (``name ^...$``, ``hasgridtype``, ``ownedby``, ...)
and, with no condition, are every grid of the world. Only functional blocks
(``MyFunctionalBlock``) are touched. Every selector value comes from the dump of
the spawned grid (``Grid.functional``), except the three category names, which
are the ``BlockCategory`` enum of the command and the block types it groups
(BlockCommands.cs). A grid of the test is addressed with ``name ^<name>$`` so
the other grids of the yard, which hold the same blocks, show that nothing else
is touched.

Not covered: ``remove`` has no ``general`` form, so none is run; the commands
take no player or character, so there is no form that needs one; the skipping
of piloted grids when conditions are given (needs a pilot in a cockpit).
"""

from __future__ import annotations

from collections import Counter
from dataclasses import dataclass
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in

from .harness import Functional, Grid, Identity, World, wait_for

if TYPE_CHECKING:
    from collections.abc import Callable

pytestmark = pytest.mark.e2e

SETTLE_TIMEOUT = 30.0
SETTLE_INTERVAL = 0.5
NO_PERMISSION = "You do not have permission to use that command."
MISSING_BLOCK = "NoSuchBlockXyz"
CATEGORY_POWER = "Power"
GENERAL_TYPES: dict[str, frozenset[str]] = {
    "Power": frozenset(
        {"Reactor", "BatteryBlock", "SolarPanel", "FueledPowerProducer"}
    ),
    "Production": frozenset({"Assembler", "Refinery", "OxygenGenerator"}),
    "Weapons": frozenset(
        {"InteriorTurret", "LargeGatlingTurret", "LargeMissileTurret"}
    ),
}
VERB_PREFIX = {
    "count": "Counted",
    "on": "Enabled",
    "off": "Disabled",
    "remove": "Removed",
}
State = Counter[tuple[str, str, bool]]

# key, blueprint, owner key
YARD_PLAN = (
    ("a", "ship-small", "a"),
    ("b", "ship-large", "b"),
    ("c", "ship-small", "b"),
    ("d", "ship-large", "a"),
)


@dataclass(frozen=True)
class Yard:
    """The grids of one test: names are ``<base>-a`` to ``<base>-d``."""

    base: str
    owner_a: Identity
    owner_b: Identity

    def name(self, key: str) -> str:
        """Return the grid name of a key."""
        return f"{self.base}-{key}"

    def only(self, key: str) -> str:
        """Return the condition that addresses exactly one grid."""
        return f"name ^{self.name(key)}$"


@dataclass(frozen=True)
class Selector:
    """What a ``blocks`` command selects: a category, a type or a subtype."""

    kind: str
    value: str

    @property
    def words(self) -> str:
        """Return the selector as it is typed after the verb."""
        return f"{self.kind} {self.value}"

    def matches(self, row: Functional) -> bool:
        """Return whether a functional block row is selected."""
        if self.kind == "general":
            return row.type in GENERAL_TYPES[self.value]
        if self.kind == "type":
            return row.type.lower() == self.value.lower()
        return row.subtype.lower() == self.value.lower()

    def phrase(self, count: int) -> str:
        """Return the words of an on, off or remove reply after the verb."""
        if self.kind == "general":
            return f"{count} blocks in category {self.value}"
        return f"{count} blocks of {self.kind} {self.value}"

    def counted(self, count: int) -> str:
        """Return the reply of ``blocks count`` for this selector."""
        if self.kind == "general":
            return f"Counted {count} blocks in category {self.value}."
        return f"Counted {self.phrase(count)}."


def spawn_yard(world: World) -> Yard:
    """Spawn two small and two large ships with two owners."""
    base = world.unique("bl")
    owners = {
        "a": world.identity(world.unique("owna")),
        "b": world.identity(world.unique("ownb")),
    }
    for key, blueprint, owner in YARD_PLAN:
        world.grid(blueprint, f"{base}-{key}", owners[owner].identity_id)
    return Yard(base, owners["a"], owners["b"])


def read_yard(world: World, yard: Yard) -> dict[str, Grid]:
    """Return the dump of every grid of the yard by key."""
    return {key: world.require_grid(yard.name(key)) for key, _, _ in YARD_PLAN}


def state(grid: Grid) -> State:
    """Return how many functional blocks there are per type, subtype and state."""
    return Counter((row.type, row.subtype, row.enabled) for row in grid.functional)


def state_after(grid: Grid, selector: Selector, *, enabled: bool) -> State:
    """Return the state of a grid once the selected blocks are set on or off."""
    return Counter(
        (row.type, row.subtype, enabled if selector.matches(row) else row.enabled)
        for row in grid.functional
    )


def count(selector: Selector, grid: Grid) -> int:
    """Return how many functional blocks of a grid the selector selects."""
    return sum(1 for row in grid.functional if selector.matches(row))


def choose(kind: str, grid: Grid) -> Selector:
    """Pick a selector of a kind from the dump, leaving some blocks unselected."""
    if kind == "general":
        selector = Selector(kind, CATEGORY_POWER)
        expect(count(selector, grid) > 0, f"{grid.name} has no Power block")
        return selector
    values = sorted(
        {row.type if kind == "type" else row.subtype for row in grid.functional}
    )
    expect(len(values) > 0, f"{grid.name} has no functional block")
    for value in values:
        selector = Selector(kind, value)
        if 0 < count(selector, grid) < len(grid.functional):
            return selector
    return Selector(kind, values[0])


def expect_untouched(before: Grid, after: Grid) -> None:
    """Check that a grid has the same block count, types and block states."""
    expect_equal(after.blocks, before.blocks, f"{before.name} blocks")
    expect_equal(after.types, before.types, f"{before.name} types")
    expect_equal(state(after), state(before), f"{before.name} functional blocks")


def wait_state(world: World, name: str, expected: State) -> None:
    """Wait until a grid's functional blocks show the expected state."""
    wait_for(
        lambda: state(world.require_grid(name)) == expected,
        f"{name} to show {dict(expected)}",
        SETTLE_TIMEOUT,
        SETTLE_INTERVAL,
    )


def addressed_all(yard: Yard) -> tuple[str, Callable[[Grid], bool]]:
    """Address every grid by giving no condition."""
    return "", lambda grid: grid.name.startswith(f"{yard.base}-")


def addressed_name(yard: Yard) -> tuple[str, Callable[[Grid], bool]]:
    """Address one grid by an anchored name pattern."""
    return yard.only("a"), lambda grid: grid.name == yard.name("a")


def addressed_names(yard: Yard) -> tuple[str, Callable[[Grid], bool]]:
    """Address two grids by a name pattern with an alternation."""
    return (
        f"name ^{yard.base}-(a|b)$",
        lambda grid: grid.name in {yard.name("a"), yard.name("b")},
    )


def addressed_large(_yard: Yard) -> tuple[str, Callable[[Grid], bool]]:
    """Address the large grids."""
    return "hasgridtype large", lambda grid: grid.size == "Large"


def addressed_small(_yard: Yard) -> tuple[str, Callable[[Grid], bool]]:
    """Address the small grids."""
    return "hasgridtype small", lambda grid: grid.size == "Small"


def addressed_owner(yard: Yard) -> tuple[str, Callable[[Grid], bool]]:
    """Address the grids of one owner."""
    owner = yard.owner_a.identity_id
    return f"ownedby {owner}", lambda grid: owner in grid.big_owners


ADDRESSING: dict[str, Callable[[Yard], tuple[str, Callable[[Grid], bool]]]] = {
    "no-conditions": addressed_all,
    "name": addressed_name,
    "name-alternation": addressed_names,
    "gridtype-large": addressed_large,
    "gridtype-small": addressed_small,
    "ownedby": addressed_owner,
}


@pytest.mark.parametrize("kind", ["general", "type", "subtype"])
def test_blocks_count_matches_the_dump(world: World, kind: str) -> None:
    """Check that count reports the dump's number of selected blocks."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    selector = choose(kind, before["a"])
    in_a = count(selector, before["a"])
    total = sum(count(selector, grid) for grid in before.values())
    expect(total > in_a > 0, f"{selector.words} must be on grid a and others")
    named = world.ess_text(f"!ess admin blocks count {selector.words} {yard.only('a')}")
    expect_in(selector.counted(in_a), named, "count of one grid")
    everyone = world.ess_text(f"!ess admin blocks count {selector.words}")
    expect_in(selector.counted(total), everyone, "count of every grid")
    for key, grid in read_yard(world, yard).items():
        expect_untouched(before[key], grid)


@pytest.mark.parametrize("kind", ["general", "type", "subtype"])
def test_blocks_off_then_on_changes_only_the_selected_blocks(
    world: World, kind: str
) -> None:
    """Check that off disables the selected blocks of one grid and on restores them."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    selector = choose(kind, before["a"])
    selected = count(selector, before["a"])
    already_on = sum(
        1 for row in before["a"].functional if selector.matches(row) and row.enabled
    )
    disabled = already_on if kind == "type" else selected
    off_line = f"!ess admin blocks off {selector.words} {yard.only('a')}"
    expect_in(f"Disabled {selector.phrase(disabled)}.", world.ess_text(off_line), "off")
    wait_state(
        world,
        yard.name("a"),
        state_after(before["a"], selector, enabled=False),
    )
    for key in ("b", "c", "d"):
        expect_untouched(before[key], world.require_grid(yard.name(key)))
    if kind == "type":
        again = world.ess_text(off_line)
        expect_in(f"Disabled {selector.phrase(0)}.", again, "off of disabled blocks")
    on_line = f"!ess admin blocks on {selector.words} {yard.only('a')}"
    expect_in(f"Enabled {selector.phrase(selected)}.", world.ess_text(on_line), "on")
    wait_state(
        world,
        yard.name("a"),
        state_after(before["a"], selector, enabled=True),
    )
    for key in ("b", "c", "d"):
        expect_untouched(before[key], world.require_grid(yard.name(key)))


@pytest.mark.parametrize("kind", ["type", "subtype"])
def test_blocks_remove_takes_the_selected_blocks_off_the_grid(
    world: World, kind: str
) -> None:
    """Check that remove drops the blocks and their share of the types map."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    grid = before["a"]
    selector = choose(kind, grid)
    removed = [row for row in grid.functional if selector.matches(row)]
    line = f"!ess admin blocks remove {selector.words} {yard.only('a')}"
    reply = world.ess_text(line)
    expect_in(f"Removed {selector.phrase(len(removed))}.", reply, "remove")
    wait_for(
        lambda: world.require_grid(yard.name("a")).blocks == grid.blocks - len(removed),
        f"{yard.name('a')} to lose {len(removed)} blocks",
        SETTLE_TIMEOUT,
        SETTLE_INTERVAL,
    )
    after = world.require_grid(yard.name("a"))
    per_type = Counter(row.type for row in removed)
    for type_name, gone in per_type.items():
        expect_equal(
            after.count(type_name), grid.count(type_name) - gone, f"{type_name} left"
        )
    expect_equal(
        state(after),
        Counter(
            (row.type, row.subtype, row.enabled)
            for row in grid.functional
            if not selector.matches(row)
        ),
        "functional blocks left",
    )
    for key in ("b", "c", "d"):
        expect_untouched(before[key], world.require_grid(yard.name(key)))


@pytest.mark.parametrize("kind", ["type", "subtype"])
def test_blocks_selectors_ignore_case_and_the_reply_repeats_what_was_typed(
    world: World, kind: str
) -> None:
    """Check that a type or subtype is matched without regard to case."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    selector = choose(kind, before["a"])
    expected = count(selector, before["a"])
    for typed in (selector.value.upper(), selector.value.lower()):
        text = world.ess_text(
            f"!ess admin blocks count {kind} {typed} {yard.only('a')}"
        )
        expect_in(
            Selector(kind, typed).counted(expected), text, f"count typed as {typed}"
        )


@pytest.mark.parametrize("category", list(GENERAL_TYPES))
def test_blocks_general_categories(world: World, category: str) -> None:
    """Check count, off and on of a category, which may select no block at all."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    selector = Selector("general", category)
    selected = count(selector, before["a"])

    def line(verb: str) -> str:
        return f"!ess admin blocks {verb} general {category.lower()} {yard.only('a')}"

    expect_in(
        selector.counted(selected),
        world.ess_text(line("count")),
        "count",
    )
    expect_in(
        f"Disabled {selector.phrase(selected)}.",
        world.ess_text(line("off")),
        "off",
    )
    wait_state(
        world,
        yard.name("a"),
        state_after(before["a"], selector, enabled=False),
    )
    expect_in(
        f"Enabled {selector.phrase(selected)}.",
        world.ess_text(line("on")),
        "on",
    )
    wait_state(
        world,
        yard.name("a"),
        state_after(before["a"], selector, enabled=True),
    )
    for key in ("b", "c", "d"):
        expect_untouched(before[key], world.require_grid(yard.name(key)))


@pytest.mark.parametrize("form", list(ADDRESSING))
def test_blocks_are_addressed_by_cleanup_conditions(world: World, form: str) -> None:
    """Check that the conditions after the selector pick the grids that are used."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    conditions, accepts = ADDRESSING[form](yard)
    addressed = [key for key, grid in before.items() if accepts(grid)]
    expect(len(addressed) > 0, f"{form} addresses no grid")
    if form != "no-conditions":
        expect(len(addressed) < len(before), f"{form} addresses every grid")
    selector = Selector("general", CATEGORY_POWER)
    total = sum(count(selector, before[key]) for key in addressed)
    expect(total > 0, "the addressed grids have no Power block")
    expect_in(
        selector.counted(total),
        world.ess_text(f"!ess admin blocks count {selector.words} {conditions}"),
        "count",
    )
    expect_in(
        f"Disabled {selector.phrase(total)}.",
        world.ess_text(f"!ess admin blocks off {selector.words} {conditions}"),
        "off",
    )
    for key, grid in before.items():
        if key in addressed:
            wait_state(
                world,
                grid.name,
                state_after(grid, selector, enabled=False),
            )
        else:
            expect_untouched(grid, world.require_grid(grid.name))


@pytest.mark.parametrize("verb", list(VERB_PREFIX))
@pytest.mark.parametrize("kind", ["type", "subtype"])
def test_blocks_with_an_unknown_selector_are_refused(
    world: World, verb: str, kind: str
) -> None:
    """Check that a selector the world does not define is refused and changes nothing."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    text = world.ess_text(
        f"!ess admin blocks {verb} {kind} {MISSING_BLOCK} {yard.only('a')}"
    )
    expect_in(
        f"Unknown block {kind} '{MISSING_BLOCK}'. Nothing was changed.", text, verb
    )
    for key, grid in read_yard(world, yard).items():
        expect_untouched(before[key], grid)


@pytest.mark.parametrize("verb", list(VERB_PREFIX))
@pytest.mark.parametrize(
    ("tail", "fragment"),
    [
        ("bogus", "Unknown cleanup condition 'bogus'."),
        ("name", "Cleanup condition 'name' requires an argument."),
        ("blockslessthan abc", "Condition 'blockslessthan' could not read 'abc' as a whole number."),
    ],
)
def test_blocks_report_bad_conditions_and_change_nothing(
    world: World, verb: str, tail: str, fragment: str
) -> None:
    """Check the error reply of a bad condition for every verb."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    selector = choose("type", before["a"])
    text = world.ess_text(f"!ess admin blocks {verb} {selector.words} {tail}")
    expect_in(fragment, text, f"{verb} {tail}")
    for key, grid in read_yard(world, yard).items():
        expect_untouched(before[key], grid)


@pytest.mark.parametrize(
    ("line", "fragment"),
    [
        ("count general Nothing", "is not a valid BlockCategory"),
        ("off general", "missing argument <category>"),
        ("count type", "missing argument <type>"),
        ("remove subtype", "missing argument <subtype>"),
    ],
)
def test_blocks_report_bad_arguments(world: World, line: str, fragment: str) -> None:
    """Check the usage errors of a bad category and of a missing selector value."""
    text = world.ess_text(f"!ess admin blocks {line}")
    expect_in(fragment, text, line)
    expect_in("Usage:", text, line)


def test_blocks_need_admin(world: World) -> None:
    """Check that a Moderator caller is refused and an Admin caller is served."""
    yard = spawn_yard(world)
    before = read_yard(world, yard)
    selector = choose("type", before["a"])
    caller = yard.owner_a.identity_id
    off = f"!ess admin blocks off {selector.words} {yard.only('a')}"
    refused = "\n".join(world.as_caller(caller, "Moderator", off))
    expect_in(NO_PERMISSION, refused, "moderator caller")
    expect_untouched(before["a"], world.require_grid(yard.name("a")))
    counted = "\n".join(
        world.as_caller(
            caller,
            "Admin",
            f"!ess admin blocks count {selector.words} {yard.only('a')}",
        )
    )
    expect_in(selector.counted(count(selector, before["a"])), counted, "admin caller")
