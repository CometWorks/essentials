"""`!ess entities refresh` next to a large base, with the network delay of players far away.

    unshare -rn python tests/cluster/refresh_scenario.py CLUSTER_REPO [--profiles LAN,US,AU]

Run it with the virtualenv of CLUSTER_REPO/Test, after its host.env is done. It needs a network namespace
of its own: the delay is put on the loopback device, on the packets between the client and the Gateway.

A World Authority, two nodes and one headless client. The player stands next to a base of about 27,000
blocks, 3,600 of them functional, one of its four parts simulated by the other node, with 40 small ships
around. For each profile the player refreshes and must stay connected, and must have every grid with all
its blocks afterwards. With --handovers N the player is then moved to the other node N times in the middle
of a refresh (profile AU). The old node must stop it there and not report it as done. The last line starts with REFRESH and has the numbers as JSON.
"""

from __future__ import annotations

import argparse
import contextlib
import itertools
import json
import os
import re
import subprocess
import sys
import threading
import time
from datetime import UTC, datetime
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
ARGS = argparse.ArgumentParser(description=__doc__)
ARGS.add_argument("cluster", type=Path)
ARGS.add_argument("--profiles", default="LAN,US,AU")
ARGS.add_argument("--handovers", type=int, default=0, help="during a refresh")
ARGS.add_argument("--watch", type=int, default=120, help="seconds after the command")
OPTIONS = ARGS.parse_args()
CLUSTER = OPTIONS.cluster.resolve()
sys.path[:0] = [
    str(CLUSTER / "Test"),
    str(CLUSTER / "Cli"),
    str(REPO / "tests" / "in-game"),
]

import bench as bench_module
from cluster import ClusterError, wait_until
from local_plugins import Node, build
from scenarios_core import CLIENT_ID, _character_rows, _client_node, _put_client_on

_TEST_ROOT = bench_module.HOST.test_root
ROOT = _TEST_ROOT.with_name(_TEST_ROOT.name + "-refresh")
NODES = ["node-1", "node-2"]
PROCESSES = ["wa-1", *NODES]
TC = "/usr/sbin/tc"
# Round trip and its jitter in ms, half of the delay on each way
PROFILES = {"LAN": None, "EU": (50, 20), "US": (100, 30), "AU": (300, 50)}
COOLDOWN_S = 62


def shape(port: int, profile: str) -> None:
    """Delays the UDP packets from and to the port, in order"""
    subprocess.run(
        [TC, "qdisc", "del", "dev", "lo", "root"], check=False, capture_output=True
    )
    if PROFILES[profile] is None:
        return
    rtt, jitter = PROFILES[profile]

    def tc(line: str) -> None:
        subprocess.run([TC, *line.split()], check=True)

    tc(
        "qdisc add dev lo root handle 1: prio bands 4 priomap 1 2 2 2 1 2 0 0 1 1 1 1 1 1 1 1"
    )
    tc(f"qdisc add dev lo parent 1:4 handle 40: netem limit 100000 delay {rtt / 2}ms {jitter / 2**0.5:.1f}ms distribution normal")  # fmt: skip
    tc("qdisc add dev lo parent 40:1 handle 41: pfifo limit 100000")
    for side in ("sport", "dport"):
        tc(f"filter add dev lo parent 1: protocol ip prio 2 u32 match ip protocol 17 0xff match ip {side} {port} 0xffff flowid 1:4")  # fmt: skip


def status_of(bench) -> dict:
    """The Gateway's transport status of the client"""
    found: dict = {}

    def walk(value) -> None:
        if isinstance(value, dict):
            if value.get("clientId") == CLIENT_ID and "reliableBacklog" in value:
                found.update(value)
            value = list(value.values())
        if isinstance(value, list):
            for item in value:
                walk(item)

    walk(bench.cluster.get("/transport/status"))
    return found


class Watch(threading.Thread):
    """Samples how much the Gateway holds for the client"""

    def __init__(self, bench):
        super().__init__(daemon=True)
        self.bench = bench
        self.began = time.monotonic()
        self.samples: list[tuple[float, int, int]] = []
        self.running = True

    def run(self) -> None:
        while self.running:
            try:
                now = status_of(self.bench)
                self.samples.append(
                    (
                        round(time.monotonic() - self.began, 1),
                        (now.get("reliableBacklog") or 0) + (now.get("waiting") or 0),
                        now.get("rtt") or 0,
                    )
                )
            except (ClusterError, OSError, ValueError):
                pass
            time.sleep(0.25)


