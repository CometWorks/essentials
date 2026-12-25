"""Existing deployments keep working across an update of Essentials, and back
(SE-2282, SE-3056). The data is written by the released version, a checkout of
it in ES_RELEASED_REPO, and then read by this working copy:

- a standalone server: Essentials.cfg and Essentials.Homes.xml in the data
  folder, which this version takes over into data/Essentials/
- a cluster node on a shared directory: homes/<steam id>.xml in it, read in place

Then the released version starts again on what the new one wrote; standalone
after the steps under "Going back" in Docs/Migration.md. With a checkout of Sens
Essentials in ES_SENS_REPO, one more test runs that plugin next to this one.

These tests restart the server several times with one or the other plugin and
run last. Without ES_RELEASED_REPO they are skipped.
"""

from __future__ import annotations

import hashlib
import os
import shutil
import xml.etree.ElementTree as ET
from pathlib import Path

import pytest
import rig
import session
from conftest import auto, step
from session import SERVER

RELEASED = os.environ.get("ES_RELEASED_REPO")
pytestmark = pytest.mark.skipif(not RELEASED, reason="ES_RELEASED_REPO is not set")

SHARED = SERVER.root / "shared"
FOLDER = SERVER.data / "Essentials"  # Where this version keeps its files

# Options of the released version off their defaults, one of each kind
OPTIONS = {
    "Motd": "Welcome back",
    "MarkerShowPosition": True,
    "StoneCooldownInSeconds": 77,
    "MaxHomesPerPlayer": 5,
    "ShipFixerCooldownInSeconds": 123,
    "ShipFixerEjectPlayers": True,  # Gone: pilots are always ejected
    "InfoCommands": [
        {"_tag": "InfoCommand", "Command": "!rules", "ChatResponse": "Be nice"}
    ],
    "AutoCommands": [
        auto("Later", [step("Announce", "Hello")], "Timed", Interval="10:00:00")
    ],
}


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


def values(path: Path) -> set[tuple[str, str]]:
    """The values in a config file, each with the names of the elements it is in"""

    def walk(element, name):
        if len(element) == 0:
            yield name, (element.text or "").strip()
        for child in element:
            yield from walk(child, f"{name}/{child.tag}")

    return {v for e in ET.parse(path).getroot() for v in walk(e, e.tag)}


def clean() -> None:
    session.stop_all()
    session.prepare()
    shutil.rmtree(SHARED, ignore_errors=True)
    shutil.rmtree(FOLDER, ignore_errors=True)


def loaded_without_errors() -> None:
    log = SERVER.game_log.read_text(errors="replace")
    assert "Essentials: Successfully loaded" in log
    assert "conflicting code changes:" not in log


def add_homes() -> None:
    """The released version writes the homes"""
    a, b = start(RELEASED)
    assert b.ess("home add base") == "Home successfully added."
    assert b.ess("home add mine") == "Home successfully added."
    assert a.ess("home add yard") == "Home successfully added."


def read_and_change_homes(a, b) -> None:
    assert b.ess("home list") == "List of homes: base, mine"
    assert a.ess("home list") == "List of homes: yard"
    assert b.ess("home del mine") == "Home successfully removed."
    assert b.ess("home add port") == "Home successfully added."


def read_homes_back(a, b) -> None:
    """The released version reads what this one wrote"""
    assert b.ess("home list") == "List of homes: base, port"
    assert a.ess("home list") == "List of homes: yard"
    assert a.ess("home del yard") == "Home successfully removed."
    assert a.ess("home list") == "You do not have any homes."


def test_standalone_data_of_the_released_version():
    SERVER.env = {}
    clean()
    SERVER.write_plugin_config(rig.plugin_config(**OPTIONS))
    add_homes()
    session.stop_all()
    homes = SERVER.homes.read_bytes()
    old = SERVER.plugin_cfg.read_bytes()
    options = {name.split("/")[0] for name, _ in values(SERVER.plugin_cfg)}
    assert options == set(OPTIONS), "it refused the options"

    a, b = start(rig.REPO)
    loaded_without_errors()
    assert not SERVER.homes.exists()
    assert not SERVER.plugin_cfg.exists()
    assert (FOLDER / "Essentials.Homes.xml").read_bytes() == homes
    [archived] = FOLDER.glob("Imported/*/Essentials.cfg")
    assert archived.read_bytes() == old
    # The new file also names the options that lists leave at their defaults
    lost = values(archived) - values(FOLDER / "Essentials.cfg")
    assert lost == {("ShipFixerEjectPlayers", "true")}
    assert a.ess("admin configcheck") == "No configuration problems found."
    assert b.command("!rules", senders={"Essentials", "ess", "rules"}) == "Be nice"
    read_and_change_homes(a, b)
    session.stop_all()

    # Going back, as in Docs/Migration.md
    (FOLDER / "Essentials.cfg").unlink()
    shutil.copy(archived, SERVER.plugin_cfg)
    shutil.copy(FOLDER / "Essentials.Homes.xml", SERVER.homes)
    a, b = start(RELEASED)
    assert ("Motd", OPTIONS["Motd"]) in values(SERVER.plugin_cfg)
    read_homes_back(a, b)


def test_cluster_directory_homes_of_the_released_version():
    SERVER.env = {"CLUSTER_NODE_ID": "node-1", "CLUSTER_SHARED_ROOT": str(SHARED)}
    clean()
    add_homes()
    session.stop_all()
    folders = sorted(SHARED.glob("plugins/*/homes"))
    written = tree(*folders)
    assert written, "no homes file"

    a, b = start(rig.REPO)
    loaded_without_errors()
    assert tree(*folders) == written, "loading rewrote the homes"
    read_and_change_homes(a, b)
    a, b = start(RELEASED)
    read_homes_back(a, b)
    assert not SERVER.homes.exists()
    assert not (FOLDER / "Essentials.Homes.xml").exists()


@pytest.mark.skipif("ES_SENS_REPO" not in os.environ, reason="ES_SENS_REPO is not set")
def test_sens_essentials_stays_a_plugin_of_its_own(monkeypatch):
    """Its settings are neither imported nor touched, and both plugins run"""
    sens = "5f03c207-1eab-433d-99fd-114392a8409d|{}|SensEssentials.xml"
    monkeypatch.setenv(
        "ES_SERVER_DEV_FOLDERS",
        ";".join(
            filter(
                None,
                (
                    os.environ.get("ES_SERVER_DEV_FOLDERS"),
                    sens.format(os.environ["ES_SENS_REPO"]),
                ),
            )
        ),
    )
    SERVER.env = {}
    clean()
    config = SERVER.data / "SensEssentials" / "SensEssentials.cfg"
    config.parent.mkdir(exist_ok=True)
    config.write_text(
        rig.plugin_config(Motd="From Sens").replace("PluginConfig", "MagnetarConfig"),
        encoding="utf-8",
    )
    a, _ = start(rig.REPO)
    loaded_without_errors()
    assert "From Sens" in config.read_text(encoding="utf-8")
    assert "From Sens" not in (FOLDER / "Essentials.cfg").read_text(encoding="utf-8")
    assert a.ess("home list") == "You do not have any homes."
    assert "From Sens" in a.command("!motd", senders={"Sens Essentials", "Server"})
