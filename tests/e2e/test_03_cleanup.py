# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Cleanup: ``!ess admin cleanup scan``, ``list``, ``delete``, ``help``.

Every test spawns a small fleet of grids that differ in owner, size, static
state, block count, PCU, block types and subtypes and in name, runs the command
as the server console and checks the reply and the world (``!e2e dump grids``).
The expected set of grids is computed in Python from the dump, so no block
count or subtype of a blueprint is written in this file. Each condition under
test is combined with ``name ^<test prefix>-`` (the conditions are ANDed), which
keeps the grids of the test apart and makes the line of a ``delete`` unique: the
confirmation of ``delete`` is keyed by the exact line.

Not covered: ``haspilot`` with a pilot (needs a character in a cockpit), the
skipping of piloted grids, ``poweredgriddistancegreaterthan`` and the positive
side of ``haspower`` (whether a spawned battery or reactor has capacity left is
not in the dump), ``insideplanet`` with a planet (the world has no voxels),
``playerdistance*`` with a player online (no player connects), ``ownedby npc``
and ``ownedby pirates`` (source reading: ``ownedby npc`` asks for a faction id
with an identity id, so it cannot be told from a bug without a real run), and
the 30 second expiry of the ``delete`` confirmation.
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .harness import Grid, Identity, World, wait_for

if TYPE_CHECKING:
    from collections.abc import Callable, Mapping

pytestmark = pytest.mark.e2e

GONE_TIMEOUT = 30.0
GONE_INTERVAL = 1.0
NEAR_X = 1000
MID_X = 3000
FAR_X = 5000
NEAR_LIMIT = 2000
FAR_LIMIT = 4000
HUGE_DISTANCE = 1_000_000
PAIR = 2
ORIGIN = (0.0, 0.0, 0.0)
CONFIRM = "Run the same command again within 30 seconds to confirm."
NO_PERMISSION = "You do not have permission to use that command."
POWER_TYPES = frozenset(
    {"Reactor", "BatteryBlock", "SolarPanel", "FueledPowerProducer", "WindTurbine"}
)
HELP_ALIASES = (
    "name",
    "blockslessthan",
    "blocksgreaterthan",
    "pcugreaterthan",
    "pculessthan",
    "hasgridtype",
    "hasownertype",
    "haspower / nopower",
    "insideplanet",
    "playerdistancelessthan / playerdistancegreaterthan",
    "poweredgriddistancegreaterthan",
    "centerdistancelessthan / centerdistancegreaterthan",
    "ownedby",
    "hastype / notype",
    "hastype-fast / notype-fast",
    "hassubtype / nosubtype",
    "hassubtype-fast / nosubtype-fast",
    "haspilot",
)
ERROR_CASES = (
    ("bogus", "Unknown cleanup condition 'bogus'. Use !ess admin cleanup help."),
    ("name", "Cleanup condition 'name' requires an argument."),
    ("name haspower", "Cleanup condition 'name' requires an argument."),
    ("ownedby", "Cleanup condition 'ownedby' requires an argument."),
    ("haspower x", "Cleanup condition 'haspower' does not accept an argument."),
    ("blockslessthan abc", "Condition 'blockslessthan' could not read 'abc' as a whole number."),
    ("centerdistancelessthan abc", "Condition 'centerdistancelessthan' could not read 'abc' as a number."),
    ("name (", "Invalid regex:"),
)

Plan = tuple[str, frozenset[str]]

# suffix, blueprint, owner key, static
FLEET_PLAN = (
    ("alpha", "ship-small", "a", False),
    ("beta", "ship-large", "a", False),
    ("gamma", "station-small", "b", True),
    ("delta", "ship-large", "b", True),
)


@dataclass(frozen=True)
class Fleet:
    """The grids one test spawned: owners A and B and the grids by name."""

    base: str
    owner_a: Identity
    owner_b: Identity
    grids: dict[str, Grid]


