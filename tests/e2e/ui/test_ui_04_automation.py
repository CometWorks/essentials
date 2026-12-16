# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Auto commands: the editor on Auto Commands › Commands and the Live status sub tab.

Covered: adding auto commands in the list editor (name, trigger, interval, and
a step with an action, a command and a delay in the nested list), Apply, the
config the server then holds, the Automation tab (table, filter, the empty
filter result, Refresh snapshot) against ``automation.read``, editing a
trigger, removing entries, cloning an auto command (the name, the new id, the
trigger of the copy and the steps), and a plain text setting (the restart
sequence). Sim speed cloning is covered by test_ui_10.

Not covered: that an auto command runs at its time (that is the server's timer,
not the page), and the day-of-week flag checkboxes.
"""

from __future__ import annotations

from typing import TYPE_CHECKING

import pytest

from tests.e2e.quasar import as_dict, as_list, as_str
from tests.expect import expect, expect_equal, expect_in

from .page import button
from .support import config_entry, config_list, member

if TYPE_CHECKING:
    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

AUTO = "AutoCommands"
TIMED = ("Timed", 2)
DISABLED = ("Disabled", 0)
ANNOUNCE = ("Announce", 1)
COPY = " copy"
INTERVAL = "00:30:00"
STEP_DELAY = "00:00:05"
STEP_TEXT = "Hello from the browser test"
RESTART_SEQUENCE = "OnRestartSequence"


def snapshot_names(world: World) -> list[str]:
    """Return the names of the commands ``automation.read`` reports."""
    answer = world.client.essentials("automation.read", {"serverId": world.server_id})
    return [
        as_str(as_dict(row, "command").get("name"), "name")
        for row in as_list(answer.get("commands"), "commands")
    ]


def snapshot_ids(world: World) -> list[str]:
    """Return the ids of the commands ``automation.read`` reports."""
    answer = world.client.essentials("automation.read", {"serverId": world.server_id})
    return [
        as_str(as_dict(row, "command").get("id"), "id")
        for row in as_list(answer.get("commands"), "commands")
    ]


def refresh_snapshot(ui: EssentialsUi) -> None:
    """Open Auto Commands › Live status and read the snapshot again."""
    ui.select_tab("Auto Commands", "Live status")
    button(ui.page, "Refresh snapshot").click()
    ui.page.locator(".ess-toolbar, .ess-empty").first.wait_for()


def test_add_edit_and_remove_an_auto_command(ui: EssentialsUi, world: World) -> None:
    """A command made in the editor is applied, listed, edited and removed."""
    name = world.unique("uiauto")
    editor = ui.list_editor(AUTO)
    expect_equal(editor.count(), 0, "auto commands before")
    editor.add()
    expect_equal(editor.count(), 1, "auto commands after Add")
    editor.fill(0, "Name", name)
    editor.pick(0, "Trigger", "Timed (every interval)")
    editor.fill(0, "Repeat every", INTERVAL)
    steps = editor.nested(0)
    steps.add()
    expect_equal(steps.count(), 1, "steps after Add")
    steps.pick(0, "Action", "Announce (chat to all)")
    steps.fill(0, "Command", STEP_TEXT)
    steps.fill(0, "Delay", STEP_DELAY)
    ui.wait_config_state("Unsaved changes")
    ui.shot("auto-command-edited")
    ui.check_axe("auto-command-editor")
    ui.apply()

    saved = config_list(world, AUTO)
    expect_equal(len(saved), 1, "auto commands on the server")
    expect_equal(member(saved[0], "Name"), name, "name")
    expect_in(member(saved[0], "Trigger"), TIMED, "trigger")
    expect_equal(member(saved[0], "Interval"), INTERVAL, "interval")
    step_rows = [
        as_dict(row, "step") for row in as_list(member(saved[0], "Steps"), "Steps")
    ]
    expect_equal(len(step_rows), 1, "steps on the server")
    expect_in(member(step_rows[0], "Action"), ANNOUNCE, "step action")
    expect_equal(member(step_rows[0], "Command"), STEP_TEXT, "step text")
    expect_equal(member(step_rows[0], "Delay"), STEP_DELAY, "step delay")
    expect_in(name, snapshot_names(world), "automation.read")

    refresh_snapshot(ui)
    row = ui.page.locator(".ess-table tbody tr", has_text=name)
    row.wait_for(state="visible")
    before = row.locator(".ess-pill").first.inner_text()
    ui.check_axe("automation-with-a-command")

    editor = ui.list_editor(AUTO)
    editor.pick(0, "Trigger", "Disabled (only via runauto)")
    ui.apply()
    expect_in(
        member(config_list(world, AUTO)[0], "Trigger"), DISABLED, "trigger after edit"
    )
    refresh_snapshot(ui)
    row.wait_for(state="visible")
    expect(
        row.locator(".ess-pill").first.inner_text() != before,
        "the trigger did not change",
    )

    editor = ui.list_editor(AUTO)
    editor.remove(0)
    ui.page.locator(f"#ess-opt-{AUTO}").wait_for()
    expect_equal(editor.count(), 0, "auto commands after Remove")
    ui.apply()
    expect_equal(config_list(world, AUTO), [], "auto commands on the server")
    refresh_snapshot(ui)
    ui.page.locator(".ess-empty", has_text="No commands match this filter").wait_for()


def check_clone_on_server(world: World, name: str) -> None:
    """Check what the server holds after ``name`` and its copy were applied."""
    saved = config_list(world, AUTO)
    expect_equal(
        [member(entry, "Name") for entry in saved], [name, name + COPY], "names saved"
    )
    expect_in(member(saved[0], "Trigger"), TIMED, "trigger of the original")
    expect_in(member(saved[1], "Trigger"), DISABLED, "trigger of the copy")
    expect_equal(member(saved[1], "Interval"), INTERVAL, "interval of the copy")
    copied_steps = as_list(member(saved[1], "Steps"), "Steps")
    expect_equal(len(copied_steps), 1, "steps of the copy on the server")
    expect_equal(
        member(as_dict(copied_steps[0], "step"), "Command"), STEP_TEXT, "copied step"
    )
    ids = snapshot_ids(world)
    expect_equal(len(ids), 2, "ids reported by automation.read")
    expect(all(ids), f"a command has no id: {ids}")
    expect_equal(len(set(ids)), len(ids), "the ids are not unique")
    lines = world.ess("!ess admin listauto")
    original_prefix = f"- {name} [Timed]"
    copy_prefix = f"- {name}{COPY} [Disabled]"
    expect_equal(
        len([line for line in lines if line.startswith(original_prefix)]),
        1,
        "listauto lines of the original",
    )
    expect_equal(
        len([line for line in lines if line.startswith(copy_prefix)]),
        1,
        "listauto lines of the copy",
    )


def test_an_auto_command_is_cloned_disabled_with_its_steps(
    ui: EssentialsUi, world: World
) -> None:
    """Clone copies a command and its steps; the copy has its own name and id."""
    name = world.unique("uiclone")
    editor = ui.list_editor(AUTO)
    editor.add()
    editor.fill(0, "Name", name)
    editor.pick(0, "Trigger", "Timed (every interval)")
    editor.fill(0, "Repeat every", INTERVAL)
    steps = editor.nested(0)
    steps.add()
    steps.pick(0, "Action", "Announce (chat to all)")
    steps.fill(0, "Command", STEP_TEXT)
    steps.fill(0, "Delay", STEP_DELAY)
    expect_in(
        "A clone starts disabled",
        editor.editor.locator(".ess-list-hint").inner_text(),
        "the hint next to the list's buttons",
    )

    editor.clone(0)
    expect_equal(editor.count(), 2, "auto commands after Clone")
    editor.wait_focus(1)
    ui.wait_config_state("Unsaved changes")
    expect_equal(editor.value(0, "Name"), name, "name of the original")
    expect_equal(editor.value(1, "Name"), name + COPY, "name of the copy")
    expect_equal(editor.value(0, "Trigger"), "Timed", "trigger of the original")
    expect_equal(editor.value(1, "Trigger"), "Disabled", "trigger of the copy")
    expect_equal(editor.value(1, "Interval"), INTERVAL, "interval of the copy")
    copied = editor.nested(1)
    expect_equal(copied.count(), 1, "steps of the copy")
    expect_equal(copied.value(0, "Command"), STEP_TEXT, "step text of the copy")
    expect_equal(copied.value(0, "Delay"), STEP_DELAY, "step delay of the copy")
    copied.fill(0, "Command", "changed in the copy")
    steps = editor.nested(0)
    expect_equal(
        steps.value(0, "Command"), STEP_TEXT, "the original step after the copy changed"
    )
    copied = editor.nested(1)
    copied.fill(0, "Command", STEP_TEXT)
    ui.check_axe("auto-command-cloned")
    ui.apply()

    check_clone_on_server(world, name)

    refresh_snapshot(ui)
    row = ui.page.locator(".ess-table tbody tr", has_text=name + COPY)
    row.wait_for(state="visible")
    expect_equal(
        row.locator(".ess-pill").first.inner_text(), "Disabled", "trigger on the tab"
    )


def test_there_is_no_clone_button_without_an_entry(ui: EssentialsUi) -> None:
    """With no entry there is nothing to clone; an entry has an enabled Clone button."""
    editor = ui.list_editor(AUTO)
    clones = editor.editor.locator(".ess-list-clone")
    expect_equal(editor.count(), 0, "auto commands before")
    expect_equal(clones.count(), 0, "Clone buttons of no entry")
    editor.add()
    expect_equal(clones.count(), 1, "Clone buttons of one entry")
    expect(editor.clone_button(0).is_enabled(), "Clone is disabled for an entry")
    editor.remove(0)
    expect_equal(clones.count(), 0, "Clone buttons after Remove")


def test_the_automation_filter_narrows_the_table(
    ui: EssentialsUi, world: World
) -> None:
    """The filter keeps the commands whose name matches and reports when none does."""
    first = world.unique("uifilter")
    second = world.unique("uiother")
    editor = ui.list_editor(AUTO)
    editor.add()
    editor.fill(0, "Name", first)
    editor.add()
    editor.fill(1, "Name", second)
    # The Commands view hides Sim speed events as soon as their trigger changes,
    # so both triggers are set while both entries are still visible.
    editor.pick(0, "Trigger", "Simulation speed")
    editor.pick(0, "Trigger", "Simulation speed")
    ui.apply()
    expect_equal(
        sorted(snapshot_names(world)), sorted([first, second]), "automation.read"
    )

    refresh_snapshot(ui)
    ui.page.locator(".ess-table tbody tr").nth(1).wait_for()
    box = ui.page.get_by_label("Filter automation commands")
    box.fill(first)
    ui.page.locator(".ess-table tbody tr", has_text=second).wait_for(state="detached")
    expect_equal(
        ui.page.locator(".ess-table tbody tr").count(), 1, "rows after the filter"
    )
    box.fill("zzz-no-such-command")
    ui.page.locator(".ess-empty", has_text="No commands match this filter").wait_for()
    ui.check_axe("automation-filter-empty")


def test_a_text_setting_is_applied(ui: EssentialsUi, world: World) -> None:
    """A text setting (the restart sequence) is typed and applied."""
    ui.set_text(RESTART_SEQUENCE, "uiseq")
    ui.apply()
    expect_equal(config_entry(world, RESTART_SEQUENCE), "uiseq", RESTART_SEQUENCE)
