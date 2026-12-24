"""The ship fixer on a Magnetar cluster: a World Authority, two nodes and one
headless client whose player is an admin.

    python tests/cluster/fixship_scenario.py CLUSTER_REPO [--blueprint BP.sbc --world DIR]

Run it with the virtualenv of CLUSTER_REPO/Test, after its host.env is done. It
builds this checkout's Essentials and the test probe as local plugins. The
fixes run with admin mode on, on the admin's own node and on the other one, then
again after the admin was handed over. --blueprint adds a player's base, fixed
from both nodes; --world is the world template it is spawned in, at the
position the blueprint holds.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
from datetime import UTC, datetime
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
ARGS = argparse.ArgumentParser(description=__doc__)
ARGS.add_argument("cluster", type=Path)
ARGS.add_argument("--blueprint", type=Path)
ARGS.add_argument("--world", type=Path)
OPTIONS = ARGS.parse_args()
CLUSTER = OPTIONS.cluster.resolve()
sys.path[:0] = [
    str(CLUSTER / "Test"),
    str(CLUSTER / "Cli"),
    str(REPO / "tests" / "in-game"),
]

import bench as bench_module
from cluster import ClusterError, wait_until
from scenarios_core import (
    CLIENT_ID,
    _client_partition,
    _move_unit,
    _partitions,
)
from scenarios_offline import _put_config

_TEST_ROOT = bench_module.HOST.test_root
ROOT = _TEST_ROOT.with_name(_TEST_ROOT.name + "-fixship")
PLUGINS = ROOT / "plugins"
NODES = ["node-1", "node-2"]
PROCESSES = ["wa-1", *NODES]
FIXED = "Ship was fixed!"
TOO_MANY = (
    "Found multiple Grids with same Name. Rename your grid first to something unique."
)
MOVING = "The grid is moving between servers right now. Try again in a few seconds."
OTHER_OWNER = "Grid seems to be owned by a different player."
# Identities the world doesn't know: the owners only have to stay what they are
OWNERS = (144115188075870002, 144115188075870003, 0)
KM = 1000.0


def plugin(name: str, project: Path, plugin_id: str, *properties: str) -> Path:
    """Builds a project as a local plugin: a DLL with a manifest"""
    folder = PLUGINS / name
    out = PLUGINS / ".build" / name
    subprocess.run(
        ["nice", "dotnet", "build", str(project), "-c", "Release", "--nologo", "-v", "q",
         f"-p:Magnetar={os.environ['MAGNETAR_HOME']}", "-p:RunPostBuildEvent=Never", *properties, "-o", str(out)],
        check=True,
    )  # fmt: skip
    folder.mkdir(parents=True, exist_ok=True)
    (folder / f"{name}.dll").write_bytes((out / f"{name}.dll").read_bytes())
    (folder / f"{name}.xml").write_text(
        '<?xml version="1.0"?>\n<PluginData xmlns:xsd="http://www.w3.org/2001/XMLSchema" '
        'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="GitHubPlugin">'
        f"<Id>{plugin_id}</Id><FriendlyName>{name}</FriendlyName><RepoId>CometWorks/{name}</RepoId>"
        "<Commit>0000000000000000000000000000000000000000</Commit><Runtimes>CoreCLR</Runtimes></PluginData>\n",
        encoding="utf-8",
    )
    return folder


def build() -> list[Path]:
    server = REPO / "ServerPlugin" / "ServerPlugin.csproj"
    essentials = plugin(
        "Essentials", server, "DF09925B-6D53-41F2-899C-CA6214B5DD6F", "-p:AssemblyName=Essentials"
    )  # fmt: skip
    # The probe is a source plugin without a project: it gets one, with the references of Essentials
    project = PLUGINS / ".build" / "probe" / "EssentialsProbe.csproj"
    project.parent.mkdir(parents=True, exist_ok=True)
    tree = ET.parse(server)
    references = "".join(
        ET.tostring(item, encoding="unicode")
        for group in tree.getroot().findall("ItemGroup")
        for item in group.findall("Reference")
    )
    project.write_text(
        '<Project Sdk="Microsoft.NET.Sdk">'
        f'<Import Project="{REPO}/Directory.Build.props" />'
        "<PropertyGroup><TargetFramework>net10.0</TargetFramework><LangVersion>latest</LangVersion>"
        "<AllowUnsafeBlocks>true</AllowUnsafeBlocks><NoWarn>$(NoWarn);CS0436;CS1701;CS1702;NU1701</NoWarn>"
        "<GenerateAssemblyInfo>false</GenerateAssemblyInfo>"
        "<EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>"
        f'<Compile Include="{REPO}/tests/probe/*.cs" />{references}</ItemGroup></Project>\n',
        encoding="utf-8",
    )
    probe = plugin("EssentialsProbe", project, "6A1F0C3E-58B2-4D7A-9E4C-2B8D7F1E0A93")
    return [essentials, probe]


class Node:
    """What links.Driver needs of a server: here a node's data folder"""

    def __init__(self, bench, name: str):
        self.name = name
        self.bench = bench
        self.data = bench.run_root / f"{name}-data"
        self.log = bench.run_root / f"{name}.log"

    def pid(self) -> int | None:
        return self.bench.cluster._node_pid(self.name)