def spawn_fleet(world: World) -> Fleet:
    """Spawn four grids that differ in owner, size, static state and blocks."""
    base = world.unique("cl")
    owners = {
        "a": world.identity(world.unique("owna")),
        "b": world.identity(world.unique("ownb")),
    }
    for suffix, blueprint, owner, static in FLEET_PLAN:
        world.grid(
            blueprint,
            f"{base}-{suffix}",
            owners[owner].identity_id,
            static=static,
        )
    found = world.grids(f"{base}-")
    expect_equal(len(found), len(FLEET_PLAN), "grids spawned for the fleet")
    return Fleet(base, owners["a"], owners["b"], {grid.name: grid for grid in found})


def _present(world: World, base: str) -> frozenset[str]:
    """Return the names of the world's grids that belong to one test."""
    return frozenset(grid.name for grid in world.grids(f"{base}-"))


def _named(fleet: Fleet, test: Callable[[Grid], bool]) -> frozenset[str]:
    """Return the names of the fleet's grids a test accepts."""
    return frozenset(name for name, grid in fleet.grids.items() if test(grid))


def _plan(fleet: Fleet, conditions: str, expected: frozenset[str]) -> Plan:
    """Return the line and the expected names of a condition that splits the fleet."""
    total = len(fleet.grids)
    expect(
        0 < len(expected) < total,
        f"{conditions!r} must match some but not all of the {total} fleet grids, "
        f"the fleet gives {sorted(expected)}",
    )
    return f"{conditions} name ^{fleet.base}-", expected


def _spread(values: list[int], what: str) -> tuple[int, int]:
    """Return the lowest and highest value, which must differ."""
    low, high = min(values), max(values)
    expect(low < high, f"the fleet's grids all have the same {what} ({low})")
    return low, high


def _type_names(grid: Grid) -> frozenset[str]:
    """Return the block types of a grid's functional blocks."""
    return frozenset(row.type for row in grid.functional)


def _subtype_names(grid: Grid) -> frozenset[str]:
    """Return the block subtypes of a grid's functional blocks."""
    return frozenset(row.subtype for row in grid.functional)


def _distinguishing(
    fleet: Fleet, names_of: Callable[[Grid], frozenset[str]]
) -> list[str]:
    """Return the values that some, but not all, of the fleet's grids have."""
    per_grid = [names_of(grid) for grid in fleet.grids.values()]
    every: set[str] = set()
    for names in per_grid:
        every |= names
    return [
        value
        for value in sorted(every)
        if 0 < sum(value in names for names in per_grid) < len(per_grid)
    ]


def _selector_plan(
    fleet: Fleet,
    condition: str,
    names_of: Callable[[Grid], frozenset[str]],
    *,
    invert: bool,
    fast: bool,
) -> Plan:
    """Build a type or subtype condition from the values the dump shows."""
    picks = _distinguishing(fleet, names_of)
    if not picks:
        pytest.skip(f"no {condition} value is on some fleet grids but not all")
    chosen = picks[:PAIR] if fast else picks[:1]

    def has_any(grid: Grid) -> bool:
        return any(value in names_of(grid) for value in chosen)

    if len(chosen) == PAIR and all(has_any(grid) for grid in fleet.grids.values()):
        chosen = chosen[:1]
    expected = _named(fleet, lambda grid: has_any(grid) != invert)
    return _plan(fleet, f"{condition} {','.join(chosen)}", expected)


def _by_name_exact(fleet: Fleet) -> Plan:
    """Build ``name`` with an anchored pattern."""
    target = f"{fleet.base}-alpha"
    return _plan(fleet, f"name ^{target}$", _named(fleet, lambda g: g.name == target))


def _by_name_alternation(fleet: Fleet) -> Plan:
    """Build ``name`` with a pattern that has an alternation."""
    expected = _named(fleet, lambda g: g.name.endswith(("-alpha", "-delta")))
    return _plan(fleet, "name -(alpha|delta)$", expected)


def _blocks_less(fleet: Fleet) -> Plan:
    """Build ``blockslessthan`` from the highest block count."""
    _, high = _spread([grid.blocks for grid in fleet.grids.values()], "block count")
    expected = _named(fleet, lambda g: g.blocks < high)
    return _plan(fleet, f"blockslessthan {high}", expected)


def _blocks_greater(fleet: Fleet) -> Plan:
    """Build ``blocksgreaterthan`` from the lowest block count."""
    low, _ = _spread([grid.blocks for grid in fleet.grids.values()], "block count")
    expected = _named(fleet, lambda g: g.blocks > low)
    return _plan(fleet, f"blocksgreaterthan {low}", expected)


