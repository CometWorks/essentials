"""What a fixed ship holds on to and what holds on to it: subgrids on rotors,
hinges and pistons, locked connectors, landing gear and magnetic plates.

A fix swaps the grids within one tick, so no tick may see a link missing and
nothing may move. These tests run the command as the server console and need no
game client."""

from __future__ import annotations

import time

import links
import prefabs
import pytest
import session
import world
from session import SERVER, offset

# The Moon, with its north pole as the test site
MOON = (16384.0, 136384.0, -113616.0)
MOON_DIAMETER_M = 19000
WATCHED_TICKS = 60
OWNERS = (world.PLAYER_A, world.PLAYER_B, world.PLAYER_C, world.NPC, 0)
SHARES = ("None", "Faction", "All")


@pytest.fixture(scope="module")
def server():
    """The server alone; the one of the other tests when it is up"""
    started = not SERVER.pid()
    if started:
        session.prepare()
        SERVER.start()
    yield links.Driver(SERVER)
    if started:
        SERVER.stop()


@pytest.fixture(params=[True, False], ids=["parallel", "serial"])
def parallel(request):
    return request.param


@pytest.fixture
def driver(server, parallel):
    server.configure(ShipFixerInParallel=parallel)
    server.probe("clear")
    return server


def spawn(driver, *grids: prefabs.Grid) -> None:
    path = SERVER.root / "links-test.xml"
    path.write_text(prefabs.prefab_file(grids), encoding="utf-8")
    assert driver.spawn_file(path) == [g.entity_id for g in grids]


def lock(driver, block_id: int, timeout: float = 10.0) -> None:
    deadline = time.monotonic() + timeout
    while driver.probe("lock", block_id) != "locked":
        assert time.monotonic() < deadline, f"Could not lock {block_id}"


def settle(driver, timeout: float = 20.0) -> links.Snapshot:
    """Waits until nothing in the world moves any more"""
    deadline = time.monotonic() + timeout
    last = driver.snapshot()
    while True:
        time.sleep(0.5)
        now = driver.snapshot(last)
        changed = links.differences(last, now, 0.005)
        if not changed:
            return now
        assert time.monotonic() < deadline, "\n".join(changed)
        last = now


def fix(driver, name: str, times: int = 2, moved_m: float = links.MOVED_M):
    """Fixes the ship and checks that nothing but its entity ids changed,
    during the swap and after it. Returns the snapshots around the fixes."""
    before = driver.snapshot()
    held = tuple(len(before.linked(kind)) for kind in "MCL")
    command = f'!ess admin fixship "{name}"'
    last = before
    for _ in range(times):
        assert driver.run(command).startswith("Are you sure")
        watch = driver.watch(WATCHED_TICKS)
        assert driver.run(command) == "Ship was fixed!"
        rows = driver.watched(watch)
        assert {row[2:5] for row in rows} == {held}
        after = driver.snapshot(before)
        changed = links.differences(before, after, moved_m)
        assert not changed, "\n".join(changed)
        ids = {key: after.of(key).entity_id for key in after.places}
        assert ids[f"{name}#1"] != before.of(f"{name}#1").entity_id
        # The game's entity list is right on every thread: the old grids are off it, the new ones on it
        for key, new_id in ids.items():
            old_id = last.of(key).entity_id
            assert driver.probe("registered", new_id) == "True True"
            if old_id != new_id:
                assert driver.probe("registered", old_id) == "False False"
        last = after
    return before, after


def same_grid(before, after, name: str) -> bool:
    """The grid was not pasted again"""
    key = f"{name}#1"
    return before.of(key).entity_id == after.of(key).entity_id


