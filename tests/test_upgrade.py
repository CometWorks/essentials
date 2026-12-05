"""Existing deployments keep working across an update of Essentials, and back
(SE-2282). The homes are written by the released version, a checkout of it in
ES_RELEASED_REPO, and then read by this working copy:

- a standalone server: Essentials.Homes.xml next to Essentials.cfg
- a cluster node on a shared directory: homes/<steam id>.xml in it

Each time the new version reads the data in place: no file changes when it
loads or lists, the homes are the same and can be changed. Then the released
version starts on what the new one wrote and reads that too.

These tests restart the server several times with one or the other plugin and
run last. Without ES_RELEASED_REPO they are skipped.
"""

from __future__ import annotations

import hashlib
import os
import shutil
from pathlib import Path

import pytest

import rig
import session
from session import SERVER

RELEASED = os.environ.get("ES_RELEASED_REPO")
pytestmark = pytest.mark.skipif(not RELEASED, reason="ES_RELEASED_REPO is not set")

SHARED = SERVER.root / "shared"


def tree(*roots: Path) -> dict[str, str]:
    files = {}
    for root in roots:
        paths = [root] if root.is_file() else sorted(root.rglob("*"))
        for path in paths:
            if path.is_file():
                files[str(path)] = hashlib.sha256(path.read_bytes()).hexdigest()
    return files


def start(repo: str | Path):
    """Restarts the server with this Essentials checkout, on the data it has"""
    session.stop_all()
    SERVER.plugin_repo = Path(repo)
    SERVER.write_sources()
    SERVER.start()
    session.join_all()
    return session.players()


@pytest.fixture(autouse=True)
def restored():
    try:
        yield
    finally:
        session.stop_all()
        SERVER.env = {}
        SERVER.plugin_repo = rig.REPO


def upgrade_and_downgrade(homes) -> None:
    """homes() gives the files the homes are in"""
    # The released version writes the homes
    a, b = start(RELEASED)
    assert b.ess("home add base") == "Home successfully added."
    assert b.ess("home add mine") == "Home successfully added."
    assert a.ess("home add yard") == "Home successfully added."
    session.stop_all()
    written = tree(*homes())
    assert written, "no homes file"

    # This version reads them in place
    a, b = start(rig.REPO)
    assert tree(*homes()) == written, "loading rewrote the homes"
    assert b.ess("home list") == "List of homes: base, mine"
    assert a.ess("home list") == "List of homes: yard"
    assert tree(*homes()) == written, "listing rewrote the homes"
    assert b.ess("home del mine") == "Home successfully removed."
    assert b.ess("home add port") == "Home successfully added."

    # The released version reads what this one wrote
    a, b = start(RELEASED)
    assert b.ess("home list") == "List of homes: base, port"
    assert a.ess("home list") == "List of homes: yard"
    assert a.ess("home del yard") == "Home successfully removed."
    assert a.ess("home list") == "You do not have any homes."


def test_standalone_homes_of_the_released_version():
    session.stop_all()
    SERVER.env = {}
    session.prepare()
    shutil.rmtree(SHARED, ignore_errors=True)
    SERVER.homes.unlink(missing_ok=True)
    upgrade_and_downgrade(lambda: [SERVER.homes])
    assert not SHARED.exists() or not list(SHARED.glob("plugins/*/homes/*"))


def test_cluster_directory_homes_of_the_released_version():
    session.stop_all()
    SERVER.env = {"CLUSTER_NODE_ID": "node-1", "CLUSTER_SHARED_ROOT": str(SHARED)}
    session.prepare()
    shutil.rmtree(SHARED, ignore_errors=True)
    SERVER.homes.unlink(missing_ok=True)
    upgrade_and_downgrade(lambda: sorted(SHARED.glob("plugins/*/homes")))
    assert not SERVER.homes.exists()