def _pcu_less(fleet: Fleet) -> Plan:
    """Build ``pculessthan`` from the highest PCU."""
    _, high = _spread([grid.pcu for grid in fleet.grids.values()], "PCU")
    return _plan(fleet, f"pculessthan {high}", _named(fleet, lambda g: g.pcu < high))


def _pcu_greater(fleet: Fleet) -> Plan:
    """Build ``pcugreaterthan`` from the lowest PCU."""
    low, _ = _spread([grid.pcu for grid in fleet.grids.values()], "PCU")
    return _plan(fleet, f"pcugreaterthan {low}", _named(fleet, lambda g: g.pcu > low))


def _owned_by_id(fleet: Fleet) -> Plan:
    """Build ``ownedby`` with an identity id."""
    owner = fleet.owner_a.identity_id
    expected = _named(fleet, lambda g: owner in g.big_owners)
    return _plan(fleet, f"ownedby {owner}", expected)


def _owned_by_name(fleet: Fleet) -> Plan:
    """Build ``ownedby`` with an identity name."""
    owner = fleet.owner_b.identity_id
    expected = _named(fleet, lambda g: owner in g.big_owners)
    return _plan(fleet, f"ownedby {fleet.owner_b.name}", expected)


def _small_of_b(fleet: Fleet) -> Plan:
    """Build two conditions: a grid size and an owner."""
    owner = fleet.owner_b.identity_id
    expected = _named(fleet, lambda g: g.size == "Small" and owner in g.big_owners)
    return _plan(fleet, f"hasgridtype small ownedby {owner}", expected)


def _large_and_static(fleet: Fleet) -> Plan:
    """Build two grid type conditions."""
    expected = _named(fleet, lambda g: g.size == "Large" and g.static)
    return _plan(fleet, "hasgridtype large hasgridtype static", expected)


def _ship_over_minimum(fleet: Fleet) -> Plan:
    """Build a grid type and a block count condition."""
    low, _ = _spread([grid.blocks for grid in fleet.grids.values()], "block count")
    expected = _named(fleet, lambda g: not g.static and g.blocks > low)
    return _plan(fleet, f"hasgridtype ship blocksgreaterthan {low}", expected)


CASES: dict[str, Callable[[Fleet], Plan]] = {
    "name-exact": _by_name_exact,
    "name-alternation": _by_name_alternation,
    "blockslessthan": _blocks_less,
    "blocksgreaterthan": _blocks_greater,
    "pculessthan": _pcu_less,
    "pcugreaterthan": _pcu_greater,
    "gridtype-static": lambda f: _plan(
        f, "hasgridtype static", _named(f, lambda g: g.static)
    ),
    "gridtype-ship": lambda f: _plan(
        f, "hasgridtype ship", _named(f, lambda g: not g.static)
    ),
    "gridtype-large": lambda f: _plan(
        f, "hasgridtype large", _named(f, lambda g: g.size == "Large")
    ),
    "gridtype-small": lambda f: _plan(
        f, "hasgridtype small", _named(f, lambda g: g.size == "Small")
    ),
    "ownedby-id": _owned_by_id,
    "ownedby-name": _owned_by_name,
    "hastype": lambda f: _selector_plan(
        f, "hastype", _type_names, invert=False, fast=False
    ),
    "notype": lambda f: _selector_plan(
        f, "notype", _type_names, invert=True, fast=False
    ),
    "hastype-fast": lambda f: _selector_plan(
        f, "hastype-fast", _type_names, invert=False, fast=True
    ),
    "notype-fast": lambda f: _selector_plan(
        f, "notype-fast", _type_names, invert=True, fast=True
    ),
    "hassubtype": lambda f: _selector_plan(
        f, "hassubtype", _subtype_names, invert=False, fast=False
    ),
    "nosubtype": lambda f: _selector_plan(
        f, "nosubtype", _subtype_names, invert=True, fast=False
    ),
    "hassubtype-fast": lambda f: _selector_plan(
        f, "hassubtype-fast", _subtype_names, invert=False, fast=True
    ),
    "nosubtype-fast": lambda f: _selector_plan(
        f, "nosubtype-fast", _subtype_names, invert=True, fast=True
    ),
    "size-and-owner": _small_of_b,
    "large-and-static": _large_and_static,
    "ship-and-blocks": _ship_over_minimum,
}