def base_files(folder: Path, here) -> dict[str, list]:
    """node role -> the prefab files of the base's parts and the ships"""
    import prefabs

    home, other = [], []
    for part in range(4):
        x, z = (part % 2) * 90 + 60, (part // 2) * 90 + 60
        grid = prefabs.Grid(
            f"Hub {part}", (here[0] + x, here[1], here[2] + z), slab=(30, 7, 27)
        )
        for cell in itertools.product(range(30), range(7, 8), range(27)):
            grid.add("cargo", cell, name=str(cell))
        for cell in itertools.product(range(30), range(8, 9), range(3)):
            grid.add("battery", cell, name=str(cell))
        (other if part == 3 else home).append(grid)
    for ship in range(40):
        grid = prefabs.Grid(
            f"Ship {ship}",
            (here[0] - 60 - 20 * (ship % 8), here[1], here[2] + 25 * (ship // 8)),
        )
        for x in range(5):
            grid.add("cargo", (x, 1, 0), name=str(x))
        home.append(grid)
    files = {}
    for role, grids in (("home", home), ("other", other)):
        path = folder / f"base-{role}.xml"
        path.write_text(prefabs.prefab_file(grids), encoding="utf-8")
        files[role] = (path, grids)
    return files


def run(bench) -> None:
    import links

    cluster = bench.cluster
    cluster.config.administrators = [CLIENT_ID]
    cluster.kill()
    cluster.prepare(wipe=True)
    for process in PROCESSES:
        (bench.run_root / f"{process}-data" / "spawn").mkdir(
            parents=True, exist_ok=True
        )
    cluster.start(PROCESSES)
    cluster.wait_ready(nodes=PROCESSES, serving=True)
    port = int(str(cluster.config.gateway_listen).rsplit(":", 1)[1])
    api = bench.start_client(CLIENT_ID)
    bench.wait_spawned(CLIENT_ID)
    here = tuple(api.get_character()["position"])
    drivers = {name: links.Driver(Node(bench, name)) for name in NODES}

    home = wait_until(lambda: _client_node(bench), 120, "the client's node")
    files = base_files(bench.run_root, here)
    expected = {}
    for role, node in (("home", home), ("other", NODES[1 - NODES.index(home)])):
        path, grids = files[role]
        drivers[node].spawn_file(path)
        for grid in grids:
            expected[grid.name] = grid.slab[0] * grid.slab[1] * grid.slab[2] + len(
                grid.blocks
            )

    def seen() -> dict[str, int]:
        """The base's grids on the client with their number of blocks"""
        try:
            entities = api.get_entities(*here, 2000, limit=1000)["entities"]
        except Exception:  # noqa: BLE001 - the client is reconnecting
            return {}
        return {
            name: e["grid"]["blocks"]
            for e in entities
            if e.get("grid")
            and (name := e.get("displayName") or e.get("name")) in expected
        }

    def whole() -> bool:
        return seen() == expected

    def quiet() -> bool:
        now = status_of(bench)
        return bool(now) and not (now.get("reliableBacklog") or now.get("waiting"))

    wait_until(whole, 300, "the base on the client")

    def replies(after: set) -> list[str]:
        found = {
            (m.get("Sender"), m.get("Text"), m.get("Sequence"))
            for m in api.get_chat_messages().get("messages") or []
        }
        return [
            text for sender, text, _ in sorted(found - after, key=lambda m: m[2] or 0)
        ]

    def gateway_log() -> str:
        return (cluster.config.root / "gateway.log").read_text(errors="replace")

    results = {}
    for profile in filter(None, OPTIONS.profiles.split(",")):
        shape(port, profile)
        time.sleep(10)
        wait_until(quiet, 60, "the Gateway holds nothing for the client")
        size = len(gateway_log())
        before = {
            (m.get("Sender"), m.get("Text"), m.get("Sequence"))
            for m in api.get_chat_messages().get("messages") or []
        }
        watch = Watch(bench)
        watch.start()
        api.send_chat("!ess entities refresh")
        said: list[str] = []
        least, finished = len(expected), None
        while time.monotonic() - watch.began < OPTIONS.watch:
            time.sleep(0.5)
            with contextlib.suppress(Exception):  # the client is reconnecting
                said = replies(before) or said
            least = min(least, len(seen()))
            if finished is None and any("Refreshed" in t for t in said):
                finished = round(time.monotonic() - watch.began, 1)
            if finished is not None and time.monotonic() - watch.began > finished + 15:
                break
        watch.running = False
        watch.join()
        lost = re.findall(
            rf".*(?:Force reconnect client {CLIENT_ID}: .*|Client {CLIENT_ID} disconnected: .*)",
            gateway_log()[size:],
        )
        peak = max(watch.samples, key=lambda s: s[1], default=(0, 0, 0))
        held = [s for s in watch.samples if s[1] > 0]
        shape(port, "LAN")
        try:
            wait_until(whole, 240, "the base on the client")
            complete = True
        except ClusterError:
            complete = False
        results[profile] = {
            "rttMs": max((s[2] for s in watch.samples), default=0),
            "peakPackets": peak[1],
            "peakAtSeconds": peak[0],
            "lastHeldSeconds": held[-1][0] if held else 0,
            "doneSeconds": finished,
            "fewestGridsSeen": least,
            "disconnects": lost,
            "replies": said,
        }
        print(f"  {profile} {json.dumps(results[profile])}", flush=True)
        bench.record(f"samples-{profile}", watch.samples)
        bench.check(f"{profile}: the player stays connected", not lost, str(lost))
        bench.check(f"{profile}: the refresh finishes", finished is not None, str(said))
        bench.check(
            f"{profile}: the player has the whole base afterwards",
            complete,
            str({n: b for n, b in seen().items() if b != expected[n]}),
        )
        bench.check(
            f"{profile}: the Gateway never holds 2,000 packets",
            peak[1] < 2000,
            str(peak),
        )
        time.sleep(max(0.0, COOLDOWN_S - (time.monotonic() - watch.began)))
        if not _client_node(bench):
            break

    def refresh_ends(node: str) -> list[str]:
        """How the refreshes on the node ended: "sent N entities, done" or "..., the player left"""
        return [
            end
            for log in sorted(
                (bench.run_root / f"{node}-data").glob("SpaceEngineersDedicated*.log")
            )
            for end in re.findall(
                rf"Refresh for {CLIENT_ID}: (sent .*)", log.read_text(errors="replace")
            )
        ]

    def carrier() -> int:
        return _character_rows(bench).get(CLIENT_ID, {}).get("Carrier") or 0

    if OPTIONS.handovers and not carrier():
        # The player has to stand on something that can change nodes, without a teleport
        row = _character_rows(bench)[CLIENT_ID]
        cluster.node(
            row["Node"],
            f"/trash-test-spawn?x={here[0] + 2}&y={here[1]}&z={here[2]}&static=true"
            f"&owner={row.get('Identity') or 0}",
            "POST",
        )
        wait_until(carrier, 120, "the player aboard a block")
    for number in range(1, OPTIONS.handovers + 1):
        name = f"handover {number}"
        shape(port, "AU")
        time.sleep(10)
        wait_until(quiet, 120, "the Gateway holds nothing for the client")
        source = _client_node(bench)
        target = NODES[1 - NODES.index(source)]
        ended, size = len(refresh_ends(source)), len(gateway_log())
        before = {
            (m.get("Sender"), m.get("Text"), m.get("Sequence"))
            for m in api.get_chat_messages().get("messages") or []
        }
        began = time.monotonic()
        api.send_chat("!ess entities refresh")
        time.sleep(1)
        _put_client_on(bench, CLIENT_ID, target)
        time.sleep(20)
        said, ends = replies(before), refresh_ends(source)[ended:]
        shape(port, "LAN")
        try:
            wait_until(whole, 240, "the base on the client")
            complete = True
        except ClusterError:
            complete = False
        lost = re.findall(
            rf".*(?:Force reconnect client {CLIENT_ID}: .*|Client {CLIENT_ID} disconnected: .*)",
            gateway_log()[size:],
        )
        results[name] = {"ends": ends, "replies": said, "disconnects": lost}
        print(f"  {name} {json.dumps(results[name])}", flush=True)
        bench.check(
            f"{name}: the old node stops the refresh",
            len(ends) == 1 and "the player left" in ends[0],
            str(ends),
        )
        bench.check(
            f"{name}: the player isn't told that it is done",
            any("Refreshing" in t for t in said)
            and not any("Refreshed" in t for t in said),
            str(said),
        )
        bench.check(f"{name}: the player stays connected", not lost, str(lost))
        bench.check(f"{name}: the player has the whole base afterwards", complete)
        time.sleep(max(0.0, COOLDOWN_S - (time.monotonic() - began)))
    bench.record("refresh", results)
    print("REFRESH " + json.dumps(results), flush=True)


run.regular_nodes = 2


def main() -> int:
    ROOT.mkdir(parents=True, exist_ok=True)
    extras = [str(p) for p in build(ROOT / "plugins")]
    extras += [e for e in os.environ.get("CLUSTER_EXTRA_PLUGINS", "").split(",") if e]
    os.environ["CLUSTER_EXTRA_PLUGINS"] = ",".join(extras)
    label = datetime.now(UTC).strftime("%Y%m%d-%H%M%SZ-refresh")
    results = bench_module.HOST.results / label
    results.mkdir(parents=True, exist_ok=True)
    outcome = bench_module.run_scenario(
        run, "P2-ESS-REFRESH", "SE-3315: refresh next to a large base", "3", results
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
