# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""A thin wrapper around a Playwright page that shows the Essentials page of Quasar.

Everything the browser tests need to do on the page lives here: opening it and
waiting for the Blazor WebAssembly app, the tabs, the alerts, the confirm
dialog, the config editor's controls (single settings and the list editors),
screenshots, axe and the checks of the browser's console. The selectors are the
class names, ids and roles of QuasarPlugin/Essentials.Quasar.Browser (the
razor files of ``Pages`` and ``Components``) and are listed in one place so a
change of the page has one place to follow.

The page is driven only as a web page, headless, inside the runner container.
Nothing here touches a desktop, starts a game client or acts as a player.
"""

from __future__ import annotations

import json
import os
import re
import time
from pathlib import Path
from typing import TYPE_CHECKING

from tests.e2e.harness import WaitTimeoutError, wait_for
from tests.e2e.quasar import HOST, PORT, as_dict, as_list, as_str
from tests.expect import expect

if TYPE_CHECKING:
    from playwright.sync_api import ConsoleMessage, Locator, Page, Request, Response

BASE_URL = f"http://{HOST}:{PORT}"
ROUTE = "/essentials-test"
ROOT = ".ess-app"
UI_DIR = Path(os.environ.get("E2E_ARTIFACTS", "/artifacts")) / "e2e" / "ui"
AXE_PATH = Path(os.environ.get("E2E_AXE_PATH", "/opt/axe/axe.min.js"))

MS = 1000
BOOT_TIMEOUT_MS = float(os.environ.get("E2E_UI_BOOT_TIMEOUT", "180")) * MS
OP_TIMEOUT_MS = float(os.environ.get("E2E_UI_OPERATION_TIMEOUT", "90")) * MS
ACTION_TIMEOUT_MS = 30 * MS
POLL_MS = 200
SETTLE_MS = 300
HTTP_BAD_REQUEST = 400
MAX_DISMISS = 8
FOCUS_SECONDS = 10.0
FOCUS_POLL_SECONDS = 0.1

# (name, width, height). The last one is a phone.
VIEWPORTS: tuple[tuple[str, int, int], ...] = (
    ("1920x1080", 1920, 1080),
    ("1366x768", 1366, 768),
    ("390x844", 390, 844),
)
DESKTOP = VIEWPORTS[0]
PHONE = VIEWPORTS[-1]
TABS = (
    "Overview",
    "Auto Commands",
    "Info Commands",
    "Presets",
    "Settings",
    "Homes",
    "Discord",
    "Tools",
    "Help",
)
AXE_TAGS = ("wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice")

# Browser requests that may fail without it being a fault of the page.
# Fragments of the problems that an operation refused by the server leaves behind.
REFUSED_STATUS = ("HTTP 4", "HTTP 5", "status of 4", "status of 5")
IGNORED_URL = re.compile(r"/favicon\.ico($|\?)")
# Dialogs of Quasar's own dashboard (not the page's confirm dialog) that a first
# visit may show, and the buttons that close them without changing anything.
FOREIGN_DIALOG = "[role=dialog]:not(.ess-modal)"
FOREIGN_DISMISS = re.compile(
    r"^\s*(close|cancel|dismiss|skip|not now|later|got it)\s*$", re.IGNORECASE
)

AXE_INJECTED = "typeof window.axe !== 'undefined'"
AXE_RUN = """
async ([selector, options]) => {
    const root = document.querySelector(selector);
    if (!root) {
        throw new Error('no element matches ' + selector);
    }
    return JSON.parse(JSON.stringify(await window.axe.run(root, options)));
}
"""


def slug(text: str) -> str:
    """Return ``text`` as a file name part: letters, digits, dots, dashes."""
    return re.sub(r"[^A-Za-z0-9._-]+", "-", text).strip("-")


def label_pattern(name: str) -> re.Pattern[str]:
    """Return a pattern for the label of a list field from its member name.

    ``ChannelId`` matches ``Channel Id``, ``Channel ID`` and ``ChannelId``. A
    trailing unit in parentheses, as in ``Duration (HH:MM:SS)``, is allowed.
    """
    words = (
        name.split()
        if " " in name.strip()
        else re.findall(r"[A-Z][a-z0-9]*|[0-9]+", name) or [name]
    )
    return re.compile(
        r"^\s*"
        + r"\s*".join(re.escape(word) for word in words)
        + r"(?:\s*\([^)]*\))?\s*$",
        re.IGNORECASE,
    )


def tab_id(name: str) -> str:
    """Return the id of a tab button: ``Auto Commands`` is ``ess-tab-auto-commands``."""
    return "ess-tab-" + name.lower().replace(" ", "-")


def sub_tab_id(tab: str, sub: str) -> str:
    """Return the id of a sub tab button: ``Auto Commands``/``Sim speed`` is
    ``ess-sub-auto-commands-sim-speed``."""
    return (
        "ess-sub-"
        + tab.lower().replace(" ", "-")
        + "-"
        + sub.lower().replace(" ", "-")
    )


def button(scope: Locator | Page, text: str) -> Locator:
    """Return the button of ``scope`` whose whole accessible name is ``text``."""
    return scope.get_by_role(
        "button", name=re.compile(rf"^\s*{re.escape(text)}\s*$", re.IGNORECASE)
    )


class ListEditor:
    """One structured list editor of the config page (``StructuredListEditor``).

    A list of named entries (auto commands, presets, info commands, Discord
    handlers) is a master-detail editor: the entries are on the left and the
    selected entry's form on the right. A list of small entries (steps, targets,
    conditions, permission rules) is a table. ``row`` always returns the element
    that holds the fields of an entry, so the tests read and write it the same
    way in both shapes.
    """

    def __init__(self, editor: Locator) -> None:
        """Wrap the ``.ess-list-editor`` element of a list."""
        self.editor = editor

    @property
    def _split(self) -> bool:
        """Whether this editor is the master-detail shape."""
        return self.editor.locator(":scope > .ess-split").count() > 0

    def _entries(self) -> Locator:
        """Return the entries: the buttons on the left, or the table rows."""
        if self._split:
            return self.editor.locator(
                ":scope > .ess-split > .ess-split-list"
                " > .ess-split-items > .ess-split-row"
            )
        return self.editor.locator(
            ":scope > .ess-list-table > .ess-list-table-row,"
            " :scope > .ess-list-primitive"
        )

    def add(self) -> None:
        """Click the Add button of this list (not of a list nested in an entry)."""
        if self._split:
            self.editor.locator(
                ":scope > .ess-split > .ess-split-list > .ess-split-toolbar button"
            ).first.click()
        else:
            self.editor.locator(
                ":scope > .ess-list-table-toolbar button,"
                " :scope > .ess-list-actions button"
            ).first.click()

    def rows(self) -> Locator:
        """Return the entries of this list: master-detail entries, or table rows."""
        return self._entries()

    def count(self) -> int:
        """Return how many entries the list shows."""
        return int(self._entries().count())

    def row(self, index: int) -> Locator:
        """Return the element holding the fields of one entry.

        In a master-detail list the entry is selected first, so its form exists.
        """
        entry = self._entries().nth(index)
        if not self._split:
            return entry
        item = entry.locator("button.ess-split-item")
        if "is-selected" not in (item.get_attribute("class") or ""):
            item.click()
        return self.editor.locator(
            ":scope > .ess-split > .ess-split-detail > .ess-list-item"
        ).first

    def nested(self, index: int, position: int = 0) -> ListEditor:
        """Return a list nested in an entry (the steps of a command), counted from 0."""
        holder = self.row(index)
        if self._split:
            return ListEditor(holder.locator(".ess-list-editor-nested").nth(position))
        return ListEditor(
            holder.locator(
                ".ess-list-table-more .ess-list-editor-nested,"
                " .ess-list-fields .ess-list-editor-nested"
            ).nth(position)
        )

    def remove(self, index: int) -> None:
        """Remove one entry with its trash button."""
        holder = self.row(index)
        if self._split:
            holder.locator(
                ":scope > .ess-list-item-head .ess-list-row-actions"
                " > button[aria-label='Remove entry']"
            ).first.click()
        else:
            holder.locator(
                ":scope > .ess-list-row-actions > button[aria-label='Remove entry']"
            ).first.click()

    def clone_button(self, index: int) -> Locator:
        """Return the Clone button of one entry (not of a list nested in it)."""
        holder = self.row(index)
        if self._split:
            return holder.locator(
                ":scope > .ess-list-item-head .ess-list-row-actions > .ess-list-clone"
            )
        return holder.locator(":scope > .ess-list-row-actions > .ess-list-clone")

    def clone(self, index: int) -> None:
        """Click the Clone button of one entry."""
        self.clone_button(index).click()

    def focused_row(self, index: int) -> bool:
        """Return whether the keyboard focus is inside one entry."""
        return bool(
            self.row(index).evaluate(
                "row => row === document.activeElement"
                " || row.contains(document.activeElement)"
            )
        )

    def wait_focus(self, index: int) -> None:
        """Wait until the keyboard focus is on one entry (Clone puts it on the copy)."""
        try:
            wait_for(
                lambda: self.focused_row(index),
                f"the keyboard focus on entry {index}",
                FOCUS_SECONDS,
                FOCUS_POLL_SECONDS,
            )
        except WaitTimeoutError as error:
            active = self.row(index).evaluate(
                "() => document.activeElement"
                " ? document.activeElement.outerHTML.slice(0, 200)"
                " : 'none'"
            )
            raise WaitTimeoutError(f"{error}; active element: {active}") from error

    def value(self, index: int, name: str) -> str:
        """Return what a text, number or dropdown member of an entry holds."""
        return str(self.field(index, name).input_value())

    def field(self, index: int, name: str) -> Locator:
        """Return the control of a member in an entry, found by its label."""
        return self.row(index).get_by_label(label_pattern(name))

    def fill(self, index: int, name: str, value: str) -> None:
        """Type into a text or number control of an entry and leave it."""
        control = self.field(index, name)
        control.fill(value)
        control.press("Tab")

    def put(self, index: int, name: str, value: str) -> None:
        """Set a member: a dropdown takes a value or caption, text is typed."""
        control = self.field(index, name)
        if control.evaluate("element => element.tagName") == "SELECT":
            control.select_option(value)
        else:
            control.fill(value)
            control.press("Tab")

    def pick(self, index: int, name: str, caption: str) -> None:
        """Choose an option of a dropdown of an entry by its caption."""
        self.field(index, name).select_option(label=caption)

    def check(self, index: int, name: str, *, on: bool) -> None:
        """Set a checkbox of an entry."""
        self.field(index, name).set_checked(on)

    def warning(self, index: int) -> str:
        """Return the warnings an entry shows, joined into one text."""
        holder = self.row(index)
        selector = (
            ":scope > .ess-list-warnings li"
            if self._split
            else ":scope > .ess-list-warnings li, .ess-list-table-warn li"
        )
        return " ".join(holder.locator(selector).all_inner_texts())


class EssentialsUi:
    """The Essentials page in one browser page, with what the tests do on it."""

    def __init__(self, page: Page, name: str) -> None:
        """Listen to the page's console and network; ``name`` names the files."""
        self.page = page
        self.name = slug(name)
        self.problems: list[str] = []
        self.allowed: list[str] = []
        UI_DIR.mkdir(parents=True, exist_ok=True)
        page.set_default_timeout(ACTION_TIMEOUT_MS)
        page.on("console", self._on_console)
        page.on("pageerror", self._on_page_error)
        page.on("requestfailed", self._on_request_failed)
        page.on("response", self._on_response)

    # what the browser reports --------------------------------------------

    def _on_console(self, message: ConsoleMessage) -> None:
        """Record a console error."""
        if message.type == "error" and not IGNORED_URL.search(
            message.location.get("url", "")
        ):
            self.problems.append(f"console error: {message.text}")

    def _on_page_error(self, error: object) -> None:
        """Record an uncaught exception of the page."""
        self.problems.append(f"uncaught page error: {error}")

    def _on_request_failed(self, request: Request) -> None:
        """Record a request that failed, except one that the browser cancelled."""
        failure = request.failure or ""
        if "ERR_ABORTED" in failure or IGNORED_URL.search(request.url):
            return
        self.problems.append(
            f"request failed: {request.method} {request.url}: {failure}"
        )

    def _on_response(self, response: Response) -> None:
        """Record an answer of Quasar with an error status."""
        if (
            response.status >= HTTP_BAD_REQUEST
            and response.url.startswith(BASE_URL)
            and not IGNORED_URL.search(response.url)
        ):
            self.problems.append(
                f"HTTP {response.status}: {response.request.method} {response.url}"
            )

    def allow_refusals(self) -> None:
        """Accept the error answers and console lines of operations the server refuses.

        For a test that provokes a refusal on purpose (an invalid value, an unknown
        player, a file that does not exist).
        """
        self.allowed.extend(REFUSED_STATUS)

    def unexpected_problems(self) -> list[str]:
        """Return the problems seen so far that the test did not allow."""
        return [
            problem
            for problem in self.problems
            if not any(fragment in problem for fragment in self.allowed)
        ]

    def assert_no_problems(self) -> None:
        """Fail with every console error, failed request and error answer so far."""
        found = self.unexpected_problems()
        expect(not found, "the browser reported problems:\n" + "\n".join(found))

    # opening ---------------------------------------------------------------

    def open(self) -> None:
        """Open the page and wait for the app to boot and the server state to arrive."""
        self.page.goto(ROUTE, wait_until="domcontentloaded")
        self.dismiss_foreign_dialogs()
        self.page.locator(ROOT).wait_for(state="visible", timeout=BOOT_TIMEOUT_MS)
        self.page.locator("nav.ess-tabs").wait_for(
            state="visible", timeout=BOOT_TIMEOUT_MS
        )

    def dismiss_foreign_dialogs(self) -> None:
        """Close dashboard dialogs of Quasar that a first visit may show."""
        for _ in range(MAX_DISMISS):
            dialog = self.page.locator(FOREIGN_DIALOG).first
            if not dialog.is_visible():
                return
            closers = dialog.get_by_role("button", name=FOREIGN_DISMISS)
            if closers.count() == 0:
                return
            closers.first.click()
            self.page.wait_for_timeout(SETTLE_MS)

    def idle(self) -> None:
        """Wait until the page is not working on an operation."""
        self.page.locator("[role=progressbar][aria-label=Working]").wait_for(
            state="detached", timeout=OP_TIMEOUT_MS
        )

    def resize(self, width: int, height: int) -> None:
        """Change the size of the browser window."""
        self.page.set_viewport_size({"width": width, "height": height})
        self.page.wait_for_timeout(SETTLE_MS)

    # tabs and header ------------------------------------------------------

    def select_tab(self, name: str, sub: str | None = None) -> None:
        """Click a tab, and one of its sub tabs when ``sub`` is given."""
        self.page.locator(f"#{tab_id(name)}").click()
        self.page.locator(f"#{tab_id(name)}[aria-current=page]").wait_for()
        if sub is not None:
            self.select_sub(name, sub)

    def select_sub(self, tab: str, sub: str) -> None:
        """Click a sub tab of the current tab and wait until it is the current one."""
        self.page.locator(f"#{sub_tab_id(tab, sub)}").click()
        self.page.locator(f"#{sub_tab_id(tab, sub)}[aria-current=page]").wait_for()

    def select_group(self, group: str) -> None:
        """Open a group of the Settings rail (a schema tab id, or ``profiles``)."""
        self.select_tab("Settings")
        link = self.page.locator(f"#ess-group-{group}")
        link.click()
        self.page.locator(f"#ess-group-{group}[aria-current=page]").wait_for()

    def open_profiles(self) -> None:
        """Open the Profiles group of the Settings rail."""
        self.select_group("profiles")

    @property
    def panel(self) -> Locator:
        """The panel of the current tab."""
        return self.page.locator(".ess-tab-panel")

    def header_button(self, text: str) -> Locator:
        """Return a button of the hero header."""
        return button(self.page.locator(".ess-hero"), text)

    # alerts ----------------------------------------------------------------

    def notice_text(self) -> str:
        """Return the text of the success alert, or an empty text."""
        alert = self.page.locator(".ess-alert-success .ess-alert-copy span")
        return str(alert.first.inner_text()) if alert.count() else ""

    def error_text(self) -> str:
        """Return the text of the error alert, or an empty text."""
        alert = self.page.locator(".ess-alert-error .ess-alert-copy span")
        return str(alert.first.inner_text()) if alert.count() else ""

    def dismiss_alerts(self) -> None:
        """Close every alert, so the next one answers the next action."""
        buttons = self.page.locator(".ess-alert .ess-icon-btn")
        for _ in range(MAX_DISMISS):
            if buttons.count() == 0:
                return
            buttons.first.click()
            self.page.wait_for_timeout(POLL_MS)

    def wait_notice(
        self, fragment: str, *alternatives: str, allow_error: bool = False
    ) -> str:
        """Wait for a success alert containing ``fragment`` (or an alternative).

        An error alert fails the test, unless ``allow_error`` is set for a page
        that shows a persistent report and a notice at the same time.
        """
        wanted = (fragment, *alternatives)
        deadline = time.monotonic() + OP_TIMEOUT_MS / MS
        while time.monotonic() < deadline:
            error = self.error_text()
            expect(
                allow_error or not error,
                f"the page showed an error while waiting for {wanted}: {error}",
            )
            notice = self.notice_text()
            if any(text in notice for text in wanted):
                return notice
            self.page.wait_for_timeout(POLL_MS)
        message = (
            f"no notice containing {wanted}; the page shows {self.notice_text()!r}"
        )
        raise AssertionError(message)

    def wait_error(self, fragment: str) -> str:
        """Wait for an error alert containing ``fragment``."""
        deadline = time.monotonic() + OP_TIMEOUT_MS / MS
        while time.monotonic() < deadline:
            error = self.error_text()
            if fragment in error:
                return error
            self.page.wait_for_timeout(POLL_MS)
        message = (
            f"no error containing {fragment!r}; the page shows {self.error_text()!r}"
        )
        raise AssertionError(message)

    # the confirm dialog ---------------------------------------------------

    @property
    def dialog(self) -> Locator:
        """The page's confirm dialog."""
        return self.page.locator(".ess-modal")

    def wait_dialog(self, title: str) -> None:
        """Wait until the confirm dialog with this title is open and settled."""
        self.dialog.filter(has=self.page.get_by_role("heading", name=title)).wait_for(
            state="visible"
        )
        self.idle()

    def confirm_dialog(self, label: str) -> None:
        """Click the confirm button of the dialog and wait until it closes."""
        button(self.dialog, label).click()
        self.dialog.wait_for(state="detached")

    def cancel_dialog(self) -> None:
        """Click Cancel in the dialog and wait until it closes."""
        button(self.dialog, "Cancel").click()
        self.dialog.wait_for(state="detached")

    # config editor controls ----------------------------------------------

    def reveal(self, option: str) -> None:
        """Open the view that holds a config option, using the global search.

        The page keeps the Settings rail and the list tabs, so an option is only
        on screen once its view is open. The search box is always in the top bar
        and opens the best hit; the hits are tried in order in case a tool ranks
        above the setting.
        """
        target = self.page.locator(f"#ess-opt-{option}")
        if target.count():
            return
        search = self.page.locator("#ess-global-search")
        if search.count() == 0:
            self.select_tab("Settings")
        hits = self.page.locator(".ess-search-hit")
        for _ in range(4):
            search.fill(option)
            hits.first.wait_for()
            for index in range(min(int(hits.count()), 4)):
                hits.nth(index).click()
                self.page.wait_for_timeout(SETTLE_MS)
                if target.count():
                    return
                search.fill(option)
                hits.first.wait_for()
        target.wait_for(state="attached")

    def setting(self, option: str) -> Locator:
        """Return the block of one config option, opening its view when needed."""
        self.reveal(option)
        return self.page.locator(".ess-setting").filter(
            has=self.page.locator(f"#ess-opt-{option}")
        )

    def set_number(self, option: str, value: float) -> None:
        """Type a number into a number setting and leave the field."""
        box = self.setting(option).locator("input[type=number]")
        box.fill(str(value))
        box.press("Tab")

    def set_text(self, option: str, value: str) -> None:
        """Type into a text setting and leave the field."""
        box = self.setting(option).locator("input[type=text]")
        box.fill(value)
        box.press("Tab")

    def number_of(self, option: str) -> str:
        """Return what a number setting shows."""
        return str(self.setting(option).locator("input[type=number]").input_value())

    def switch_is_on(self, option: str) -> bool:
        """Return whether an on/off setting is on."""
        return bool(self.setting(option).locator("input[type=checkbox]").is_checked())

    def set_switch(self, option: str, *, on: bool) -> None:
        """Turn an on/off setting on or off with a click on its switch."""
        if self.switch_is_on(option) != on:
            self.setting(option).locator("label.ess-switch").click()
        expect(self.switch_is_on(option) == on, f"{option} did not become {on}")

    def choose_segment(self, option: str, caption: str) -> None:
        """Click one button of a setting that shows its choices as buttons."""
        button(self.setting(option), caption).click()

    def list_editor(self, option: str) -> ListEditor:
        """Return the list editor of a list setting."""
        return ListEditor(
            self.setting(option).locator(".ess-setting-control > .ess-list-editor")
        )

    def _savebar_state(self) -> Locator:
        """Return the state label of the save bar, opening a config view when needed."""
        state = self.page.locator(".ess-savebar .ess-state")
        if state.count() == 0:
            self.select_tab("Settings")
            if self.page.locator(".ess-savebar").count() == 0:
                self.select_group("general")
            state = self.page.locator(".ess-savebar .ess-state")
        return state.first

    def config_state(self) -> str:
        """Return the state of the editor: Unsaved changes or In sync."""
        return str(self._savebar_state().inner_text()).strip()

    def wait_config_state(self, text: str) -> None:
        """Wait until the save bar shows ``text`` as its state."""
        self.page.locator(".ess-savebar .ess-state", has_text=text).wait_for()

    def apply(self) -> str:
        """Click Apply changes and return the notice of the operation."""
        self._savebar_state()
        self.dismiss_alerts()
        button(self.page, "Apply changes").click()
        return self.wait_notice("applied")

    # screenshots and axe --------------------------------------------------

    def stem(self, label: str, viewport: str = "") -> str:
        """Return the file name (without extension) of a screenshot or report."""
        parts = [self.name, slug(label)]
        if viewport:
            parts.append(viewport)
        return "-".join(parts)

    def shot(self, label: str, viewport: str = "") -> Path:
        """Save a screenshot of the whole page."""
        path = UI_DIR / f"{self.stem(label, viewport)}.png"
        self.page.screenshot(path=str(path), full_page=True)
        return path

    def horizontal_overflow(self) -> int:
        """Return how many pixels the document is wider than the window."""
        return int(
            self.page.evaluate(
                "document.documentElement.scrollWidth - window.innerWidth"
            )
        )

    def axe(self, label: str, viewport: str = "") -> list[str]:
        """Run axe on the Essentials page, save the JSON, and return the violations.

        Every rule tag of ``AXE_TAGS`` is run. Each violation is one line: rule
        id, impact, the selectors of the elements and the help URL.
        """
        if not self.page.evaluate(AXE_INJECTED):
            self.page.add_script_tag(path=str(AXE_PATH))
        options = {"runOnly": {"type": "tag", "values": list(AXE_TAGS)}}
        results = as_dict(self.page.evaluate(AXE_RUN, [ROOT, options]), "axe results")
        path = UI_DIR / f"{self.stem(label, viewport)}.axe.json"
        path.write_text(json.dumps(results, indent=2), encoding="utf-8")
        return violation_lines(results)

    def check_axe(self, label: str, viewport: str = "") -> None:
        """Run axe and fail with the list of violations when it reports any."""
        # Let entry animations finish: axe samples the blended colours of a
        # half-faded dialog and reports contrast that the settled page does not have.
        self.page.wait_for_timeout(SETTLE_MS)
        lines = self.axe(label, viewport)
        expect(not lines, f"axe found violations on {label}:\n" + "\n".join(lines))


def violation_lines(results: dict[str, object]) -> list[str]:
    """Turn the ``violations`` of an axe result into one text line per element."""
    lines: list[str] = []
    for raw in as_list(results.get("violations"), "violations"):
        violation = as_dict(raw, "violation")
        rule = as_str(violation.get("id"), "id")
        impact = str(violation.get("impact"))
        url = as_str(violation.get("helpUrl"), "helpUrl")
        for node in as_list(violation.get("nodes"), "nodes"):
            target = as_dict(node, "node").get("target")
            lines.append(f"{rule} ({impact}): {target} {url}")
    return lines