def build_arm(driver, base: prefabs.Grid) -> None:
    """A rotor on the base, with a piston on its top, a hinge on the piston and
    armor on the hinge, each on a grid of its own, blocks of several owners"""

    def top_of(block_id: int, name: str) -> int:
        top = driver.probe("attach", block_id, name)
        assert top.isdigit(), top
        return int(top)

    def build(grid: int, kind: str, subtype: str, up: str, owner: int) -> int:
        built = driver.probe(
            "build", grid, kind, subtype, 0, 1, 0, "Forward", up, owner
        )
        assert built.isdigit() and built != "0", (subtype, built)
        # Off, so it doesn't extend or turn by itself
        driver.probe("action", built, "OnOff_Off")
        return int(built)

    grid = top_of(base.blocks["stator"], "Arm1")
    block = build(grid, "ExtendedPistonBase", "LargePistonBase", "Up", OWNERS[1])
    grid = top_of(block, "Arm2")
    # A hinge stands on its right side
    block = build(grid, "MotorAdvancedStator", "LargeHinge", "Right", OWNERS[2])
    grid = top_of(block, "Arm3")
    driver.probe(
        "build",
        grid,
        "CubeBlock",
        world.ARMOR["Large"],
        -1,
        0,
        0,
        "Forward",
        "Up",
        OWNERS[3],
    )


@pytest.mark.parametrize("slab", [(5, 1, 5), (30, 8, 30)], ids=["small", "large"])
def test_nested_subgrids_stay_attached(driver, slab):
    base = prefabs.Grid("Crane", (0, 0, -200), slab=slab, owner=world.PLAYER_B)
    cell = (2, slab[1], 2)
    base.add("stator", cell, extra="<RotorLock>true</RotorLock>")
    for i, owner in enumerate(OWNERS):
        for j, share in enumerate(SHARES):
            if i < slab[0] and j != 2:
                base.add(
                    "cargo",
                    (i, slab[1], 3 + j),
                    name=f"cargo{i}{j}",
                    owner=owner,
                    share=share,
                )
    spawn(driver, base)
    build_arm(driver, base)
    settle(driver)
    before, _ = fix(driver, "Crane", times=3)
    assert len(before.linked("M")) == 3


@pytest.fixture(scope="module")
def pole(server):
    """The ground at the Moon's north pole, up is +y"""
    x, y, z = MOON
    server.probe("planet", "Moon", MOON_DIAMETER_M, *MOON)
    return links.vector(server.probe("ground", x, y + MOON_DIAMETER_M / 2, z))


def ship(name: str, position, **kwargs) -> prefabs.Grid:
    g = prefabs.Grid(name, position, static=False, slab=(3, 1, 3), **kwargs)
    g.add("battery", (0, 1, 0))
    return g


def hang(driver, pole):
    """From a rack in the air hangs a ship on a connector, with another ship on
    its magnetic plate below it, and next to it a third ship on its own plate.
    Stands hold them up until everything is locked."""
    top = offset(pole, dy=60)
    rack = prefabs.Grid("Rack", top, slab=(12, 1, 3), owner=world.PLAYER_A)
    rack.add("battery", (6, 1, 0))
    rack.add("connector", (1, -1, 1), forward="Down", up="Forward", share="All")
    hanger = ship("Hanger", offset(top, dy=-3 * 2.5), owner=world.PLAYER_B)
    hanger.add("connector", (1, 1, 1), forward="Up", up="Forward", share="All")
    tick = ship("Tick", offset(top, dy=-6 * 2.5), owner=world.PLAYER_C)
    tick._xml.pop()  # The plate takes the battery's place
    tick.blocks.pop("battery")
    tick.add("plate", (0, 1, 0), up="Down")
    bat = ship("Bat", offset(top, dx=7 * 2.5, dy=-3 * 2.5), owner=world.PLAYER_B)
    bat._xml.pop()
    bat.blocks.pop("battery")
    bat.add("plate", (0, 1, 0), up="Down")
    stands = [
        prefabs.Grid("Stand", offset(top, dy=-7 * 2.5), slab=(3, 1, 3)),
        prefabs.Grid("Stand", offset(top, dx=7 * 2.5, dy=-4 * 2.5), slab=(3, 1, 3)),
    ]
    spawn(driver, rack, hanger, tick, bat, *stands)
    lock(driver, hanger.blocks["connector"])
    lock(driver, tick.blocks["plate"])
    lock(driver, bat.blocks["plate"])
    for stand in stands:
        driver.probe("remove", stand.entity_id)
    settle(driver)