CENTER_CASES: dict[str, tuple[str, Callable[[float], bool]]] = {
    "less": (
        f"centerdistancelessthan {NEAR_LIMIT}",
        lambda distance: distance < NEAR_LIMIT,
    ),
    "greater": (
        f"centerdistancegreaterthan {FAR_LIMIT}",
        lambda distance: distance >= FAR_LIMIT,
    ),
    "between": (
        (
            f"centerdistancelessthan {FAR_LIMIT} "
            f"centerdistancegreaterthan {NEAR_LIMIT}"
        ),
        lambda distance: NEAR_LIMIT <= distance < FAR_LIMIT,
    ),
}


def check_scan(world: World, conditions: str, expected: int) -> None:
    """Check the reply of ``cleanup scan`` for a condition line."""
    text = world.ess_text(f"!ess admin cleanup scan {conditions}")
    expect_in(f"Found {expected} grids matching the given conditions.", text, "scan")


def check_list(
    world: World,
    grids: Mapping[str, Grid],
    conditions: str,
    expected: frozenset[str],
) -> None:
    """Check that ``cleanup list`` names exactly the expected grids, sorted."""
    text = world.ess_text(f"!ess admin cleanup list {conditions}")
    header = f"Found {len(expected)} grids matching the given conditions."
    expect_in(header, text, "list header")
    for name, grid in grids.items():
        if name in expected:
            expect_in(f"{name} ({grid.blocks:,} block(s), ", text, "list row")
            expect_in(f"entity {grid.entity_id})", text, "list row")
        else:
            expect_not_in(f"{name} (", text, "list of a grid that does not match")
    order = sorted(expected, key=str.lower)
    positions = [text.index(f"{name} (") for name in order]
    expect_equal(positions, sorted(positions), "the list is ordered by name")


def check_delete(
    world: World, base: str, conditions: str, expected: frozenset[str]
) -> None:
    """Check the two step ``cleanup delete`` and that only the expected grids go."""
    before = _present(world, base)
    line = f"!ess admin cleanup delete {conditions}"
    first = world.ess_text(line)
    if not expected:
        expect_in("Found 0 grids matching the given conditions.", first, "delete")
        expect_not_in(CONFIRM, first, "delete of nothing")
        expect_equal(_present(world, base), before, "grids after deleting nothing")
        return
    prompt = f"This will delete {len(expected)} grid(s). {CONFIRM}"
    expect_in(prompt, first, "delete confirmation prompt")
    expect_equal(_present(world, base), before, "grids after the first delete call")
    second = world.ess_text(line)
    expect_in(
        f"Deleted {len(expected)} grids matching the given conditions.",
        second,
        "delete reply",
    )
    wait_for_names(world, base, before - expected)


def wait_for_names(world: World, base: str, expected: frozenset[str]) -> None:
    """Wait until the test's grids are exactly the expected names."""
    wait_for(
        lambda: _present(world, base) == expected,
        f"the grids of {base} to be {sorted(expected)}",
        GONE_TIMEOUT,
        GONE_INTERVAL,
    )
    expect_equal(_present(world, base), expected, "grids left after the delete")


def exercise(
    world: World, base: str, conditions: str, expected: frozenset[str]
) -> None:
    """Run scan, list and delete for one condition line and check all three."""
    grids = {grid.name: grid for grid in world.grids(f"{base}-")}
    check_scan(world, conditions, len(expected))
    check_list(world, grids, conditions, expected)
    check_delete(world, base, conditions, expected)


@pytest.mark.parametrize("case", list(CASES))
def test_cleanup_scan_reports_exactly_the_matching_grids(
    world: World, case: str
) -> None:
    """Check that scan counts the grids a condition matches and deletes nothing."""
    fleet = spawn_fleet(world)
    conditions, expected = CASES[case](fleet)
    check_scan(world, conditions, len(expected))
    expect_equal(_present(world, fleet.base), frozenset(fleet.grids), "grids")


