# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The Essentials page boots, shows every tab, and passes axe on each of them.

Covered: the boot of the Blazor WebAssembly app and the server state it loads,
no console error and no failed request, the summary cards (and that they open
their tabs), the server menu, a refresh, and for every tab a screenshot at
1920x1080, 1366x768 and 390x844, the full axe report (all rule tags) saved as
JSON, and no horizontal scroll at the phone width.

The screenshots and axe reports are written to artifacts/e2e/ui.

Not covered: the Quasar dashboard around the page (axe is run on the page's own
root element only).
"""

from __future__ import annotations

from typing import TYPE_CHECKING

import pytest

from tests.e2e.quasar import as_dict, as_str
from tests.expect import expect, expect_equal, expect_in

from .page import PHONE, TABS, VIEWPORTS, sub_tab_id, tab_id

if TYPE_CHECKING:
    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

TEST_TITLE = "Essentials Test"
SERVER_NAME = "Essentials end-to-end"
WORLD_LOADED = "World loaded"
SUMMARY_CARDS = (
    ("Pending logs", "Discord", "Log buffer"),
    ("Central homes", "Homes", "Sync"),
    ("Settings", "Settings", ""),
)


def test_the_page_boots_and_shows_the_server(ui: EssentialsUi, world: World) -> None:
    """The app boots, shows the test identity and the state of the one server."""
    expect_equal(
        ui.page.locator("h1.ess-title").inner_text().strip(), TEST_TITLE, "title"
    )
    expect(ui.page.locator(".ess-test-badge").is_visible(), "no test build badge")
    ui.page.locator(".ess-pill", has_text=WORLD_LOADED).wait_for()
    status = as_dict(world.state().get("status"), "status")
    version = as_str(status.get("version"), "version")
    expect_in(f"v{version}", ui.page.locator(".ess-summary").inner_text(), "summary")
    for tab in TABS:
        expect(ui.page.locator(f"#{tab_id(tab)}").is_visible(), f"no {tab} tab")
    expect_equal(ui.page.locator(".ess-tab").count(), len(TABS), "number of tabs")
    ui.assert_no_problems()
    ui.check_axe("boot")


@pytest.mark.parametrize("tab", TABS)
def test_every_tab_has_screenshots_a_clean_axe_report_and_no_scroll(
    ui: EssentialsUi, tab: str
) -> None:
    """Each tab at three sizes: screenshot, axe, and no sideways scroll."""
    ui.select_tab(tab)
    ui.page.wait_for_timeout(500)
    lines: list[str] = []
    for name, width, height in VIEWPORTS:
        ui.resize(width, height)
        ui.shot(f"tab-{tab}", name)
        lines.extend(f"[{name}] {line}" for line in ui.axe(f"tab-{tab}", name))
        if (width, height) == PHONE[1:]:
            overflow = ui.horizontal_overflow()
            expect(
                overflow <= 0,
                f"the {tab} tab scrolls sideways by {overflow}px at {name}",
            )
    expect(not lines, f"axe found violations on the {tab} tab:\n" + "\n".join(lines))


@pytest.mark.parametrize(("card", "tab", "sub"), SUMMARY_CARDS)
def test_summary_cards_open_their_tabs(
    ui: EssentialsUi, card: str, tab: str, sub: str
) -> None:
    """Each clickable card of the summary row opens its tab and sub tab."""
    ui.select_tab("Overview")
    ui.page.locator(".ess-summary-card", has_text=card).first.click()
    ui.page.locator(f"#{tab_id(tab)}[aria-current=page]").wait_for()
    if sub:
        ui.page.locator(f"#{sub_tab_id(tab, sub)}[aria-current=page]").wait_for()


def test_the_server_menu_lists_the_server_and_closes_with_escape(
    ui: EssentialsUi, world: World
) -> None:
    """The server picker lists the server, passes axe and closes on Escape."""
    ui.page.locator(".ess-server-trigger").click()
    menu = ui.page.locator(".ess-server-menu")
    menu.wait_for(state="visible")
    expect_in(world.server_id, menu.inner_text(), "server menu")
    expect_equal(
        menu.locator(".ess-server-option.is-active").count(), 1, "active servers"
    )
    ui.check_axe("server-menu")
    ui.page.keyboard.press("Escape")
    menu.wait_for(state="detached")


def test_find_servers_and_refresh_reload_the_state(ui: EssentialsUi) -> None:
    """Find servers and Refresh server keep the server selected and show no error."""
    ui.header_button("Find servers").click()
    ui.page.locator("nav.ess-tabs").wait_for(state="visible")
    ui.idle()
    expect_equal(ui.error_text(), "", "error after Find servers")
    ui.header_button("Refresh server").click()
    ui.idle()
    expect_equal(ui.error_text(), "", "error after Refresh server")
    ui.page.locator(".ess-pill", has_text=WORLD_LOADED).wait_for()
    expect_in(SERVER_NAME, ui.page.locator(".ess-footer").inner_text(), "footer")
