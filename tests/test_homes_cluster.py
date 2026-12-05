"""Homes on a cluster node (SE-2279): they live in the cluster's shared storage,
one file per player, and a node without shared storage has no homes rather
than a file of its own that the other nodes don't see.

The server is started as a cluster node, with CLUSTER_NODE_ID and, for the
first test, CLUSTER_SHARED_ROOT, which is what makes PluginSdk treat it as a
cluster process. There is no Gateway. These tests restart the server, so they
run after all others (conftest.py)."""

from __future__ import annotations

import shutil

import pytest

import session
from session import SERVER

SHARED = SERVER.root / "shared"


def start_node(shared: bool):
    session.stop_all()
    SERVER.env = {"CLUSTER_NODE_ID": "node-1"}
    if shared:
        SERVER.env["CLUSTER_SHARED_ROOT"] = str(SHARED)
    session.prepare()
    shutil.rmtree(SHARED, ignore_errors=True)
    SERVER.start()
    session.join_all()


@pytest.fixture(scope="module")
def node():
    try:
        yield
    finally:
        SERVER.env = {}
        session.stop_all()


def test_homes_in_the_shared_storage(node):
    start_node(shared=True)
    _, b = session.players()
    assert b.ess("home add base") == "Home successfully added."
    assert b.ess("home list") == "List of homes: base"
    files = list(SHARED.glob(f"plugins/*/homes/{b.steam_id}.xml"))
    assert len(files) == 1, files
    assert 'Name="base"' in files[0].read_text(encoding="utf-8")
    assert not SERVER.homes.exists()
    assert b.ess("home del base") == "Home successfully removed."
    assert b.ess("home list") == "You do not have any homes."


def test_no_shared_storage_no_homes(node):
    start_node(shared=False)
    _, b = session.players()
    refused = "Homes need the cluster's shared storage, which this server doesn't have."
    assert b.ess("home add base") == refused
    assert b.ess("home list") == refused
    assert b.ess("home goto base") == refused
    # Not quietly kept in a file of this node's own
    assert not SERVER.homes.exists()