@pytest.mark.parametrize("case", list(CASES))
def test_cleanup_list_lists_exactly_the_matching_grids(
    world: World, case: str
) -> None:
    """Check that list names the matching grids with blocks and entity id."""
    fleet = spawn_fleet(world)
    conditions, expected = CASES[case](fleet)
    check_list(world, fleet.grids, conditions, expected)
    expect_equal(_present(world, fleet.base), frozenset(fleet.grids), "grids")


@pytest.mark.parametrize("case", list(CASES))
def test_cleanup_delete_removes_exactly_the_matching_grids(
    world: World, case: str
) -> None:
    """Check that delete asks first, then removes the matching grids only."""
    fleet = spawn_fleet(world)
    conditions, expected = CASES[case](fleet)
    check_delete(world, fleet.base, conditions, expected)


def test_cleanup_scan_without_conditions_counts_every_grid(world: World) -> None:
    """Check that scan with no condition matches every unpiloted grid."""
    fleet = spawn_fleet(world)
    everything = len(world.grids())
    expect(everything >= len(fleet.grids), "the world holds the fleet")
    check_scan(world, "", everything)


@pytest.mark.parametrize("case", list(CENTER_CASES))
def test_cleanup_center_distance_conditions(world: World, case: str) -> None:
    """Check the world center distance conditions and their inverse."""
    base = world.unique("cd")
    owner = world.identity(world.unique("own"))
    for suffix, x in (("near", NEAR_X), ("mid", MID_X), ("far", FAR_X)):
        world.grid(
            "ship-small",
            f"{base}-{suffix}",
            owner.identity_id,
            position=(x, 0, 0),
        )
    grids = {grid.name: grid for grid in world.grids(f"{base}-")}
    distance = {
        name: math.dist(grid.position, ORIGIN) for name, grid in grids.items()
    }
    expect(distance[f"{base}-near"] < NEAR_LIMIT, f"near grid at {distance}")
    expect(NEAR_LIMIT <= distance[f"{base}-mid"] < FAR_LIMIT, f"mid at {distance}")
    expect(distance[f"{base}-far"] >= FAR_LIMIT, f"far grid at {distance}")
    text, accepts = CENTER_CASES[case]
    expected = frozenset(name for name, d in distance.items() if accepts(d))
    expect(0 < len(expected) < len(grids), f"{case} must split the grids")
    exercise(world, base, f"{text} name ^{base}-", expected)


def test_cleanup_haspower_and_nopower_split_the_grids(world: World) -> None:
    """Check that haspower and nopower are exact opposites of each other."""
    fleet = spawn_fleet(world)

    def listed(condition: str) -> frozenset[str]:
        text = world.ess_text(
            f"!ess admin cleanup list {condition} name ^{fleet.base}-"
        )
        return frozenset(name for name in fleet.grids if f"{name} (" in text)

    powered = listed("haspower")
    unpowered = listed("nopower")
    expect_equal(powered & unpowered, frozenset(), "grids in both lists")
    expect_equal(powered | unpowered, frozenset(fleet.grids), "grids in a list")
    for name, grid in fleet.grids.items():
        if not POWER_TYPES & set(grid.types):
            expect_in(name, unpowered, "a grid with no power block has no power")


@pytest.mark.parametrize(
    ("owner_type", "matches"),
    [("npc", "all"), ("npcs", "all"), ("player", "none"), ("players", "none")],
)
def test_cleanup_owner_type_of_npc_identities(
    world: World, owner_type: str, matches: str
) -> None:
    """Check hasownertype: the helper's identities are NPCs, never players."""
    fleet = spawn_fleet(world)
    expected = frozenset(fleet.grids) if matches == "all" else frozenset()
    check_scan(world, f"hasownertype {owner_type} name ^{fleet.base}-", len(expected))
    check_list(
        world,
        fleet.grids,
        f"hasownertype {owner_type} name ^{fleet.base}-",
        expected,
    )