def run(bench) -> None:
    import links
    import prefabs

    cluster = bench.cluster
    cluster.config.administrators = [CLIENT_ID]
    if OPTIONS.world:
        cluster.config.world_template = OPTIONS.world.resolve()
    cluster.kill()
    cluster.prepare(wipe=True)
    for process in PROCESSES:
        data = bench.run_root / f"{process}-data"
        (data / "spawn").mkdir(parents=True, exist_ok=True)
        (data / "Essentials.cfg").write_text(
            '<?xml version="1.0" encoding="utf-8"?>\n<PluginConfig '
            'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" '
            'xmlns:xsd="http://www.w3.org/2001/XMLSchema">'
            "<ShipFixerCooldownInSeconds>600</ShipFixerCooldownInSeconds></PluginConfig>\n",
            encoding="utf-8",
        )
        # Each grid pasted in the background enters the world on its own, which used to part them
        performance = data / "Performance.cfg"
        text = (
            performance.read_text(encoding="utf-8")
            if performance.exists()
            else '<?xml version="1.0"?>\n<PerformanceConfig></PerformanceConfig>'
        )
        end = text.rindex("</")
        performance.write_text(
            f"{text[:end]}  <BackgroundGridInit>true</BackgroundGridInit>\n{text[end:]}",
            encoding="utf-8",
        )
    cluster.start(PROCESSES)
    cluster.wait_ready(nodes=PROCESSES)
    for node in NODES:
        _put_config(bench, node, {"offline.enabled": "false"})
    api = bench.start_client(CLIENT_ID)
    bench.wait_spawned(CLIENT_ID)
    drivers = {name: links.Driver(Node(bench, name)) for name in NODES}

    def client_node() -> str | None:
        for node in NODES:
            try:
                if _client_partition(_partitions(bench, node)) is not None:
                    return node
            except (ClusterError, OSError):
                pass
        return None

    home = wait_until(client_node, 120, "the client's partition")
    other = NODES[1 - NODES.index(home)]
    here = tuple(api.get_character()["position"])
    admin = f"Bench-{CLIENT_ID % 10000:04d}"  # As the bench names its clients

    def replies() -> set:
        """Chat lines the client received: a headless client shows none on the HUD"""
        return {
            (m.get("Sender"), m.get("Text"), m.get("Sequence"))
            for m in api.get_chat_messages().get("messages") or []
        }

    def say(command: str) -> str:
        before = replies()
        api.send_chat(command)
        deadline = time.monotonic() + 40
        while time.monotonic() < deadline:
            new = [
                t
                for s, t, _ in replies() - before
                if s in ("ess", "fixship", "Essentials")
            ]
            if new:
                return "\n".join(new)
            time.sleep(0.2)
        raise ClusterError(
            f"No reply to {command}, new in the chat: {replies() - before}"
        )

    def admin_mode(on: bool) -> None:
        api.set_admin_flag("creativeTools", on)
        time.sleep(2)

    def simulated(node: str, grid: int):
        return cluster.node(node, f"/partition-of?entity={grid}").get("unit")

    def adopted(node: str, name: str) -> int:
        """The node simulates the grid of that name; returns its id"""

        def found() -> int | None:
            ids = drivers[node].probe("named", f'"{name}"').split()
            return (
                int(ids[0]) if len(ids) == 1 and simulated(node, int(ids[0])) else None
            )

        return wait_until(found, 90, f"{name} on {node}")

    def crane(name: str, node: str, x: float) -> int:
        """A station with a subgrid on a rotor and blocks of several owners"""
        base = prefabs.Grid(name, (here[0] + x, here[1], here[2]), owner=OWNERS[0])
        for i, owner in enumerate(OWNERS):
            for j, share in enumerate(("None", "Faction", "All")):
                base.add("cargo", (i, 1, j), name=f"{i}{j}", owner=owner, share=share)
        base.add("stator", (4, 1, 4), extra="<RotorLock>true</RotorLock>")
        path = bench.run_root / f"{name}.xml"
        path.write_text(prefabs.prefab_file([base]), encoding="utf-8")
        drivers[node].spawn_file(path)
        drivers[node].probe("attach", base.blocks["stator"], f"{name}Top")
        return adopted(node, name)

    def about(snapshot: links.Snapshot, names: set[str]) -> links.Snapshot:
        """The snapshot without the grids of others"""
        keep = {k for k, g in snapshot.places.items() if g.name in names}
        snapshot.places = {k: g for k, g in snapshot.places.items() if k in keep}
        snapshot.links = {k: v for k, v in snapshot.links.items() if k[1] in keep}
        return snapshot

    def fix(
        label: str,
        name: str,
        node: str,
        names: set[str],
        times: int = 2,
        stays: str = "",
    ) -> None:
        """Fixes the named grid with one command each time and compares every link, block and owner"""
        driver = drivers[node]
        before = about(driver.snapshot(), names)
        for i in range(times):
            old = adopted(node, name)
            deadline = time.monotonic() + 60
            while (
                reply := say(f'!fixship "{name}"')
            ) == MOVING and time.monotonic() < deadline:
                time.sleep(1)
            new = adopted(node, name)
            after = about(driver.snapshot(before), names)
            changed = links.differences(before, after)
            linked = {k: len(before.linked(k)) for k in "MCL"}
            bench.check(
                f"{label}, fix {i + 1}: one command, same links and owners",
                reply == FIXED and new != old and not changed,
                f"{reply} links={linked} {changed[:10]}",
            )
            if stays:
                key = next(k for k in before.places if k.startswith(stays))
                bench.check(
                    f"{label}, fix {i + 1}: {stays} was not pasted again",
                    before.of(key).entity_id == after.of(key).entity_id,
                )
        gone = [
            n
            for n in NODES
            if n != node and drivers[n].probe("named", f'"{name}"').strip()
        ]
        bench.check(f"{label}: no copy on another node", not gone, str(gone))
        driver.probe("flushlog")
        used = [
            line
            for path in driver.server.data.glob("SpaceEngineersDedicated*.log")
            for line in path.read_text(errors="replace").splitlines()
            if "used ShipFixer on Grid " + name in line
        ]
        bench.check(
            f"{label}: {node} logged who fixed it",
            bool(used) and all(f"Player {admin} used" in line for line in used),
            str(used[-1:]),
        )

    crane("NearCrane", home, 3 * KM)
    crane("FarCrane", other, 60 * KM)
    crane("Twin", home, 6 * KM)
    crane("Twin", other, 90 * KM)

    reply = say("!fixship FarCrane")
    bench.check(
        "admin mode off: another player's grid is refused", reply == OTHER_OWNER, reply
    )
    admin_mode(True)
    fix("own node", "NearCrane", home, {"NearCrane", "NearCraneTop"})
    fix("other node", "FarCrane", other, {"FarCrane", "FarCraneTop"})
    twins = [adopted(n, "Twin") for n in NODES]
    reply = say("!fixship Twin")
    bench.check(
        "the same name on two nodes: neither is fixed",
        reply == TOO_MANY and twins == [adopted(n, "Twin") for n in NODES],
        reply,
    )
    reply = say("!fixship Nothing")
    bench.check("an unknown name", reply == "Grid not found", reply)

    base = "Lunar Drone Hub [SRV]"
    mining = ""

    def lock_bases() -> set[str]:
        """Locks the mining hub to the base, returns the names of the grids there. A running base
        unlocks it again on its own after a while, and one of its small grids comes apart.
        """
        snapshot = drivers[home].snapshot()
        for (kind, grid, cell), state in snapshot.links.items():
            if mining and kind == "C" and grid.startswith(mining) and not state[0]:
                drivers[home].probe(
                    "lockat", snapshot.of(grid).entity_id, *cell.split(",")
                )
        time.sleep(1)
        center = snapshot.of(f"{base}#1").position
        return {
            g.name
            for g in snapshot.places.values()
            if math.dist(g.position, center) < KM
        }

    if OPTIONS.blueprint:
        path = OPTIONS.blueprint.resolve()
        names = (e.text or "" for e in ET.parse(path).getroot().iter("DisplayName"))
        mining = next((n for n in names if "Mining Hub" in n), "")
        drivers[home].spawn_file(path)
        adopted(home, base)
        time.sleep(5)
        fix("base on the own node", base, home, lock_bases(), 3, mining)

    partition = _client_partition(_partitions(bench, home))
    bench.record("handover", _move_unit(bench, partition, other, timeout=300))
    wait_until(lambda: client_node() == other, 120, f"the client on {other}")
    time.sleep(3)
    settings = api.get_player_settings()
    bench.check(
        "admin mode is still on after the handover",
        settings.get("creativeToolsEnabled") is True,
        str(settings.get("creativeToolsEnabled")),
    )
    fix("own node after the handover", "FarCrane", other, {"FarCrane", "FarCraneTop"})
    fix(
        "other node after the handover",
        "NearCrane",
        home,
        {"NearCrane", "NearCraneTop"},
    )
    if OPTIONS.blueprint:
        fix("base on the other node", base, home, lock_bases(), 3, mining)

    admin_mode(False)
    reply = say("!fixship NearCrane")
    bench.check("admin mode off again: refused", reply == OTHER_OWNER, reply)


run.regular_nodes = 2


def main() -> int:
    ROOT.mkdir(parents=True, exist_ok=True)
    extras = [str(p) for p in build()]
    extras += [e for e in os.environ.get("CLUSTER_EXTRA_PLUGINS", "").split(",") if e]
    os.environ["CLUSTER_EXTRA_PLUGINS"] = ",".join(extras)
    label = datetime.now(UTC).strftime("%Y%m%d-%H%M%SZ-fixship")
    results = bench_module.HOST.results / label
    results.mkdir(parents=True, exist_ok=True)
    outcome = bench_module.run_scenario(
        run, "P2-ESS-FIXSHIP", "SE-3046: the ship fixer on a cluster", "3", results
    )
    print(json.dumps({"error": outcome.error, "results": str(results)}))
    for item in outcome.checks:
        print(
            ("ok      " if item.passed else "FAILED  ") + item.label
            + ("" if item.passed else f" - {item.detail}")
        )  # fmt: skip
    print(
        f"{sum(c.passed for c in outcome.checks)}/{len(outcome.checks)} checks passed"
    )
    print("PASS" if outcome.passed else "FAIL")
    return 0 if outcome.passed else 1


if __name__ == "__main__":
    sys.exit(main())
