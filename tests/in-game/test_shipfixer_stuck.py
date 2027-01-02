"""A ship stuck in another grid or the terrain is pasted at a free place outside
of it (SE-3526). These tests run the command as the server console and need no
game client."""

# ruff: noqa: F811 - tests take the imported fixtures as arguments of the same name

from __future__ import annotations

import itertools
import math
import time

import links
import prefabs
import pytest
from session import offset
from test_shipfixer_links import (  # noqa: F401 - fixtures
    driver,
    lock,
    parallel,
    pole,
    server,
    settle,
    ship,
    spawn,
)

ROOM = 9  # Large cells along each side of the closed station, its walls included
AT = (0.0, 0.0, -500.0)
SIDE_M = ROOM * 2.5
# The middle of the window
WINDOW = (ROOM // 2, ROOM // 2, ROOM - 1)
FIXED = "Ship was fixed!"
MOVED = "Ship was fixed! It was stuck, so it is at a free place nearby now."
NO_PLACE = "Ship was fixed, but it is still stuck: there is no free place nearby."
LOCKED = (
    "Ship was fixed, but it is still stuck. Unlock its landing gear and "
    "connectors, then try again."
)


def station() -> prefabs.Grid:
    """A closed room with a window of 3x3 cells in its +z wall"""
    room = prefabs.Grid("Room", AT, slab=(0, 0, 0))
    window = range(ROOM // 2 - 1, ROOM // 2 + 2)
    for cell in itertools.product(range(ROOM), repeat=3):
        x, y, z = cell
        if not any(c in (0, ROOM - 1) for c in cell):
            continue
        glass = z == ROOM - 1 and x in window and y in window
        room.armor(cell, "LargeWindowSquare" if glass else None)
    return room


def barbell(shift_m: float = 0.0) -> prefabs.Grid:
    """Two plates of small blocks and a bar between them, which goes through the
    window. The shift moves it out of the room."""
    length = 14
    x, y, z = offset(AT, *(c * 2.5 for c in WINDOW))
    grid = prefabs.Grid(
        "Barbell",
        (x - 1, y - 1, z - length / 4 + shift_m),
        static=False,
        size="Small",
        slab=(5, 5, 1),
    )
    for cell in itertools.product(range(5), range(5)):
        grid.armor((*cell, length))
    for cz in range(1, length):
        grid.armor((2, 2, cz))
    return grid


def plane(foot_m: float) -> prefabs.Grid:
    """A hull in front of the window, with a magnetic plate whose foot is behind
    the glass by that much"""
    x, y, z = offset(AT, *(c * 2.5 for c in WINDOW))
    grid = prefabs.Grid(
        "Plane",
        (x - 2.5, y - 2.5, z - 1.25 - foot_m + 3.75),
        static=False,
        slab=(3, 3, 1),
    )
    grid.add(
        "cell_plate",
        (1, 1, -1),
        forward="Up",
        up="Backward",
        extra="<AutoLock>false</AutoLock>",
    )
    return grid


def fix(driver, name: str) -> str:
    command = f'!ess admin fixship "{name}"'
    assert driver.run(command).startswith("Are you sure")
    return driver.run(command)


def place(driver, name: str):
    return driver.snapshot().of(f"{name}#1").position


def outside_m(position) -> float:
    """How far a point is from the space within the walls, 0 when inside. The
    window's pane is on the inner side of its cells."""
    low = [c + 1.25 for c in AT]
    return math.dist(
        position, [min(max(p, a), a + SIDE_M - 5) for p, a in zip(position, low)]
    )


@pytest.mark.parametrize("shift_m", [-2.0, 0.0, 2.0])
def test_a_ship_through_a_window_comes_out(driver, shift_m):
    spawn(driver, station(), barbell(shift_m))
    time.sleep(1)
    before = place(driver, "Barbell")
    assert fix(driver, "Barbell") == MOVED
    after = place(driver, "Barbell")
    assert outside_m(after) > 0.1
    assert math.dist(before, after) < SIDE_M
    # It is free there: the next fix leaves it alone
    assert fix(driver, "Barbell") == FIXED
    assert math.dist(after, place(driver, "Barbell")) < 0.1


@pytest.mark.parametrize("foot_m", [0.6, 1.2, 1.8])
def test_a_magnetic_plate_through_a_window_comes_out(driver, foot_m):
    spawn(driver, station(), plane(foot_m))
    before = place(driver, "Plane")
    assert fix(driver, "Plane") == MOVED
    after = place(driver, "Plane")
    assert after[2] - before[2] > foot_m
    assert fix(driver, "Plane") == FIXED


def test_a_locked_ship_keeps_its_place(driver):
    """Its plate is locked to the window it went through"""
    stuck = plane(1.8)
    spawn(driver, station(), stuck)
    lock(driver, stuck.blocks["cell_plate"])
    before = place(driver, "Plane")
    assert fix(driver, "Plane") == LOCKED
    assert math.dist(before, place(driver, "Plane")) < 0.1


def test_a_ship_landed_on_a_platform_stays(driver, pole):
    """Its gear stands on the platform and isn't locked"""
    top = offset(pole, dy=60)
    lander = ship("Lander", offset(top, 5, 5.2, 5))
    lander.add("gear", (1, -1, 1))
    spawn(driver, prefabs.Grid("Pad", top, slab=(7, 1, 7)), lander)
    time.sleep(3)
    before = place(driver, "Lander")
    assert fix(driver, "Lander") == FIXED
    assert math.dist(before, place(driver, "Lander")) < 0.1


def test_a_ship_in_a_closed_room_stays_there(driver):
    """Nothing goes through it, so the command is no way out of the room"""
    spawn(driver, station(), ship("Guest", offset(AT, 7.5, 7.5, 7.5)))
    time.sleep(1)
    before = place(driver, "Guest")
    assert fix(driver, "Guest") == FIXED
    assert math.dist(before, place(driver, "Guest")) < 0.1


def test_a_ship_with_a_cart_in_its_passage_stays(driver):
    """The cart is a grid of its own, in the ship's hollow blocks"""
    ship = prefabs.Grid("Carrier", offset(AT, 0, 0, 200), static=False, slab=(0, 0, 0))
    for z in range(5):
        ship.armor((0, 0, z), "PassageSciFi", "Passage")
    ship.add("battery", (0, 1, 2))
    cart = prefabs.Grid(
        "Cart",
        offset(AT, -0.5, -0.5, 204.5),
        static=False,
        size="Small",
        slab=(3, 3, 3),
    )
    spawn(driver, ship, cart)
    time.sleep(1)
    before = driver.snapshot()
    assert fix(driver, "Carrier") == FIXED
    after = driver.snapshot()
    for name in ("Carrier#1", "Cart#1"):
        assert math.dist(before.of(name).position, after.of(name).position) < 0.1


def test_a_ship_without_a_free_place_stays(driver, parallel):
    """In a window between two rooms, both inside a closed hull"""
    driver.configure(ShipFixerInParallel=parallel, ShipFixerSafeSearchRadius=10)
    hull = prefabs.Grid("Hull", offset(AT, -25, -25, -25), slab=(0, 0, 0))
    n = ROOM + 20
    for cell in itertools.product(range(n), repeat=3):
        if any(c in (0, n - 1) for c in cell):
            hull.armor(cell)
    spawn(driver, hull, station(), barbell())
    time.sleep(1)
    before = place(driver, "Barbell")
    assert fix(driver, "Barbell") == NO_PLACE
    assert math.dist(before, place(driver, "Barbell")) < 0.5


def test_a_ship_is_moved_out_of_every_grid_around(driver):
    """The next room around the first one is no free place either"""
    hull = prefabs.Grid("Hull", offset(AT, -25, -25, -25), slab=(0, 0, 0))
    n = ROOM + 20
    for cell in itertools.product(range(n), repeat=3):
        if any(c in (0, n - 1) for c in cell):
            hull.armor(cell)
    spawn(driver, hull, station(), barbell())
    time.sleep(1)
    assert fix(driver, "Barbell") == MOVED
    low = offset(AT, -26.25, -26.25, -26.25)
    after = place(driver, "Barbell")
    assert any(p < a or p > a + n * 2.5 for p, a in zip(after, low))


def test_a_stuck_ship_keeps_out_of_a_safe_zone(driver):
    """Someone's zone covers the way straight out of the window"""
    x, y, z = offset(AT, *(c * 2.5 for c in WINDOW))
    centre = (x, y, z + 40)
    spawn(driver, station(), barbell())
    driver.probe("safezone", *centre, 34)
    time.sleep(1)
    assert fix(driver, "Barbell") == MOVED
    after = place(driver, "Barbell")
    assert outside_m(after) > 0.1
    assert math.dist(after, centre) > 34


@pytest.mark.parametrize("depth_m", [20, 30])
def test_a_ship_in_the_ground_comes_out(driver, pole, depth_m):
    mole = prefabs.Grid("Mole", offset(pole, dy=-depth_m), static=False, slab=(3, 5, 3))
    spawn(driver, mole)
    assert fix(driver, "Mole") == MOVED
    # The ground is uneven: what counts is the surface at the new place
    x, y, z = place(driver, "Mole")
    assert y > links.vector(driver.probe("ground", x, y, z))[1] - 0.5
    assert fix(driver, "Mole") == FIXED


def test_a_ship_standing_on_the_ground_stays(driver, pole):
    spawn(driver, ship("Lander", offset(pole, dy=4)))
    time.sleep(8)
    before = place(driver, "Lander")
    assert fix(driver, "Lander") == FIXED
    # It slides a little on the slope
    assert math.dist(before, place(driver, "Lander")) < 0.5


def test_subgrids_move_along(driver):
    """A rotor's top on the far side of the hull comes out with it"""
    at = offset(AT, *(c * 2.5 for c in WINDOW))
    base = prefabs.Grid("Crane", offset(at, dz=-5), static=False, slab=(1, 1, 5))
    base.add("stator", (0, 1, 4), extra="<RotorLock>true</RotorLock>")
    spawn(driver, station(), base)
    assert driver.probe("attach", base.blocks["stator"], "Top").isdigit()
    before = driver.snapshot()
    assert fix(driver, "Crane") == MOVED
    after = driver.snapshot(before)
    assert after.links == before.links
    gaps = [
        math.dist(s.of("Crane#1").position, s.of("Top#1").position)
        for s in (before, after)
    ]
    assert gaps[0] == pytest.approx(gaps[1], abs=0.05)