def test_cleanup_owner_type_nobody_matches_grids_without_an_owner(
    world: World,
) -> None:
    """Check hasownertype nobody and ownedby nobody on a grid owned by 0."""
    base = world.unique("cn")
    owner = world.identity(world.unique("own"))
    world.grid("ship-small", f"{base}-owned", owner.identity_id)
    world.grid("ship-small", f"{base}-orphan", 0)
    grids = {grid.name: grid for grid in world.grids(f"{base}-")}
    orphan = grids[f"{base}-orphan"]
    owners = orphan.big_owners
    first = owners[0] if owners and owners[0] != 0 else 0
    expect(first == 0 and len(owners) <= 1, f"orphan grid has owners {owners}")
    expect_equal(
        grids[f"{base}-owned"].big_owners, (owner.identity_id,), "owned grid owners"
    )
    nobody = frozenset({f"{base}-orphan"})
    check_list(world, grids, f"hasownertype nobody name ^{base}-", nobody)
    if not owners:
        check_list(world, grids, f"ownedby nobody name ^{base}-", nobody)
    check_list(
        world,
        grids,
        f"hasownertype player name ^{base}-",
        frozenset(),
    )


@pytest.mark.parametrize(
    "conditions",
    [
        "name ^NoSuchGridName$",
        "haspilot",
        "insideplanet",
        f"playerdistancelessthan {HUGE_DISTANCE}",
    ],
)
def test_cleanup_conditions_that_match_nothing(
    world: World, conditions: str
) -> None:
    """Check that a value nothing has, or an empty world feature, finds 0 grids."""
    fleet = spawn_fleet(world)
    line = f"{conditions} name ^{fleet.base}-"
    check_scan(world, line, 0)
    check_list(world, fleet.grids, line, frozenset())
    check_delete(world, fleet.base, line, frozenset())


@pytest.mark.parametrize(
    ("conditions", "fragment"),
    [
        (
            "hasgridtype bogus",
            "Unknown grid type 'bogus'. Use large, small, ship or static.",
        ),
        (
            "hasownertype bogus",
            "Unknown owner type 'bogus'. Use npc, nobody, player or pirates.",
        ),
        ("hastype NoSuchBlockType", "Unknown block type 'NoSuchBlockType'."),
        ("hassubtype NoSuchSubtype", "Unknown block subtype 'NoSuchSubtype'."),
        ("ownedby NoSuchOwnerName", "No player or identity called 'NoSuchOwnerName'."),
    ],
)
def test_cleanup_conditions_with_unknown_values_are_refused(
    world: World, conditions: str, fragment: str
) -> None:
    """Check that a value the world does not define stops the command and leaves the grids."""
    fleet = spawn_fleet(world)
    line = f"{conditions} name ^{fleet.base}-"
    text = world.ess_text(f"!ess admin cleanup scan {line}")
    expect_in(fragment, text, conditions)
    expect_equal(_present(world, fleet.base), frozenset(fleet.grids), "grids left")


def test_cleanup_player_distance_greater_matches_when_no_player_is_online(
    world: World,
) -> None:
    """Check playerdistancegreaterthan, the inverse of the less-than condition."""
    fleet = spawn_fleet(world)
    line = f"playerdistancegreaterthan 1 name ^{fleet.base}-"
    check_scan(world, line, len(fleet.grids))
    check_list(world, fleet.grids, line, frozenset(fleet.grids))


def test_cleanup_conditions_ignore_case(world: World) -> None:
    """Check that condition names and the grid type value ignore case."""
    fleet = spawn_fleet(world)
    alpha = f"{fleet.base}-alpha"
    expected = _named(fleet, lambda g: g.name == alpha and g.size == "Small")
    expect_equal(len(expected), 1, "alpha is the one small grid called alpha")
    line = f"NAME ^{alpha}$ HasGridType SMALL"
    check_scan(world, line, 1)
    check_list(world, fleet.grids, line, expected)


