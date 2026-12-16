# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Fixtures of the browser tests: one headless Chromium, one page per test.

The runner container shares the network of the Quasar container, so the browser
reaches Quasar on its own loopback and Quasar's trusted-network sign-in lets it
in as an administrator, as it does for a browser on the Quasar machine. Every
test starts from the baseline of the parent conftest (the world reset and the
default config applied), because that autouse fixture runs before ``ui`` opens
the page.

The browser context lives for the whole session: Quasar keeps at most 32 browser
sessions per signed-in owner, and a fresh context per test would use one each
until the SDK endpoint answers 429. Pages are still created and closed per test,
so every test starts from a freshly loaded page.
"""

from __future__ import annotations

import contextlib
from typing import TYPE_CHECKING

import pytest
from playwright.sync_api import Error as PlaywrightError
from playwright.sync_api import sync_playwright

from .page import (
    ACTION_TIMEOUT_MS,
    BASE_URL,
    DESKTOP,
    EssentialsUi,
)

if TYPE_CHECKING:
    from collections.abc import Generator, Iterator

    from playwright.sync_api import Browser, BrowserContext

FAILED = pytest.StashKey[bool]()


@pytest.hookimpl(wrapper=True)
def pytest_runtest_makereport(
    item: pytest.Item,
) -> Generator[None, pytest.TestReport, pytest.TestReport]:
    """Remember that the body of a test failed, so ``ui`` can save a screenshot."""
    report = yield
    if report.when == "call" and report.failed:
        item.stash[FAILED] = True
    return report


@pytest.fixture(scope="session")
def browser() -> Iterator[Browser]:
    """Return one headless Chromium for the whole session."""
    with sync_playwright() as driver:
        chromium = driver.chromium.launch(headless=True)
        try:
            yield chromium
        finally:
            chromium.close()


@pytest.fixture(scope="session")
def context(browser: Browser) -> Iterator[BrowserContext]:
    """Return the one browser context of the session, with its Quasar session."""
    context = browser.new_context(
        base_url=BASE_URL,
        viewport={"width": DESKTOP[1], "height": DESKTOP[2]},
        permissions=["clipboard-read", "clipboard-write"],
        bypass_csp=True,
        locale="en-US",
    )
    context.set_default_timeout(ACTION_TIMEOUT_MS)
    try:
        yield context
    finally:
        context.close()


@pytest.fixture
def ui(context: BrowserContext, request: pytest.FixtureRequest) -> Iterator[EssentialsUi]:
    """Open the Essentials page in a fresh page of the session's context.

    The context allows the clipboard (the page's Copy buttons) and ignores the
    page's content security policy so axe can be injected. A failed test leaves
    a screenshot of the page as it was.
    """
    page = context.new_page()
    essentials = EssentialsUi(page, request.node.name)
    try:
        essentials.open()
        yield essentials
        essentials.assert_no_problems()
    finally:
        if request.node.stash.get(FAILED, False):
            with contextlib.suppress(PlaywrightError):
                essentials.shot("failed")
        page.close()