def test_locks_to_other_grids_hold_in_gravity(driver, pole):
    hang(driver, pole)
    others = {"Rack", "Hanger", "Tick", "Bat"}
    # The rack is fixed as well: everything hanging on it has to find it again
    for name in sorted(others):
        before, after = fix(driver, name)
        assert len(before.linked("C")) == 2
        assert len(before.linked("L")) == 2
        assert all(same_grid(before, after, other) for other in others - {name})


def test_landing_gear_stays_locked_to_the_ground(driver, pole):
    lander = ship("Lander", offset(pole, dy=8), owner=world.PLAYER_B)
    lander.add("gear", (1, -2, 0))
    spawn(driver, lander)
    settle(driver)
    lock(driver, lander.blocks["gear"])
    settle(driver)
    before, _ = fix(driver, "Lander")
    assert [v[2] for v in before.linked("L").values()] == ["voxel"]


def test_docked_ships_can_be_fixed_along(driver, parallel):
    driver.configure(ShipFixerInParallel=parallel, ShipFixerIncludeConnectorDocked=True)
    dock = prefabs.Grid("Dock", (0, 0, -300), slab=(7, 1, 7), owner=world.PLAYER_A)
    dock.add("battery", (0, 1, 0))
    dock.add("connector", (3, 1, 3), forward="Up", up="Forward", share="All")
    guest = ship("Guest", offset(dock.position, 5, 7.5, 5), owner=world.PLAYER_B)
    guest.add("connector", (1, -1, 1), forward="Down", up="Forward", share="All")
    spawn(driver, dock, guest)
    lock(driver, guest.blocks["connector"])
    settle(driver)
    before, after = fix(driver, "Guest")
    assert not same_grid(before, after, "Dock")


def test_a_transfer_keeps_the_links(driver, parallel):
    """Every block of the ship and its subgrids changes hands, and they stay together"""
    driver.configure(ShipFixerInParallel=parallel, ShipFixerTransferForceEnabled=True)
    base = prefabs.Grid("Crane", (0, 0, -200), owner=world.PLAYER_B)
    base.add("stator", (2, 1, 2), extra="<RotorLock>true</RotorLock>")
    base.add("cargo", (0, 1, 0), owner=world.PLAYER_C)
    spawn(driver, base)
    build_arm(driver, base)
    before = settle(driver)
    command = f"!ess admin fixship forcetransfer {world.PLAYER_A} Crane"
    assert driver.run(command).startswith("Are you sure")
    assert driver.run(command) == "Ship was fixed!"
    after = driver.snapshot(before)
    assert after.links == before.links
    for g in after.places.values():
        assert {b[3] for b in g.blocks.values()} == {str(world.PLAYER_A)}
        assert {b[1] for b in g.blocks.values()} <= {str(world.PLAYER_A), "0"}


def test_a_docked_ship_keeps_up_with_a_moving_carrier(driver):
    at, speed = (0, 0, -400), (0, 0, -30)
    carrier = prefabs.Grid(
        "Carrier",
        at,
        static=False,
        slab=(7, 1, 7),
        owner=world.PLAYER_A,
        velocity=speed,
    )
    carrier.add("battery", (0, 1, 0))
    carrier.add("connector", (3, 1, 3), forward="Up", up="Forward", share="All")
    shuttle = ship(
        "Shuttle",
        offset(at, 2 * 2.5, 3 * 2.5, 2 * 2.5),
        owner=world.PLAYER_B,
        velocity=speed,
    )
    shuttle.add("connector", (1, -1, 1), forward="Down", up="Forward", share="All")
    spawn(driver, carrier, shuttle)
    lock(driver, shuttle.blocks["connector"])
    time.sleep(1)
    before, after = fix(driver, "Shuttle", moved_m=float("inf"))
    assert same_grid(before, after, "Carrier")
    ends = [after.of(f"{n}#1") for n in ("Carrier", "Shuttle")]
    for end in ends:
        assert end.velocity == pytest.approx(speed, abs=0.5)
    # Still at the same place on the carrier
    for snapshot in (before, after):
        gap = [
            b - a
            for a, b in zip(
                snapshot.of("Carrier#1").position, snapshot.of("Shuttle#1").position
            )
        ]
        assert gap == pytest.approx((5, 7.5, 5), abs=0.1)
