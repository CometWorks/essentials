# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Fixtures of the end-to-end tests.

The session waits for Quasar's ``/api/health``, a signed-in SDK session, the
Dedicated Server's ``Game ready`` line and both plugins. Before every test the
world is reset (``!e2e reset``) and the default config is applied again, so no
test depends on another.
"""

from __future__ import annotations

import contextlib
import os
import shutil
from pathlib import Path

import pytest

from .harness import World, wait_for
from .quasar import SERVER_ID, QuasarClient

DATA_DIR = Path(os.environ.get("E2E_DATA", "/data"))
ARTIFACT_DIR = Path(os.environ.get("E2E_ARTIFACTS", "/artifacts")) / "e2e"
HEALTH_TIMEOUT = float(os.environ.get("E2E_HEALTH_TIMEOUT", "900"))

# Log files worth keeping, relative to Quasar's data folder, with their pattern.
LOG_SOURCES = (
    ("Logs", "*.log"),
    (f"Magnetars/{SERVER_ID}/Magnetar", "info*.log"),
    (f"Magnetars/{SERVER_ID}/DedicatedServer", "SpaceEngineersDedicated*.log"),
    (".", "supervisor-state.json"),
)


def pytest_configure(config: pytest.Config) -> None:
    """Register the markers and apply the run script's ``-k`` and ``-m`` expressions.

    ``E2E_FILTER`` is the filter flag (``-k``); ``E2E_MARKERS`` is ``not ui`` when
    the run script was told to skip the browser tests (``-m``).
    """
    config.addinivalue_line("markers", "e2e: Docker end-to-end test")
    config.addinivalue_line(
        "markers", "ui: browser test of the Essentials page (Playwright and axe)"
    )
    expression = os.environ.get("E2E_FILTER", "").strip()
    if expression:
        config.option.keyword = expression
    markers = os.environ.get("E2E_MARKERS", "").strip()
    if markers:
        config.option.markexpr = markers


@pytest.fixture(scope="session")
def client() -> QuasarClient:
    """Return a signed-in client once Quasar reports itself healthy."""
    quasar = QuasarClient()
    wait_for(quasar.healthy, "Quasar's /api/health", HEALTH_TIMEOUT)
    quasar.open_session()
    return quasar


@pytest.fixture(scope="session")
def world(client: QuasarClient) -> World:
    """Return the world once the server runs and both plugins answer."""
    test_world = World(client)
    test_world.wait_ready()
    return test_world


@pytest.fixture(scope="session")
def default_config(world: World) -> dict[str, object]:
    """Return the plugin's default config, read once before any test changed it."""
    return world.default_config()


@pytest.fixture(autouse=True)
def baseline(world: World, default_config: dict[str, object]) -> None:
    """Give every test a world with nothing in it and the default config."""
    world.reset()
    world.apply_config(default_config)


def pytest_sessionfinish(session: pytest.Session, exitstatus: int) -> None:
    """Copy Quasar's, Magnetar's and the Dedicated Server's logs to the artifacts."""
    destination = ARTIFACT_DIR / "logs"
    with contextlib.suppress(OSError):
        destination.mkdir(parents=True, exist_ok=True)
        summary = f"exit status {exitstatus}, {session.testscollected} collected\n"
        (destination / "pytest-exit.txt").write_text(summary, encoding="utf-8")
        for folder, pattern in LOG_SOURCES:
            for source in sorted((DATA_DIR / folder).glob(pattern)):
                shutil.copy2(source, destination / source.name)
