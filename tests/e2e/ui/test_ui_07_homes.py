# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The Homes tab: list, delete, delete all, back up, restore, copy.

The homes are the three seed homes of tests/docker/seed/homes-backup.json (two
made-up players), restored through ``homes.restore`` before each test, as the
operations suite does. Covered: loading a player's homes, the empty and refused
loads, Delete with its dialog (Cancel and confirm), Delete all, Back up and the
path it shows, Restore with its dialog, the Copy buttons (the clipboard is read
back), the central sync card, and axe on the tab and on its dialogs. Each change
is checked through ``homes.list``.

Not covered: homes of a player who is online, and the teleport commands (they
need a player's own character).
"""

from __future__ import annotations

import math
from typing import TYPE_CHECKING

import pytest

from tests.e2e.quasar import as_str
from tests.expect import expect, expect_equal, expect_in

from .page import button
from .support import (
    PLAYER_ONE,
    PLAYER_TWO,
    SEED_HOMES,
    central_home_count,
    homes_of,
    seed_homes,
)

if TYPE_CHECKING:
    from playwright.sync_api import Locator

    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

GHOST_PLAYER = "76561198000000999"
ROWS = ".ess-table tbody tr"
CLIPBOARD = "navigator.clipboard.readText()"


@pytest.fixture
def seeded(world: World) -> World:
    """Give the test the three seed homes."""
    seed_homes(world)
    return world


def load_homes(ui: EssentialsUi, player: str) -> None:
    """Type a player into Homes › Players and click Load homes."""
    ui.select_tab("Homes", "Players")
    box = ui.page.get_by_placeholder("Name or Steam ID")
    box.fill(player)
    box.press("Tab")
    ui.dismiss_alerts()
    button(ui.page, "Load homes").click()


def home_row(ui: EssentialsUi, name: str) -> Locator:
    """Return the table row of a home."""
    return ui.page.locator(ROWS, has=ui.page.locator("strong", has_text=name))


def test_load_homes_lists_a_players_homes(ui: EssentialsUi, seeded: World) -> None:
    """The table lists exactly the homes the server lists, with their positions."""
    load_homes(ui, PLAYER_ONE)
    ui.page.locator(ROWS).nth(1).wait_for()
    expect_equal(ui.page.locator(ROWS).count(), len(SEED_HOMES[PLAYER_ONE]), "rows")
    for name, position in homes_of(seeded, PLAYER_ONE).items():
        row = home_row(ui, name)
        expect_equal(row.count(), 1, f"row of {name}")
        text = row.locator(".ess-mono").inner_text()
        rounded = (str(math.floor(position[0])), str(math.ceil(position[0])))
        expect(
            any(value in text for value in rounded),
            f"{name}: {text!r} is not {position}",
        )
    expect(
        not button(ui.page, "Delete all").is_disabled(),
        "Delete all is disabled for a loaded player",
    )
    ui.shot("homes-loaded")
    ui.check_axe("homes-loaded")


def test_loading_needs_a_player_and_an_existing_one(
    ui: EssentialsUi, seeded: World
) -> None:
    """No player: a notice. An unknown player: its error. No homes: empty."""
    ui.select_tab("Homes")
    expect(
        button(ui.page, "Delete all").is_disabled(),
        "Delete all is enabled before a load",
    )
    ui.allow_refusals()
    ui.dismiss_alerts()
    button(ui.page, "Load homes").click()
    ui.wait_notice("Enter a player name or Steam ID first.")

    load_homes(ui, f"nobody-{seeded.unique('x')}")
    ui.wait_error("was not found")
    ui.check_axe("homes-error")

    load_homes(ui, GHOST_PLAYER)
    ui.page.locator(".ess-empty", has_text=f"No homes for {GHOST_PLAYER}").wait_for()


def test_delete_one_home_asks_and_removes_only_that_home(
    ui: EssentialsUi, seeded: World
) -> None:
    """Delete asks first: Cancel keeps the home, confirming removes it."""
    load_homes(ui, PLAYER_ONE)
    ui.page.locator(ROWS).nth(1).wait_for()
    button(home_row(ui, "alpha"), "Delete").click()
    ui.wait_dialog("Delete home")
    ui.check_axe("delete-home-dialog")
    ui.shot("delete-home-dialog")
    ui.cancel_dialog()
    expect_equal(
        sorted(homes_of(seeded, PLAYER_ONE)), ["alpha", "bravo"], "homes after Cancel"
    )

    ui.dismiss_alerts()
    button(home_row(ui, "alpha"), "Delete").click()
    ui.wait_dialog("Delete home")
    ui.confirm_dialog("Delete home")
    ui.wait_notice("alpha")
    expect_equal(sorted(homes_of(seeded, PLAYER_ONE)), ["bravo"], "homes of the player")
    expect_equal(
        sorted(homes_of(seeded, PLAYER_TWO)), ["charlie"], "homes of the other player"
    )
    expect_equal(ui.page.locator(ROWS).count(), 1, "rows after the delete")


def test_delete_all_homes_of_a_player(ui: EssentialsUi, seeded: World) -> None:
    """Delete all asks, then removes every home of that player and no other."""
    load_homes(ui, PLAYER_ONE)
    ui.page.locator(ROWS).nth(1).wait_for()
    button(ui.page, "Delete all").click()
    ui.wait_dialog("Delete all homes")
    ui.check_axe("delete-all-homes-dialog")
    ui.confirm_dialog("Delete all homes")
    ui.page.locator(".ess-empty", has_text=f"No homes for {PLAYER_ONE}").wait_for()
    expect_equal(homes_of(seeded, PLAYER_ONE), {}, "homes of the player")
    expect_equal(
        sorted(homes_of(seeded, PLAYER_TWO)), ["charlie"], "homes of the other player"
    )


def test_back_up_and_restore_the_homes(ui: EssentialsUi, seeded: World) -> None:
    """Back up shows the file; Restore brings a deleted home back."""
    ui.select_tab("Homes", "Backup")
    ui.dismiss_alerts()
    button(ui.page, "Back up").click()
    notice = ui.wait_notice("Homes backed up to ")
    path = as_str(seeded.state().get("backupPath"), "backupPath")
    expect_in(path, notice, "backup notice")
    expect_in(path, ui.page.locator(".ess-copy-row code").inner_text(), "shown path")

    seeded.client.essentials(
        "homes.delete",
        {"serverId": seeded.server_id, "player": PLAYER_ONE, "home": "alpha"},
    )
    expect_equal(sorted(homes_of(seeded, PLAYER_ONE)), ["bravo"], "homes after delete")
    load_homes(ui, PLAYER_ONE)
    ui.page.locator(ROWS).first.wait_for()

    ui.select_tab("Homes", "Backup")
    ui.dismiss_alerts()
    button(ui.page, "Restore").click()
    ui.wait_dialog("Restore homes backup")
    ui.check_axe("restore-homes-dialog")
    ui.confirm_dialog("Restore backup")
    ui.wait_notice("Restored")
    expect_equal(
        sorted(homes_of(seeded, PLAYER_ONE)), ["alpha", "bravo"], "homes after Restore"
    )


def test_copy_buttons_put_text_on_the_clipboard(
    ui: EssentialsUi, seeded: World
) -> None:
    """Copy on a home and the copy button of the backup path fill the clipboard."""
    load_homes(ui, PLAYER_TWO)
    ui.page.locator(ROWS).first.wait_for()
    row = ui.page.locator(ROWS).first
    shown = row.locator(".ess-mono").inner_text()
    ui.dismiss_alerts()
    button(row, "Copy").click()
    ui.wait_notice("Copied home position.")
    expect_equal(ui.page.evaluate(CLIPBOARD), shown, "clipboard after Copy")

    ui.select_tab("Homes", "Backup")
    ui.dismiss_alerts()
    button(ui.page, "Back up").click()
    ui.wait_notice("Homes backed up to ")
    ui.dismiss_alerts()
    ui.page.get_by_role("button", name="Copy backup path").click()
    ui.wait_notice("Copied backup path.")
    expect_in(".json", str(ui.page.evaluate(CLIPBOARD)), "clipboard")
    expect_equal(sorted(homes_of(seeded, PLAYER_TWO)), ["charlie"], "seed homes")


def test_the_central_sync_card_counts_the_homes(
    ui: EssentialsUi, seeded: World
) -> None:
    """The card shows the number of central homes the server reports."""
    ui.select_tab("Homes", "Sync")
    card = ui.page.locator(".ess-sync-card", has_text="Quasar central sync")
    expect_in(str(central_home_count(seeded)), card.inner_text(), "central sync card")
