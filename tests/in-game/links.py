"""Drives the server without a game client: command lines through the probe's
ProbeIn.txt, and snapshots of every grid, block and link of the world.

A fixed grid comes back with new entity ids, so snapshots are compared by the
grid's name and place and the block's cell, never by id.
"""

from __future__ import annotations

import itertools
import math
import time
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path
from typing import TYPE_CHECKING

if TYPE_CHECKING:
    import rig

# steam id, identity id, promote level, name; steam id 0 is the server console
CONSOLE = (0, 0, "Owner", "Server")
# A grid may settle a little under gravity; a lost link moves it much further
MOVED_M = 0.05

_ids = itertools.count(1)


def vector(text: str) -> tuple[float, ...]:
    return tuple(float(v) for v in text.split(","))


@dataclass
class GridState:
    entity_id: int
    name: str
    static: bool
    position: tuple[float, ...]
    forward: tuple[float, ...]
    up: tuple[float, ...]
    velocity: tuple[float, ...]
    blocks: dict = field(default_factory=dict)


class Snapshot:
    """The world at one moment. links maps (kind, grid, cell) to what the block
    is attached to; grids are numbered by name and place."""

    def __init__(self, text: str, reference: Snapshot | None = None):
        rows = [line.split("\t") for line in text.splitlines()]
        self.grids: dict[int, GridState] = {}
        for r in rows:
            if r[0] == "G":
                self.grids[int(r[1])] = GridState(
                    int(r[1]), r[2], r[3] == "1", *(vector(v) for v in r[4:8])
                )
        self.keys = self._keys(reference)
        self.places = {self.keys[i]: g for i, g in self.grids.items()}
        self.links = {}
        for r in rows:
            if r[0] == "B":
                self.grids[int(r[1])].blocks[r[2]] = tuple(r[3:])
            elif r[0] in "MCL":
                self.links[r[0], self.keys[int(r[1])], r[2]] = (
                    r[3] == "1",
                    self.keys.get(int(r[4]), int(r[4])),
                    r[5],
                )

    def _keys(self, reference: Snapshot | None) -> dict[int, str]:
        if reference is None:
            seen: Counter = Counter()
            keys = {}
            for i, g in sorted(self.grids.items(), key=lambda e: e[1].position):
                seen[g.name] += 1
                keys[i] = f"{g.name}#{seen[g.name]}"
            return keys
        # The same name at the nearest place, each used once
        free = dict(reference.places)
        pairs = sorted(
            (math.dist(g.position, old.position), i, key)
            for i, g in self.grids.items()
            for key, old in reference.places.items()
            if old.name == g.name
        )
        keys = {}
        for _, i, key in pairs:
            if i not in keys and key in free:
                keys[i] = key
                del free[key]
        for i, g in self.grids.items():
            keys.setdefault(i, f"{g.name}#new{i}")
        return keys

    def linked(self, kind: str) -> dict:
        return {k: v for k, v in self.links.items() if k[0] == kind and v[0]}

    def of(self, key: str) -> GridState:
        return self.places[key]


def differences(before: Snapshot, after: Snapshot, moved_m: float = MOVED_M):
    """What a fix changed that it must not change, one line each"""
    lines = []
    for key in before.places.keys() - after.places.keys():
        lines.append(f"grid {key} is gone")
    for key in after.places.keys() - before.places.keys():
        lines.append(f"grid {key} is new")
    for link, was in before.links.items():
        now = after.links.get(link)
        if was != now and (was[0] or (now and now[0])):
            lines.append(f"link {link}: {was} -> {now}")
    for key in before.places.keys() & after.places.keys():
        a, b = before.places[key], after.places[key]
        moved = math.dist(a.position, b.position)
        if moved > moved_m:
            lines.append(f"grid {key} moved {moved:.3f} m")
        turned = max(math.dist(a.forward, b.forward), math.dist(a.up, b.up))
        if turned > 0.02:
            lines.append(f"grid {key} turned {turned:.3f}")
        if a.static != b.static:
            lines.append(f"grid {key} static {a.static} -> {b.static}")
        changed = [
            (cell, a.blocks.get(cell), b.blocks.get(cell))
            for cell in a.blocks.keys() | b.blocks.keys()
            if a.blocks.get(cell) != b.blocks.get(cell)
        ]
        if changed:
            lines.append(f"grid {key}: {len(changed)} blocks changed, {changed[0]}")
    return sorted(lines)


class Driver:
    def __init__(self, server: rig.Server):
        self.server = server
        self.last_ms = 0.0

    def run(self, line: str, caller=CONSOLE, timeout: float = 120.0) -> str:
        """Runs one command line and returns its replies, joined by newlines"""
        request = str(next(_ids))
        out = self.server.data / "ProbeOut.txt"
        start = out.stat().st_size if out.exists() else 0
        source = self.server.data / "ProbeIn.txt"
        partial = source.with_suffix(".tmp")
        partial.write_text("\t".join([request, *map(str, caller), line]) + "\n")
        partial.rename(source)
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            text = out.read_text(errors="replace")[start:] if out.exists() else ""
            rows = [r.split("\t", 1) for r in text.splitlines() if "\t" in r]
            mine = [r[1] for r in rows if r[0] == request]
            if mine and mine[-1].startswith("#done"):
                self.last_ms = float(mine[-1].split()[1])
                return "\n".join(m.replace("\\n", "\n") for m in mine[:-1])
            if self.server.pid() is None:
                raise RuntimeError(f"The server exited, see {self.server.log}")
            time.sleep(0.05)
        raise TimeoutError(f"No answer to {line!r}")

    def probe(self, *args) -> str:
        reply = self.run("!eprobe " + " ".join(str(a) for a in args))
        assert reply.startswith("Probe "), reply
        return reply.split(": ", 1)[1]

    def configure(self, **options) -> None:
        import rig  # Claims a test slot, which the cluster scenario doesn't need

        self.server.probe_cfg.write_text(rig.plugin_config(**options), encoding="utf-8")
        assert self.run("!eprobe reload") == "Probe: config reloaded"

    def snapshot(self, reference: Snapshot | None = None) -> Snapshot:
        self.probe("links", "links.tsv")
        return Snapshot((self.server.data / "links.tsv").read_text(), reference)

    def spawn_file(self, path: Path) -> list[int]:
        """Spawns a prefab file or a blueprint"""
        target = self.server.data / "spawn" / "links.xml"
        target.write_bytes(path.read_bytes())
        return [int(i) for i in self.probe("spawn", "spawn/links.xml").split()]

    def watch(self, ticks: int) -> Path:
        path = self.server.data / "watch.tsv"
        path.unlink(missing_ok=True)
        self.probe("watch", ticks, path.name)
        return path

    def watched(self, path: Path, timeout: float = 60.0) -> list[tuple]:
        """(tick, grids, mechanical, connectors, gears, most moved in m, ms) per tick"""
        deadline = time.monotonic() + timeout
        while not path.exists():
            if time.monotonic() > deadline:
                raise TimeoutError("The link watch did not finish")
            time.sleep(0.1)
        time.sleep(0.1)
        rows = [r.split("\t") for r in path.read_text().splitlines()]
        return [(*map(int, r[:5]), *map(float, r[5:])) for r in rows]
