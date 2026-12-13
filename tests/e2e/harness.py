# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The test world as Python calls.

``World`` wraps the E2E helper plugin (``!e2e ...``, one JSON line per reply,
see tests/docker/helper) and Essentials' own commands, both run as the server
console through Essentials' ``commands.run`` operation. Nothing here connects a
player or drives a game client.
"""

from __future__ import annotations

import http.client
import json
import os
import time
import uuid
from dataclasses import dataclass
from typing import TYPE_CHECKING

from tests.expect import expect

from .quasar import (
    SERVER_ID,
    QuasarClient,
    QuasarError,
    as_bool,
    as_dict,
    as_float,
    as_int,
    as_list,
    as_str,
)

if TYPE_CHECKING:
    from collections.abc import Callable

SLOT_SPACING = 400
SLOT_ORIGIN = 2000
RUN_ID_LENGTH = 4
TAG_LETTERS = 26
TAG_LENGTH = 3
FIRST_LETTER = 65
POLL_SECONDS = 3.0
BOOT_TIMEOUT = float(os.environ.get("E2E_BOOT_TIMEOUT", "2700"))
RESTART_TIMEOUT = float(os.environ.get("E2E_RESTART_TIMEOUT", "900"))
GAME_READY_LINE = "Game ready"
HTTP_GATEWAY_TIMEOUT = 504
POLL_ERRORS = (QuasarError, OSError, http.client.HTTPException, TypeError, ValueError)
LEVELS = ("None", "Scripter", "Moderator", "SpaceMaster", "Admin", "Owner")


class HelperError(Exception):
    """The E2E helper answered ``ok: false`` or something that is not one JSON line."""


class WaitTimeoutError(Exception):
    """A condition did not become true in time."""


def wait_for(
    check: Callable[[], bool],
    what: str,
    timeout: float,
    interval: float = POLL_SECONDS,
) -> None:
    """Poll ``check`` until it returns true or ``timeout`` seconds pass."""
    deadline = time.monotonic() + timeout
    while True:
        if check():
            return
        if time.monotonic() >= deadline:
            message = f"timed out after {timeout:.0f} s waiting for {what}"
            raise WaitTimeoutError(message)
        time.sleep(interval)


@dataclass(frozen=True)
class Functional:
    """The on/off state of one terminal block of a grid."""

    type: str
    subtype: str
    enabled: bool
    working: bool


@dataclass(frozen=True)
class Grid:
    """One grid as ``!e2e dump grids`` reports it."""

    entity_id: int
    name: str
    size: str
    static: bool
    blocks: int
    pcu: int
    position: tuple[float, float, float]
    owners: tuple[int, ...]
    big_owners: tuple[int, ...]
    built_by: tuple[int, ...]
    group: tuple[int, ...]
    types: dict[str, int]
    functional: tuple[Functional, ...]

    def count(self, type_name: str) -> int:
        """Return how many blocks of a short type name the grid has."""
        return self.types.get(type_name, 0)


@dataclass(frozen=True)
class Identity:
    """One identity as the helper reports it."""

    identity_id: int
    name: str
    npc: bool
    faction_id: int
    faction_tag: str
    balance: int


@dataclass(frozen=True)
class Account:
    """One bank account: a player's or a faction's."""

    owner_id: int
    kind: str
    balance: int


def _ids(value: object, what: str) -> tuple[int, ...]:
    """Return a JSON array of integers as a tuple."""
    return tuple(as_int(item, what) for item in as_list(value, what))


def parse_grid(raw: object) -> Grid:
    """Build a ``Grid`` from one entry of ``!e2e dump grids``."""
    data = as_dict(raw, "grid")
    where = as_list(data.get("position"), "position")
    types = as_dict(data.get("types", {}), "types")
    rows = []
    for item in as_list(data.get("functional", []), "functional"):
        row = as_dict(item, "functional row")
        rows.append(
            Functional(
                as_str(row.get("type"), "type"),
                as_str(row.get("subtype", ""), "subtype"),
                as_bool(row.get("enabled"), "enabled"),
                as_bool(row.get("working", False), "working"),
            )
        )
    return Grid(
        entity_id=as_int(data.get("entityId"), "entityId"),
        name=as_str(data.get("name"), "name"),
        size=as_str(data.get("size"), "size"),
        static=as_bool(data.get("static"), "static"),
        blocks=as_int(data.get("blocks"), "blocks"),
        pcu=as_int(data.get("pcu"), "pcu"),
        position=(
            as_float(where[0], "x"),
            as_float(where[1], "y"),
            as_float(where[2], "z"),
        ),
        owners=_ids(data.get("owners"), "owners"),
        big_owners=_ids(data.get("bigOwners"), "bigOwners"),
        built_by=_ids(data.get("builtBy"), "builtBy"),
        group=_ids(data.get("group", []), "group"),
        types={name: as_int(count, "count") for name, count in types.items()},
        functional=tuple(rows),
    )


def parse_identity(raw: object) -> Identity:
    """Build an ``Identity`` from a helper reply or a dump entry."""
    data = as_dict(raw, "identity")
    return Identity(
        identity_id=as_int(data.get("identityId"), "identityId"),
        name=as_str(data.get("name"), "name"),
        npc=as_bool(data.get("npc", True), "npc"),
        faction_id=as_int(data.get("factionId", 0), "factionId"),
        faction_tag=as_str(data.get("factionTag", ""), "factionTag"),
        balance=as_int(data.get("balance", 0), "balance"),
    )


class World:
    """The server under test, as the tests see it."""

    def __init__(self, client: QuasarClient, server_id: str = SERVER_ID) -> None:
        """Wrap one Quasar client and the id of the server it talks to."""
        self.client = client
        self.server_id = server_id
        self._run = uuid.uuid4().hex[:RUN_ID_LENGTH]
        self._names = 0
        self._tags = 0
        self._slots = 0

    # naming and placement ------------------------------------------------

    def unique(self, prefix: str) -> str:
        """Return a one-word name no other test of this run uses."""
        self._names += 1
        return f"{prefix}-{self._run}-{self._names}"

    def unique_tag(self) -> str:
        """Return a faction tag of three capital letters this run has not used."""
        self._tags += 1
        number = self._tags + int(self._run, 16)
        letters = []
        for _ in range(TAG_LENGTH):
            number, rest = divmod(number, TAG_LETTERS)
            letters.append(chr(FIRST_LETTER + rest))
        return "".join(letters)

    def slot(self) -> tuple[int, int, int]:
        """Return a position no other grid of this run was placed at."""
        self._slots += 1
        return (SLOT_ORIGIN + self._slots * SLOT_SPACING, 0, 0)

    # commands ------------------------------------------------------------

    def ess(self, line: str) -> list[str]:
        """Run a command as the server console and return its replies."""
        return self.client.run_command(line, self.server_id)

    def ess_text(self, line: str) -> str:
        """Run a command as the server console and return its replies as one text."""
        return "\n".join(self.ess(line))

    def helper(self, line: str) -> dict[str, object]:
        """Run an ``!e2e`` command and return its one JSON reply, which must be ok."""
        replies = self.ess(line)
        if len(replies) != 1:
            message = f"{line!r}: expected one reply line, got {replies!r}"
            raise HelperError(message)
        try:
            document = as_dict(json.loads(replies[0]), line)
        except ValueError as error:
            message = f"{line!r}: the reply is not JSON: {replies[0]!r}"
            raise HelperError(message) from error
        if document.get("ok") is not True:
            message = f"{line!r}: {document.get('error', replies[0])}"
            raise HelperError(message)
        return document

    def as_caller(self, identity_id: int, level: str, line: str) -> list[str]:
        """Run a ``!`` command as a made-up non-console caller of a promote level.

        The helper hands plain data to the command dispatcher: no player
        connects and the caller has no character.
        """
        expect(level in LEVELS, f"unknown promote level {level}")
        document = self.helper(f"!e2e as {identity_id} {level} {line}")
        replies = as_list(document.get("replies"), "replies")
        return [as_str(reply, "reply") for reply in replies]

    # world building ------------------------------------------------------

    def identity(
        self,
        name: str,
        *,
        faction: str | None = None,
        balance: int | None = None,
    ) -> Identity:
        """Create an NPC identity, optionally in a faction and with a balance."""
        line = f"!e2e identity {name}"
        if faction is not None:
            line += f" faction {faction}"
        if balance is not None:
            line += f" balance {balance}"
        return parse_identity(self.helper(line))

    def faction(self, tag: str, founder_id: int) -> int:
        """Create a faction with a founder and return its id."""
        document = self.helper(f"!e2e faction {tag} {founder_id}")
        return as_int(document.get("factionId"), "factionId")

    def grid(
        self,
        blueprint: str,
        name: str,
        owner_id: int,
        *,
        static: bool = False,
        position: tuple[int, int, int] | None = None,
    ) -> list[int]:
        """Spawn a grid from a helper blueprint and return its entity ids."""
        x, y, z = position or self.slot()
        line = f"!e2e grid {blueprint} {name} {owner_id} {x} {y} {z}"
        if static:
            line += " static"
        document = self.helper(line)
        return [as_int(item, "entityId") for item in as_list(document.get("entityIds"))]

    def grids(self, prefix: str = "") -> list[Grid]:
        """Return the grids of the world, or those whose name starts with a prefix."""
        document = self.helper(f"!e2e dump grids {prefix}".rstrip())
        return [parse_grid(item) for item in as_list(document.get("grids"), "grids")]

    def find_grid(self, name: str) -> Grid | None:
        """Return the grid with exactly this name, if the world has it."""
        for grid in self.grids(name):
            if grid.name == name:
                return grid
        return None

    def require_grid(self, name: str) -> Grid:
        """Return the grid with exactly this name or fail."""
        grid = self.find_grid(name)
        if grid is None:
            message = f"the world has no grid named {name!r}"
            raise AssertionError(message)
        return grid

    def identities(self) -> list[Identity]:
        """Return every identity the helper can see."""
        document = self.helper("!e2e dump identities")
        found = as_list(document.get("identities"), "identities")
        return [parse_identity(item) for item in found]

    def accounts(self) -> list[Account]:
        """Return every bank account of the world."""
        document = self.helper("!e2e dump economy")
        rows = []
        for item in as_list(document.get("accounts"), "accounts"):
            data = as_dict(item, "account")
            rows.append(
                Account(
                    as_int(data.get("ownerId"), "ownerId"),
                    as_str(data.get("kind"), "kind"),
                    as_int(data.get("balance"), "balance"),
                )
            )
        return rows

    def balance_of(self, owner_id: int) -> int | None:
        """Return the balance of an owner's account, or None when it has none."""
        for account in self.accounts():
            if account.owner_id == owner_id:
                return account.balance
        return None

    def reset(self) -> None:
        """Remove everything the world holds and everything the helper made."""
        self.helper("!e2e reset")

    # config --------------------------------------------------------------

    def state(self) -> dict[str, object]:
        """Return the answer of the ``state.read`` operation."""
        return self.client.essentials("state.read", {"serverId": self.server_id})

    def default_config(self) -> dict[str, object]:
        """Return the plugin's default config, built from the schema's defaults."""
        schema = as_dict(self.state().get("schema"), "schema")
        options = as_list(schema.get("options"), "options")
        config: dict[str, object] = {}
        for option in options:
            data = as_dict(option, "option")
            config[as_str(data.get("name"), "name")] = data.get("value")
        return config

    def apply_config(self, config: dict[str, object]) -> None:
        """Apply a complete config through the ``config.apply`` operation."""
        self.client.essentials_upload(
            "config.apply", {"serverId": self.server_id}, config
        )

    # lifecycle -----------------------------------------------------------

    def ready(self) -> bool:
        """Return whether the world is loaded and Essentials and the helper answer."""
        try:
            status = self.client.server_status(self.server_id)
            running = str(status.get("state", "")).lower() == "running"
            if not running or status.get("agentConnected") is not True:
                return False
            lines = self.client.log_lines(
                "server", GAME_READY_LINE, lines=50, server_id=self.server_id
            )
            if not lines:
                return False
            state = self.state()
            companion = as_dict(state.get("status"), "status")
            if state.get("error") or companion.get("worldLoaded") is not True:
                return False
            return self.helper("!e2e status").get("worldLoaded") is True
        except POLL_ERRORS:
            return False

    def wait_ready(self, timeout: float = BOOT_TIMEOUT) -> None:
        """Wait until the server runs, the world is loaded and the plugins answer."""
        wait_for(self.ready, "the server to be ready", timeout)

    def restart(self, timeout: float = RESTART_TIMEOUT) -> None:
        """Restart the server through Quasar (a save, a stop and a start) and wait."""
        before = self.client.server_status(self.server_id).get("startedAtUtc")
        try:
            self.client.core("servers.restart", {"uniqueName": self.server_id})
        except QuasarError as error:
            if error.status != HTTP_GATEWAY_TIMEOUT:
                raise

        def restarted() -> bool:
            try:
                status = self.client.server_status(self.server_id)
            except POLL_ERRORS:
                return False
            return status.get("startedAtUtc") != before

        wait_for(restarted, "the server process to start again", timeout)
        self.wait_ready(timeout)

    def save(self) -> None:
        """Save the world through Quasar and wait until it is written."""
        self.client.core("servers.save", {"uniqueName": self.server_id})

