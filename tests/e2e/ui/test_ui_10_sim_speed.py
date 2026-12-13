# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Auto Commands › Sim speed: the auto commands whose trigger is Simulation speed.

Covered: the sub tab and its note, Add with the defaults, every field (compare,
threshold ratio, duration in seconds, cooldown as a time, the hysteresis
checkbox and the recovery ratio), Apply and the config the server then holds,
``!ess admin listauto`` and ``automation.read``, Clone (the copy keeps the Sim
Speed trigger and gets a unique name), the dirty state, the shared list behind
Auto Commands › Commands (which leaves Sim speed events out and says how many),
the warnings for refused ratios and names, the cooldown's own message, keyboard
use, axe, and no sideways scroll at 390 px.

Not covered: that an event fires when sim speed drops (that is the server's
timer, covered by the unit tests of the scheduler and of the hysteresis).
"""

from __future__ import annotations

import re
from typing import TYPE_CHECKING

import pytest

from tests.e2e.harness import wait_for
from tests.e2e.quasar import as_bool, as_dict, as_float, as_list, as_str
from tests.expect import expect, expect_equal, expect_in

from .page import PHONE, ListEditor, button
from .support import config_list, member

if TYPE_CHECKING:
    from playwright.sync_api import Locator

    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

TAB = "Auto Commands"
SUB = "Sim speed"
TAB_ID = "ess-tab-auto-commands"
SUB_ID = "ess-sub-auto-commands-sim-speed"
EDITOR = ".ess-tab-panel .ess-list-editor:not(.ess-list-editor-nested)"
AUTO = "AutoCommands"
SIM_SPEED = ("SimSpeed", 7)
LESS_THAN = ("LessThan", 0)
GREATER_THAN = ("GreaterThan", 1)
DEFAULT_NAME = "Sim speed event"
COPY = " copy"
DEFAULT_RATIO = 0.7
DEFAULT_SECONDS = 5.0
DEFAULT_COOLDOWN = "00:00:30"
RATIO_TEXT = "0.35"
DURATION_SECONDS = 3723
COOLDOWN_TEXT = "00:10:30"
RECOVERY_TEXT = "0.9"
WAIT_SECONDS = 10.0
POLL_SECONDS = 0.1

RATIO_MESSAGE = "sim speed ratio must be a number from 0 to 1"
RECOVERY_MESSAGE = "hysteresis ratio must be a number from 0 to 1"
COOLDOWN_MESSAGE = "Not a time"
NAME_REQUIRED = "Every command needs a name."
NAME_TAKEN = "The name is used more than once."
NO_STEPS = "it has no steps"

COMPARE = "Run when sim speed is"
RATIO = "Threshold ratio"
DURATION = "Duration"
COOLDOWN = "Cooldown"
HYSTERESIS = "Enable Hysteresis"
RECOVERY = "Recovery Ratio"

WIDE_ELEMENTS = """
() => {
    const limit = window.innerWidth + 1;
    return [...document.querySelectorAll('.ess-tab-panel *')]
        .filter((element) => !element.closest('.ess-subtabs'))
        .filter((element) => element.getBoundingClientRect().right > limit)
        .map((element) => element.tagName + '.' + element.className)
        .slice(0, 10);
}
"""


def open_tab(ui: EssentialsUi) -> ListEditor:
    """Open Auto Commands › Sim speed and return its list of events."""
    ui.select_tab(TAB, SUB)
    ui.page.locator(f"#{SUB_ID}[aria-current=page]").wait_for()
    ui.page.locator(EDITOR).wait_for()
    return ListEditor(ui.page.locator(EDITOR))


def control(row: Locator, label: str) -> Locator:
    """Return the control of an event whose label starts with ``label``."""
    return row.get_by_label(re.compile(rf"^\s*{re.escape(label)}", re.IGNORECASE))


def enter(box: Locator, text: str) -> None:
    """Type into a field and leave it, so the page reads the value."""
    box.fill(text)
    box.press("Tab")


def warnings(row: Locator) -> str:
    """Return the warnings an event shows, joined into one text."""
    return " ".join(row.locator(".ess-list-warnings li").all_inner_texts())


def field_errors(row: Locator) -> list[str]:
    """Return the messages under the fields of an event."""
    return [
        text.strip() for text in row.locator(".ess-list-field-error").all_inner_texts()
    ]


def wait_warnings(row: Locator, *fragments: str) -> None:
    """Wait until the event shows every warning fragment."""
    wait_for(
        lambda: all(fragment in warnings(row) for fragment in fragments),
        f"the warnings {fragments!r} (the page shows {warnings(row)!r})",
        WAIT_SECONDS,
        POLL_SECONDS,
    )


def wait_field_errors(row: Locator, fragment: str) -> None:
    """Wait until a field of the event shows a message with ``fragment``."""
    wait_for(
        lambda: any(fragment in text for text in field_errors(row)),
        f"a field message with {fragment!r} (the page shows {field_errors(row)!r})",
        WAIT_SECONDS,
        POLL_SECONDS,
    )


def add_event(editor: ListEditor, name: str) -> Locator:
    """Add an event, name it and return its row."""
    index = editor.count()
    editor.add()
    editor.row(index).wait_for()
    row = editor.row(index)
    enter(control(row, "Name"), name)
    return row


def events_on_server(world: World) -> list[dict[str, object]]:
    """Return the auto commands of the live config."""
    return config_list(world, AUTO)


def snapshot_rows(world: World) -> list[dict[str, object]]:
    """Return the commands ``automation.read`` reports."""
    answer = world.client.essentials("automation.read", {"serverId": world.server_id})
    return [
        as_dict(row, "command") for row in as_list(answer.get("commands"), "commands")
    ]


def listed(world: World, name: str, trigger: str) -> list[str]:
    """Return the ``listauto`` lines of one command with this trigger."""
    prefix = f"- {name} [{trigger}]"
    lines = world.ess("!ess admin listauto")
    return [line for line in lines if line.startswith(prefix)]


def test_the_sub_tab_lists_the_simulation_speed_events(ui: EssentialsUi) -> None:
    """The sub tab exists under Auto Commands and opens with the event list."""
    ui.select_tab(TAB, SUB)
    expect(ui.page.locator(f"#{SUB_ID}").is_visible(), "no Sim speed sub tab")
    expect_equal(ui.panel.get_attribute("aria-label"), TAB, "label of the panel")
    ui.panel.get_by_role("heading", name="Sim speed events").wait_for()
    expect_in("simulation speed", ui.panel.inner_text(), "the sub tab note")
    editor = ListEditor(ui.page.locator(EDITOR))
    expect_equal(editor.count(), 0, "events before Add")
    ui.page.locator(f"{EDITOR} .ess-list-empty", has_text="No entries yet").first.wait_for()
    expect_equal(ui.config_state(), "In sync", "state of a fresh view")
    expect(button(ui.page, "Reset").is_disabled(), "Reset is enabled without edits")


def test_add_creates_an_event_with_the_defaults(
    ui: EssentialsUi, world: World
) -> None:
    """Add makes a Less than 0.7 event for 5 seconds that the server then holds."""
    editor = open_tab(ui)
    editor.add()
    expect_equal(editor.count(), 1, "events after Add")
    row = editor.row(0)
    expect_equal(control(row, "Name").input_value(), DEFAULT_NAME, "name")
    expect_equal(control(row, COMPARE).input_value(), "LessThan", "compare")
    expect_equal(control(row, RATIO).input_value(), "0.7", "threshold")
    expect_equal(control(row, DURATION).input_value(), "5", "duration")
    expect_equal(control(row, COOLDOWN).input_value(), DEFAULT_COOLDOWN, "cooldown")
    expect(not control(row, HYSTERESIS).is_checked(), "hysteresis is on")
    expect_equal(control(row, RECOVERY).input_value(), "0.7", "recovery ratio")
    wait_warnings(row, NO_STEPS)
    ui.wait_config_state("Unsaved changes")
    expect_in(
        "!",
        ui.page.locator("#ess-tab-settings").inner_text(),
        "tab badge of unsaved settings",
    )
    ui.apply()

    saved = events_on_server(world)
    expect_equal(len(saved), 1, "auto commands on the server")
    entry = saved[0]
    expect_in(member(entry, "Trigger"), SIM_SPEED, "trigger")
    expect_in(member(entry, "Compare"), LESS_THAN, "compare")
    expect_equal(as_float(member(entry, "TriggerRatio")), DEFAULT_RATIO, "ratio")
    expect_equal(as_float(member(entry, "TriggerCount")), DEFAULT_SECONDS, "seconds")
    expect_equal(member(entry, "Interval"), DEFAULT_COOLDOWN, "cooldown")
    expect(not as_bool(member(entry, "HysteresisEnabled")), "hysteresis saved on")
    expect_equal(as_float(member(entry, "HysteresisRatio")), DEFAULT_RATIO, "recovery")


def test_the_hysteresis_checkbox_is_a_normal_checkbox(ui: EssentialsUi) -> None:
    """The recovery ratio stays editable; the checkbox turns the hysteresis on and off."""
    editor = open_tab(ui)
    editor.add()
    row = editor.row(0)
    checkbox = control(row, HYSTERESIS)
    expect(not checkbox.is_checked(), "hysteresis starts on")
    expect(control(row, RECOVERY).is_enabled(), "the recovery ratio is disabled")
    checkbox.set_checked(True)
    wait_for(checkbox.is_checked, "the hysteresis to turn on", WAIT_SECONDS)
    checkbox.set_checked(False)
    wait_for(
        lambda: not checkbox.is_checked(), "the hysteresis to turn off", WAIT_SECONDS
    )


def fill_every_field(editor: ListEditor, name: str) -> None:
    """Change every field of the first event."""
    row = editor.row(0)
    enter(control(row, "Name"), name)
    control(row, COMPARE).select_option(label="Greater than")
    enter(control(row, RATIO), RATIO_TEXT)
    enter(control(row, DURATION), str(DURATION_SECONDS))
    enter(control(row, COOLDOWN), COOLDOWN_TEXT)
    control(row, HYSTERESIS).set_checked(True)
    enter(control(row, RECOVERY), RECOVERY_TEXT)


def check_every_field_on_server(world: World, name: str) -> None:
    """Check the event that ``fill_every_field`` made, as the server holds it."""
    saved = events_on_server(world)
    expect_equal(len(saved), 1, "auto commands on the server")
    entry = saved[0]
    expect_equal(member(entry, "Name"), name, "name")
    expect_in(member(entry, "Trigger"), SIM_SPEED, "trigger")
    expect_in(member(entry, "Compare"), GREATER_THAN, "compare")
    expect_equal(as_float(member(entry, "TriggerRatio")), float(RATIO_TEXT), "ratio")
    expect_equal(
        as_float(member(entry, "TriggerCount")), float(DURATION_SECONDS), "seconds"
    )
    expect_equal(member(entry, "Interval"), COOLDOWN_TEXT, "cooldown")
    expect(as_bool(member(entry, "HysteresisEnabled")), "hysteresis was not saved")
    expect_equal(
        as_float(member(entry, "HysteresisRatio")), float(RECOVERY_TEXT), "recovery"
    )


def test_every_field_is_edited_applied_and_read_back(
    ui: EssentialsUi, world: World
) -> None:
    """Each field reaches the server as the model says and shows again after Apply."""
    name = world.unique("uisim")
    editor = open_tab(ui)
    editor.add()
    fill_every_field(editor, name)
    ui.wait_config_state("Unsaved changes")
    ui.shot("sim-speed-edited")
    ui.apply()

    check_every_field_on_server(world, name)
    expect_equal(len(listed(world, name, "SimSpeed")), 1, "listauto lines")
    rows = [row for row in snapshot_rows(world) if row.get("name") == name]
    expect_equal(len(rows), 1, "automation.read rows")
    expect_in(rows[0].get("trigger"), SIM_SPEED, "trigger in automation.read")

    row = editor.row(0)
    expect_equal(control(row, DURATION).input_value(), str(DURATION_SECONDS), "duration")
    expect_equal(control(row, COOLDOWN).input_value(), COOLDOWN_TEXT, "cooldown")
    expect(control(row, HYSTERESIS).is_checked(), "hysteresis not shown")
    expect_equal(control(row, RECOVERY).input_value(), RECOVERY_TEXT, "recovery")


def test_clone_keeps_the_trigger_and_gives_a_unique_name(
    ui: EssentialsUi, world: World
) -> None:
    """A clone stays on the sub tab and copies the hysteresis settings."""
    name = world.unique("uiclone")
    editor = open_tab(ui)
    row = add_event(editor, name)
    control(row, HYSTERESIS).set_checked(True)
    enter(control(row, RECOVERY), RECOVERY_TEXT)

    editor.clone(0)
    expect_equal(editor.count(), 2, "events after Clone")
    editor.wait_focus(1)
    copy = editor.row(1)
    expect_equal(control(copy, "Name").input_value(), name + COPY, "name of the copy")
    expect(control(copy, HYSTERESIS).is_checked(), "hysteresis not copied")
    expect_equal(control(copy, RECOVERY).input_value(), RECOVERY_TEXT)

    editor.clone(0)
    editor.row(2).wait_for()
    names = [control(editor.row(i), "Name").input_value() for i in range(3)]
    expect_equal(names, [name, f"{name} copy 2", name + COPY], "names after two Clones")
    ui.apply()

    saved = events_on_server(world)
    expect_equal([member(entry, "Name") for entry in saved], names, "names saved")
    for entry in saved:
        expect_in(member(entry, "Trigger"), SIM_SPEED, "trigger of an entry")
    for entry in saved[1:]:
        expect(as_bool(member(entry, "HysteresisEnabled")), "copy lost hysteresis")
        expect_equal(as_float(member(entry, "HysteresisRatio")), float(RECOVERY_TEXT))
    ids = [as_str(row.get("id"), "id") for row in snapshot_rows(world)]
    expect(all(ids), f"a command has no id: {ids}")
    expect_equal(len(set(ids)), len(saved), "the ids are not unique")
    for entry_name in names:
        expect_equal(len(listed(world, entry_name, "SimSpeed")), 1, "listauto lines")


def test_the_dirty_state_follows_edits_reset_and_apply(
    ui: EssentialsUi, world: World
) -> None:
    """Edits mark the page unsaved, Reset reverts them, Apply saves them."""
    editor = open_tab(ui)
    editor.add()
    ui.wait_config_state("Unsaved changes")
    expect(button(ui.page, "Reset").is_enabled(), "Reset is disabled with edits")
    expect(
        ui.page.locator("#ess-tab-settings .ess-tab-badge").count() == 1,
        "no badge on the Settings tab with edits",
    )
    button(ui.page, "Reset").click()
    ui.wait_config_state("In sync")
    ui.page.locator(f"{EDITOR} .ess-list-empty").first.wait_for()
    expect_equal(editor.count(), 0, "events after Reset")
    ui.page.locator("#ess-tab-settings .ess-tab-badge").wait_for(state="detached")

    editor.add()
    ui.wait_config_state("Unsaved changes")
    ui.apply()
    ui.wait_config_state("In sync")
    expect_equal(len(events_on_server(world)), 1, "auto commands on the server")


def test_the_sub_tab_and_the_commands_list_share_their_events(
    ui: EssentialsUi, world: World
) -> None:
    """The Commands view leaves Sim speed events out, and says how many it holds."""
    name = world.unique("uishare")
    editor = open_tab(ui)
    add_event(editor, name)
    steps = editor.nested(0)
    steps.add()
    steps.pick(0, "Action", "Nothing (delay / shell only)")

    auto = ui.list_editor(AUTO)
    expect_equal(auto.count(), 0, "auto commands in the Commands view")
    expect_in(
        "1 sim speed event",
        auto.editor.inner_text(),
        "the note about the hidden Sim speed events",
    )

    editor = open_tab(ui)
    expect_equal(editor.count(), 1, "Sim speed events")
    expect_equal(control(editor.row(0), "Name").input_value(), name, "name")
    editor.pick(0, "Trigger", "Timed (every interval)")
    ui.page.locator(f"{EDITOR} .ess-list-empty").first.wait_for()

    auto = ui.list_editor(AUTO)
    expect_equal(auto.count(), 1, "auto commands after the trigger changed")
    expect_equal(auto.value(0, "Name"), name, "name in the Commands view")
    expect_equal(auto.value(0, "Trigger"), "Timed", "trigger in the Commands view")
    ui.apply()
    expect_equal(len(listed(world, name, "Timed")), 1, "listauto lines")


def test_refused_ratios_show_a_warning_and_are_not_saved(
    ui: EssentialsUi, world: World
) -> None:
    """A ratio outside 0 to 1 is flagged; Apply is refused and the config stays."""
    editor = open_tab(ui)
    editor.add()
    row = editor.row(0)
    enter(control(row, RATIO), "1.5")
    wait_warnings(row, RATIO_MESSAGE)
    expect_equal(control(row, RATIO).input_value(), "1.5", "the refused value is kept")
    ui.allow_refusals()
    ui.dismiss_alerts()
    button(ui.page, "Apply changes").click()
    ui.wait_error(RATIO_MESSAGE)
    expect_equal(events_on_server(world), [], "auto commands after the refusal")

    enter(control(row, RATIO), "0.7")
    enter(control(row, RECOVERY), "2")
    wait_warnings(row, RECOVERY_MESSAGE)
    enter(control(row, RECOVERY), "0.7")
    wait_for(
        lambda: RATIO_MESSAGE not in warnings(row)
        and RECOVERY_MESSAGE not in warnings(row),
        "the ratio warnings to clear",
        WAIT_SECONDS,
    )
    ui.apply()
    entry = events_on_server(world)[0]
    expect_equal(as_float(member(entry, "TriggerRatio")), DEFAULT_RATIO, "ratio saved")
    expect_equal(as_float(member(entry, "HysteresisRatio")), DEFAULT_RATIO, "recovery")


def test_a_refused_cooldown_shows_a_message_and_is_not_saved(
    ui: EssentialsUi, world: World
) -> None:
    """A cooldown that is not a time is marked at the field and not applied."""
    editor = open_tab(ui)
    editor.add()
    row = editor.row(0)
    cooldown = control(row, COOLDOWN)
    for text in ("abc", "5", "00:00:60"):
        enter(cooldown, text)
        wait_field_errors(row, COOLDOWN_MESSAGE)
        expect_equal(cooldown.get_attribute("aria-invalid"), "true", "aria-invalid")
    ui.allow_refusals()
    ui.dismiss_alerts()
    button(ui.page, "Apply changes").click()
    ui.wait_error("is not a time")
    expect_equal(events_on_server(world), [], "auto commands after the refusal")

    enter(cooldown, COOLDOWN_TEXT)
    wait_for(lambda: not field_errors(row), "the messages to clear", WAIT_SECONDS)
    ui.apply()
    expect_equal(
        member(events_on_server(world)[0], "Interval"), COOLDOWN_TEXT, "interval"
    )


def test_a_zero_duration_and_a_day_cooldown_are_accepted(
    ui: EssentialsUi, world: World
) -> None:
    """0 seconds is a valid duration; D:HH:MM:SS is stored as read."""
    editor = open_tab(ui)
    editor.add()
    row = editor.row(0)
    enter(control(row, DURATION), "0")
    enter(control(row, COOLDOWN), "1:02:03:04")
    wait_for(lambda: not field_errors(row), "the messages to clear", WAIT_SECONDS)
    ui.apply()

    entry = events_on_server(world)[0]
    expect_equal(as_float(member(entry, "TriggerCount")), 0.0, "seconds")
    expect_equal(member(entry, "Interval"), "1:02:03:04", "interval")
    expect_equal(control(editor.row(0), DURATION).input_value(), "0")


def test_names_must_be_present_and_unique(ui: EssentialsUi) -> None:
    """An empty name and a name another auto command has are flagged."""
    editor = open_tab(ui)
    add_event(editor, "Lag one")
    second = add_event(editor, "Lag two")
    enter(control(second, "Name"), "LAG ONE")
    wait_warnings(second, NAME_TAKEN)
    first = editor.row(0)
    wait_warnings(first, NAME_TAKEN)
    second = editor.row(1)
    enter(control(second, "Name"), "")
    wait_warnings(second, NAME_REQUIRED)
    first = editor.row(0)
    wait_for(
        lambda: NAME_TAKEN not in warnings(first),
        "the warning on the first event to clear",
        WAIT_SECONDS,
    )


def test_the_keyboard_can_add_and_toggle(ui: EssentialsUi) -> None:
    """Enter on Add adds an event; Space toggles its hysteresis checkbox."""
    editor = open_tab(ui)
    ui.page.get_by_role("button", name="Add sim speed event").focus()
    ui.page.keyboard.press("Enter")
    editor.row(0).wait_for()
    expect_equal(editor.count(), 1, "events after Enter on Add")
    checkbox = control(editor.row(0), HYSTERESIS)
    checkbox.focus()
    ui.page.keyboard.press("Space")
    wait_for(checkbox.is_checked, "the hysteresis to turn on", WAIT_SECONDS)


def test_the_sub_tab_passes_axe_and_does_not_scroll_sideways_on_a_phone(
    ui: EssentialsUi,
) -> None:
    """Axe finds nothing on a full event or on a warning; 390 px shows no scroll."""
    editor = open_tab(ui)
    row = add_event(editor, "Lag warning")
    control(row, HYSTERESIS).set_checked(True)
    ui.check_axe("sim-speed-event")

    enter(control(row, RATIO), "2")
    wait_warnings(row, RATIO_MESSAGE)
    ui.check_axe("sim-speed-message")

    ui.resize(PHONE[1], PHONE[2])
    ui.shot("sim-speed-event", PHONE[0])
    overflow = ui.horizontal_overflow()
    expect(overflow <= 0, f"the view scrolls sideways by {overflow}px at {PHONE[0]}")
    wide = as_list(ui.page.evaluate(WIDE_ELEMENTS), "wide elements")
    expect_equal(wide, [], "elements wider than the phone window")
