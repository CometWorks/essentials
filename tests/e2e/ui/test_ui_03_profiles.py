# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Config profiles under Settings › Profiles: save, overwrite, load, assign, delete.

Covered: Save profile (a new name and an existing one, with the overwrite
dialog), Load (with the dialog that asks before it replaces unsaved edits and
the Cancel path), the automatic-apply checkbox of a profile and the card that
reports it, Delete with its dialog, and axe on each dialog and on the assigned
state. Every step is checked against ``profiles.list``, ``profiles.load`` and the
assignments of ``state.read``.

Every profile a test saves has a unique name and is deleted in a ``finally``.
The profile that is assigned to the server is made from the unchanged default
config, so the automatic apply that Quasar runs for it changes nothing.

Not covered: a cluster (the test server is standalone), so the "every node of
cluster" wording of the assignment row is not seen.
"""

from __future__ import annotations

from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .page import button
from .support import (
    assignment_targets,
    delete_profile_quietly,
    member,
    profile_config,
    profile_names,
    server_target,
)

if TYPE_CHECKING:
    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

COOLDOWN = "HomeCooldownSeconds"
UNSAVED = "Unsaved changes"
FIRST_VALUE = 55
SECOND_VALUE = 66


def save_profile(ui: EssentialsUi, name: str) -> None:
    """Open Settings › Profiles, type a name into Save as and save it."""
    ui.open_profiles()
    box = ui.page.get_by_placeholder("Profile name", exact=True)
    box.fill(name)
    box.press("Tab")
    ui.dismiss_alerts()
    button(ui.page, "Save profile").click()


def test_save_load_and_delete_a_profile(ui: EssentialsUi, world: World) -> None:
    """A saved profile is listed by the server and by the page; Load and Delete work."""
    name = world.unique("uiprof")
    try:
        ui.set_number(COOLDOWN, FIRST_VALUE)
        save_profile(ui, name)
        ui.wait_notice(f"Saved config profile '{name}'")
        expect_in(name, profile_names(world), "profiles on the server")
        expect_equal(
            member(profile_config(world, name), COOLDOWN), FIRST_VALUE, "saved cooldown"
        )
        expect_equal(
            ui.page.locator(f"option[value='{name}']").count(), 1, "profile in list"
        )

        ui.set_number(COOLDOWN, SECOND_VALUE)
        ui.open_profiles()
        button(ui.page, "Load").click()
        ui.wait_dialog("Discard unsaved changes?")
        ui.check_axe("load-profile-dialog")
        ui.cancel_dialog()
        expect_equal(ui.number_of(COOLDOWN), str(SECOND_VALUE), "the edit after Cancel")
        ui.open_profiles()
        button(ui.page, "Load").click()
        ui.wait_dialog("Discard unsaved changes?")
        ui.confirm_dialog("Discard and load")
        ui.wait_notice(f"Loaded profile '{name}'")
        expect_equal(ui.number_of(COOLDOWN), str(FIRST_VALUE), "the loaded value")
        expect_equal(ui.config_state(), UNSAVED, "a loaded profile is not applied yet")

        ui.open_profiles()
        button(ui.page, "Delete").click()
        ui.wait_dialog("Delete config profile")
        ui.check_axe("delete-profile-dialog")
        ui.confirm_dialog("Delete profile")
        ui.wait_notice("Config profile deleted.")
        expect_not_in(name, profile_names(world), "profiles on the server")
        expect_equal(
            ui.page.locator(f"option[value='{name}']").count(), 0, "profile in list"
        )
    finally:
        delete_profile_quietly(world, name)


def test_saving_over_an_existing_profile_asks_first(
    ui: EssentialsUi, world: World
) -> None:
    """The overwrite dialog: Cancel keeps the stored profile, Overwrite replaces it."""
    name = world.unique("uiover")
    try:
        save_profile(ui, name)
        ui.wait_notice(f"Saved config profile '{name}'")
        before = member(profile_config(world, name), COOLDOWN)
        ui.set_number(COOLDOWN, SECOND_VALUE)

        save_profile(ui, name)
        ui.wait_dialog("Overwrite config profile")
        ui.check_axe("overwrite-profile-dialog")
        ui.cancel_dialog()
        expect_equal(
            member(profile_config(world, name), COOLDOWN), before, "after Cancel"
        )

        button(ui.page, "Save profile").click()
        ui.wait_dialog("Overwrite config profile")
        ui.confirm_dialog("Overwrite profile")
        ui.wait_notice(f"Saved config profile '{name}'")
        expect_equal(
            member(profile_config(world, name), COOLDOWN),
            SECOND_VALUE,
            "after Overwrite",
        )
    finally:
        delete_profile_quietly(world, name)


def test_the_assignment_checkbox_applies_a_profile_automatically(
    ui: EssentialsUi, world: World
) -> None:
    """The checkbox assigns the profile, the card says so, unchecking undoes it."""
    name = world.unique("uiassign")
    try:
        save_profile(ui, name)
        ui.wait_notice(f"Saved config profile '{name}'")
        row = ui.page.locator(".ess-assign-row")
        row.wait_for(state="visible")
        checkbox = row.locator("input[type=checkbox]")
        expect(not checkbox.is_checked(), "the new profile starts assigned")
        expect_equal(assignment_targets(world, name), [], "targets before")

        ui.dismiss_alerts()
        ui.page.locator(".ess-alert-error").wait_for(state="detached")
        checkbox.click()
        ui.dialog.wait_for(state="visible")
        ui.confirm_dialog("Replace settings")
        ui.wait_notice(
            f"Profile '{name}' was applied to",
            f"Profile '{name}' will be applied automatically.",
        )
        expect(checkbox.is_checked(), "the checkbox did not stay checked after the confirm")
        expect_equal(assignment_targets(world, name), [server_target(world)], "targets")
        card = ui.page.locator(".ess-sync-card", has_text=name)
        card.wait_for(state="visible")
        expect_in("applied automatically", card.inner_text(), "assignment card")
        ui.check_axe("profile-assigned")

        ui.dismiss_alerts()
        checkbox.uncheck()
        ui.wait_notice(f"Profile '{name}' is no longer applied automatically.")
        expect_equal(assignment_targets(world, name), [], "targets after")
        card.wait_for(state="detached")
    finally:
        delete_profile_quietly(world, name)


def test_a_profile_name_is_needed_to_load_or_delete(ui: EssentialsUi) -> None:
    """Load and Delete stay disabled while no profile is chosen."""
    ui.open_profiles()
    expect(button(ui.page, "Load").is_disabled(), "Load is enabled without a profile")
    expect(
        button(ui.page, "Delete").is_disabled(), "Delete is enabled without a profile"
    )
