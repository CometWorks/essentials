# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Block and cleanup presets on the Presets tab (Blocks and Cleanup).

Covered: adding a block preset with an action and an item (selector and value),
editing the item, adding a cleanup preset, Apply, the config the server then
holds and the server's own list of presets (``!ess admin presets``), removing a
preset, cloning block and cleanup presets (the copy's name, its items and
targets, the keyboard focus, Apply, the server's list), and axe on the editors.

Not covered: running a preset (``!ess admin runpreset``): its steps run through
the server's step queue, which the tests of the commands suite cover.
"""

from __future__ import annotations

from typing import TYPE_CHECKING

import pytest

from tests.e2e.quasar import as_dict, as_list
from tests.expect import expect, expect_equal, expect_in

from .page import button
from .support import config_list, member

if TYPE_CHECKING:
    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

BLOCKS = "BlockPresets"
CLEANUPS = "CleanupPresets"
OFF = ("Off", 1)
GENERAL = ("General", 2)
TYPE = ("Type", 0)
ITEMS_POSITION = 1
TARGETS_POSITION = 0
COPY = " copy"
NO_PRESETS = "Presets: 0 block, 0 cleanup"


def preset_lines(world: World, name: str) -> list[str]:
    """Return the lines of ``!ess admin presets`` that name a preset."""
    return [line for line in world.ess("!ess admin presets") if f"- {name} " in line]


def exact_preset_lines(world: World, name: str) -> list[str]:
    """Return the lines of ``!ess admin presets`` for exactly this preset name."""
    prefix = f"- {name} ["
    return [line for line in world.ess("!ess admin presets") if line.startswith(prefix)]


def test_a_block_preset_is_added_edited_and_removed(
    ui: EssentialsUi, world: World
) -> None:
    """A block preset made in the editor reaches the server; edit and remove follow."""
    name = world.unique("uiblock")
    expect_equal(
        world.ess_text("!ess admin presets").splitlines()[0], NO_PRESETS, "presets"
    )
    editor = ui.list_editor(BLOCKS)
    editor.add()
    editor.fill(0, "Name", name)
    editor.pick(0, "Action", "Turn off")
    items = editor.nested(0, ITEMS_POSITION)
    items.add()
    items.pick(0, "Selector", "General category")
    items.fill(0, "Value", "Power")
    items.fill(0, "Delay", "00:00:00")
    ui.wait_config_state("Unsaved changes")
    ui.shot("block-preset-edited")
    ui.check_axe("block-preset-editor")
    ui.apply()

    saved = config_list(world, BLOCKS)
    expect_equal(len(saved), 1, "block presets on the server")
    expect_equal(member(saved[0], "Name"), name, "name")
    expect_in(member(saved[0], "Action"), OFF, "action")
    rows = [as_dict(row, "item") for row in as_list(member(saved[0], "Items"), "Items")]
    expect_equal(len(rows), 1, "items")
    expect_in(member(rows[0], "Selector"), GENERAL, "selector")
    expect_equal(member(rows[0], "Value"), "Power", "value")
    lines = preset_lines(world, name)
    expect_equal(len(lines), 1, "the server's list of presets names it once")
    expect_in("block", lines[0], "preset line")

    items.pick(0, "Selector", "Type")
    items.fill(0, "Value", "Reactor")
    ui.apply()
    edited = as_list(member(config_list(world, BLOCKS)[0], "Items"), "Items")
    expect_in(
        member(as_dict(edited[0], "item"), "Selector"), TYPE, "selector after edit"
    )
    expect_equal(
        member(as_dict(edited[0], "item"), "Value"), "Reactor", "value after edit"
    )

    editor.remove(0)
    expect_equal(editor.count(), 0, "presets after Remove")
    ui.apply()
    expect_equal(config_list(world, BLOCKS), [], "block presets on the server")
    expect_equal(
        world.ess_text("!ess admin presets").splitlines()[0], NO_PRESETS, "presets"
    )


def test_a_cleanup_preset_is_added_and_applied(ui: EssentialsUi, world: World) -> None:
    """A cleanup preset made in the editor reaches the server and is listed by it."""
    name = world.unique("uiclean")
    editor = ui.list_editor(CLEANUPS)
    editor.add()
    editor.fill(0, "Name", name)
    editor.pick(0, "Action", "Delete floating objects")
    editor.check(0, "ApplyToAll", on=True)
    ui.check_axe("cleanup-preset-editor")
    ui.apply()

    saved = config_list(world, CLEANUPS)
    expect_equal(len(saved), 1, "cleanup presets on the server")
    expect_equal(member(saved[0], "Name"), name, "name")
    expect(member(saved[0], "ApplyToAll") is True, "ApplyToAll was not stored")
    lines = preset_lines(world, name)
    expect_equal(len(lines), 1, "the server's list of presets names it once")
    expect_in("cleanup", lines[0], "preset line")


def test_a_block_preset_is_cloned_with_its_items(
    ui: EssentialsUi, world: World
) -> None:
    """Clone copies a block preset below the original, with a unique name and items."""
    name = world.unique("uiclone")
    editor = ui.list_editor(BLOCKS)
    expect_equal(
        editor.editor.locator(".ess-list-clone").count(), 0, "Clone buttons of no entry"
    )
    editor.add()
    editor.fill(0, "Name", name)
    editor.pick(0, "Action", "Turn off")
    items = editor.nested(0, ITEMS_POSITION)
    items.add()
    items.pick(0, "Selector", "General category")
    items.fill(0, "Value", "Power")
    items.fill(0, "Delay", "00:00:00")
    ui.apply()
    ui.wait_config_state("In sync")
    expect(editor.clone_button(0).is_enabled(), "Clone is disabled for an entry")
    expect_equal(
        editor.clone_button(0).inner_text().strip(), "Clone", "text of the Clone button"
    )
    expect_equal(
        button(ui.page, f"Clone {name}").count(), 1, "buttons named after the entry"
    )

    editor.clone(0)
    expect_equal(editor.count(), 2, "presets after Clone")
    editor.wait_focus(1)
    ui.wait_config_state("Unsaved changes")
    expect_equal(editor.value(0, "Name"), name, "name of the original")
    expect_equal(editor.value(1, "Name"), name + COPY, "name of the copy")
    expect_equal(
        editor.value(1, "Action"), editor.value(0, "Action"), "action of the copy"
    )
    copied = editor.nested(1, ITEMS_POSITION)
    expect_equal(copied.count(), 1, "items of the copy")
    expect_equal(copied.value(0, "Value"), "Power", "item value of the copy")
    copied.pick(0, "Selector", "Type")
    copied.fill(0, "Value", "Reactor")
    items = editor.nested(0, ITEMS_POSITION)
    expect_equal(
        items.value(0, "Value"), "Power", "the original item after the copy was edited"
    )

    items.clone(0)
    expect_equal(items.count(), 2, "items after Clone")
    items.wait_focus(1)
    expect_equal(items.value(1, "Value"), "Power", "value of the cloned item")
    ui.check_axe("block-preset-cloned")

    editor.clone(0)
    editor.clone(0)
    names = [editor.value(index, "Name") for index in range(editor.count())]
    expect_equal(
        names,
        [name, f"{name} copy 3", f"{name} copy 2", f"{name} copy"],
        "names after three Clones",
    )
    ui.apply()

    saved = config_list(world, BLOCKS)
    expect_equal([member(entry, "Name") for entry in saved], names, "presets saved")
    original_items = as_list(member(saved[0], "Items"), "Items")
    expect_equal(len(original_items), 2, "items of the original on the server")
    first_copy = [
        as_dict(row, "item") for row in as_list(member(saved[3], "Items"), "Items")
    ]
    expect_equal(len(first_copy), 1, "items of the first copy on the server")
    expect_equal(member(first_copy[0], "Value"), "Reactor", "value of the first copy")
    for suffix in ("", COPY, " copy 2", " copy 3"):
        lines = exact_preset_lines(world, name + suffix)
        expect_equal(len(lines), 1, f"the server's list of presets names {suffix!r}")
        expect_in("block", lines[0], "preset line")


def test_a_cleanup_preset_is_cloned_with_its_targets(
    ui: EssentialsUi, world: World
) -> None:
    """Clone copies a cleanup preset with its targets; the copy is independent."""
    name = world.unique("uiclonecl")
    editor = ui.list_editor(CLEANUPS)
    editor.add()
    editor.fill(0, "Name", name)
    targets = editor.nested(0, TARGETS_POSITION)
    targets.add()
    targets.pick(0, "Condition", "Blocks less than")
    targets.fill(0, "Parameter", "5")

    editor.clone(0)
    expect_equal(editor.count(), 2, "presets after Clone")
    editor.wait_focus(1)
    ui.wait_config_state("Unsaved changes")
    expect_equal(editor.value(1, "Name"), name + COPY, "name of the copy")
    copied = editor.nested(1, TARGETS_POSITION)
    expect_equal(copied.count(), 1, "targets of the copy")
    expect_equal(copied.value(0, "Condition"), "blockslessthan", "condition of the copy")
    expect_equal(copied.value(0, "Parameter"), "5", "target parameter of the copy")
    copied.fill(0, "Parameter", "9")
    targets = editor.nested(0, TARGETS_POSITION)
    expect_equal(
        targets.value(0, "Parameter"), "5", "the original target after the copy changed"
    )
    ui.check_axe("cleanup-preset-cloned")

    # The preset keeps its target: a cleanup preset needs one, or Apply To All.
    ui.apply()
    saved = config_list(world, CLEANUPS)
    expect_equal(
        [member(entry, "Name") for entry in saved], [name, name + COPY], "presets saved"
    )
    for preset_name in (name, name + COPY):
        lines = exact_preset_lines(world, preset_name)
        expect_equal(len(lines), 1, f"the server's list of presets names {preset_name}")
        expect_in("cleanup", lines[0], "preset line")


def test_clone_works_from_the_keyboard_and_moves_the_focus(
    ui: EssentialsUi, world: World
) -> None:
    """Enter on Clone clones; the focus lands on the copy and Tab reaches its Clone."""
    name = world.unique("uikey")
    editor = ui.list_editor(BLOCKS)
    editor.add()
    editor.fill(0, "Name", name)
    editor.clone_button(0).focus()
    ui.page.keyboard.press("Enter")
    expect_equal(editor.count(), 2, "presets after Enter on Clone")
    editor.wait_focus(1)
    expect_equal(
        editor.clone_button(1).get_attribute("aria-label"),
        f"Clone {name}{COPY}",
        "accessible name of the copy's Clone button",
    )
    ui.page.keyboard.press("Tab")
    active = editor.row(1).evaluate(
        "row => document.activeElement ? document.activeElement.outerHTML.slice(0, 200) : 'none'"
    )
    expect(
        bool(editor.row(1).evaluate("row => row.contains(document.activeElement)")),
        f"Tab left the copy: {active}",
    )