def test_cleanup_matches_whole_groups(world: World) -> None:
    """Check that a rotor ship is matched or skipped as one group."""
    base = world.unique("cg")
    owner = world.identity(world.unique("own"))
    world.grid("ship-rotor", f"{base}-rotor", owner.identity_id)
    world.grid("ship-small", f"{base}-solo", owner.identity_id)
    grids = {grid.name: grid for grid in world.grids(f"{base}-")}
    rotor = grids[f"{base}-rotor"]
    group = frozenset(
        name for name, grid in grids.items() if grid.entity_id in rotor.group
    )
    expect(len(group) > 1, f"the rotor ship is not a group: {sorted(group)}")
    anchor = f"name ^{base}-"
    single = frozenset({f"{base}-solo"})
    # A condition that matches one grid of a group selects the whole group, even
    # when an end anchor names only the main grid; the subgrid is <name>-sub1.
    check_list(world, grids, f"name ^{base}-rotor$ {anchor}", group)
    check_list(world, grids, f"name ^{base}-solo$ {anchor}", single)
    check_scan(world, f"name ^{base}-rotor {anchor}", len(group))
    check_list(world, grids, f"name ^{base}-rotor {anchor}", group)
    check_delete(world, base, f"name ^{base}-rotor {anchor}", group)
    expect_equal(_present(world, base), single, "the solo grid is left")


def test_cleanup_delete_confirmation_belongs_to_the_exact_conditions(
    world: World,
) -> None:
    """Check that a second delete with other conditions asks again, not deletes."""
    fleet = spawn_fleet(world)
    everything = frozenset(fleet.grids)
    alpha = f"{fleet.base}-alpha"
    beta = f"{fleet.base}-beta"
    first = f"!ess admin cleanup delete name ^{alpha}$"
    other = f"!ess admin cleanup delete name ^{beta}$"
    prompt = f"This will delete 1 grid(s). {CONFIRM}"
    expect_in(prompt, world.ess_text(first), "first prompt")
    expect_in(prompt, world.ess_text(other), "prompt for other conditions")
    expect_equal(_present(world, fleet.base), everything, "grids after two prompts")
    expect_in("Deleted 1 grids", world.ess_text(other), "confirmed delete")
    wait_for_names(world, fleet.base, everything - {beta})


def test_cleanup_delete_with_no_match_does_not_ask(world: World) -> None:
    """Check that delete of nothing says so and removes nothing."""
    fleet = spawn_fleet(world)
    text = world.ess_text("!ess admin cleanup delete name ^NoSuchGridAnywhere$")
    expect_in("Found 0 grids matching the given conditions.", text, "delete")
    expect_not_in(CONFIRM, text, "delete of nothing")
    expect_equal(_present(world, fleet.base), frozenset(fleet.grids), "grids")


@pytest.mark.parametrize("command", ["scan", "list", "delete"])
@pytest.mark.parametrize(("conditions", "fragment"), ERROR_CASES)
def test_cleanup_reports_bad_conditions(
    world: World, command: str, conditions: str, fragment: str
) -> None:
    """Check the error reply of a bad condition and that no grid is touched."""
    base = world.unique("ce")
    owner = world.identity(world.unique("own"))
    world.grid("ship-small", f"{base}-only", owner.identity_id)
    text = world.ess_text(f"!ess admin cleanup {command} {conditions}")
    expect_in(fragment, text, f"{command} {conditions}")
    expect_equal(_present(world, base), frozenset({f"{base}-only"}), "grids")


def test_cleanup_help_lists_every_condition(world: World) -> None:
    """Check that cleanup help names every condition and the pilot note."""
    text = world.ess_text("!ess admin cleanup help")
    expect_in("Cleanup conditions:", text, "help header")
    for alias in HELP_ALIASES:
        expect_in(f"{alias}: ", text, "help line")
    expect_in(
        "No haspilot condition means piloted grids are skipped by default.",
        text,
        "help note",
    )


def test_cleanup_delete_floating_objects_with_none_in_the_world(
    world: World,
) -> None:
    """Check that deleting floating objects of an empty world deletes none."""
    text = world.ess_text("!ess admin cleanup delete floatingobjects")
    expect_in("Deleted 0 floating objects.", text, "floating objects")


def test_cleanup_needs_admin(world: World) -> None:
    """Check that a Moderator caller is refused and an Admin caller is served."""
    fleet = spawn_fleet(world)
    line = f"!ess admin cleanup scan name ^{fleet.base}-"
    caller = fleet.owner_a.identity_id
    refused = "\n".join(world.as_caller(caller, "Moderator", line))
    expect_in(NO_PERMISSION, refused, "moderator caller")
    served = "\n".join(world.as_caller(caller, "Admin", line))
    expect_in(
        f"Found {len(fleet.grids)} grids matching the given conditions.",
        served,
        "admin caller",
    )
