# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Keyboard use of the page: Tab order, visible focus, dialogs, menus.

Covered: the order in which Tab visits the header buttons, the tabs, the search
box and the summary cards; that every one of them shows a focus indicator when
reached by the keyboard; opening a tab with Enter and with Space; the server menu
with the keyboard; the confirm dialog (the confirm button has the focus, Tab and
Shift+Tab stay inside the dialog, Escape closes it and returns the focus to the
button that opened it); and axe on the dialog.

Not covered: the focus order inside the long config editor (axe checks its
controls' names and roles; the order follows the document).
"""

from __future__ import annotations

from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in

from .page import TABS, tab_id

if TYPE_CHECKING:
    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

SUMMARY_CARDS = 3
FIRST_STOPS = (
    ("ess-btn", "ess-btn", "ess-server-trigger")
    + ("ess-tab",) * len(TABS)
    + ("ess-input", "ess-btn")
    + ("ess-summary-card",) * SUMMARY_CARDS
)
# Text of the element that has the keyboard focus, its first class, whether it
# is inside the confirm dialog, and whether it shows a focus ring.
FOCUS_DESCRIPTION = """
() => {
    const element = document.activeElement;
    const style = window.getComputedStyle(element);
    const ring = (style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) > 0)
        || style.boxShadow !== 'none';
    return {
        first: (element.className || '').toString().split(' ')[0],
        text: (element.innerText || element.getAttribute('aria-label') || '').trim(),
        inDialog: !!element.closest('.ess-modal'),
        focusVisible: element.matches(':focus-visible'),
        ring: ring,
    };
}
"""
TAB_ENTER_TARGET = "Homes"
TAB_SPACE_TARGET = "Discord"
DIALOG_TAB_PRESSES = 6
EDITED_COOLDOWN = 77


def focus_state(ui: EssentialsUi) -> dict[str, object]:
    """Describe the element that has the focus."""
    description = ui.page.evaluate(FOCUS_DESCRIPTION)
    expect(
        isinstance(description, dict), f"unexpected focus description {description!r}"
    )
    return {str(key): value for key, value in description.items()}


def test_tab_visits_the_header_the_summary_and_the_tabs_in_order(
    ui: EssentialsUi,
) -> None:
    """From Refresh server, Tab visits the header, the cards and the tabs."""
    ui.header_button("Refresh server").focus()
    stops = [focus_state(ui)]
    for _ in range(len(FIRST_STOPS) - 1):
        ui.page.keyboard.press("Tab")
        stops.append(focus_state(ui))
    expect_equal(
        [stop["first"] for stop in stops], list(FIRST_STOPS), "classes of the stops"
    )
    without_ring = [
        f"{stop['first']} {stop['text']!r}"
        for stop in stops
        if not (stop["focusVisible"] and stop["ring"])
    ]
    expect(
        not without_ring, "no visible focus indicator on: " + ", ".join(without_ring)
    )


def test_a_tab_opens_with_enter_and_with_space(ui: EssentialsUi) -> None:
    """The tab buttons are real buttons: Enter and Space select them."""
    ui.page.locator(f"#{tab_id(TAB_ENTER_TARGET)}").focus()
    ui.page.keyboard.press("Enter")
    ui.page.locator(f"#{tab_id(TAB_ENTER_TARGET)}[aria-current=page]").wait_for()
    ui.page.locator(f"#{tab_id(TAB_SPACE_TARGET)}").focus()
    ui.page.keyboard.press("Space")
    ui.page.locator(f"#{tab_id(TAB_SPACE_TARGET)}[aria-current=page]").wait_for()


def test_the_server_menu_opens_with_the_keyboard_and_closes_with_escape(
    ui: EssentialsUi,
) -> None:
    """Enter on the server picker opens its menu, Escape closes it."""
    ui.page.locator(".ess-server-trigger").focus()
    ui.page.keyboard.press("Enter")
    menu = ui.page.locator(".ess-server-menu")
    menu.wait_for(state="visible")
    ui.page.keyboard.press("Escape")
    menu.wait_for(state="detached")


def test_the_confirm_dialog_holds_the_focus_and_gives_it_back(
    ui: EssentialsUi,
) -> None:
    """The dialog focuses its button, traps Tab, closes on Escape, gives focus back."""
    ui.set_number("HomeCooldownSeconds", EDITED_COOLDOWN)
    ui.wait_config_state("Unsaved changes")
    opener = ui.header_button("Refresh server")
    opener.focus()
    ui.page.keyboard.press("Enter")
    ui.wait_dialog("Discard unsaved changes?")
    ui.page.wait_for_timeout(500)
    first = focus_state(ui)
    expect(first["inDialog"] is True, f"the focus is not in the dialog: {first}")
    expect_in("Discard and reload", str(first["text"]), "focused button")
    ui.check_axe("keyboard-dialog")

    for key in ("Tab", "Shift+Tab"):
        for _ in range(DIALOG_TAB_PRESSES):
            ui.page.keyboard.press(key)
            state = focus_state(ui)
            expect(state["inDialog"] is True, f"{key} left the dialog: {state}")

    ui.page.keyboard.press("Escape")
    ui.dialog.wait_for(state="detached")
    ui.page.wait_for_timeout(300)
    restored = focus_state(ui)
    expect_in(
        "Refresh server",
        str(restored["text"]),
        "the button that has the focus after Escape",
    )
    expect_equal(ui.number_of("HomeCooldownSeconds"), str(EDITED_COOLDOWN), "edit kept")
