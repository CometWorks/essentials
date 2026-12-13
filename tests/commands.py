# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Every chat command of the plugin with its permission level.

The levels are read from the plugin's source, so the permission tests follow
the code.
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from pathlib import Path

from .expect import expect

SOURCE = Path(__file__).resolve().parent.parent / "ServerPlugin"
LEVELS = ["None", "Scripter", "Moderator", "SpaceMaster", "Admin", "Owner"]
ADMIN_LEVELS = {"Moderator", "SpaceMaster", "Admin", "Owner"}

_ROOT = re.compile(r'\[CommandRoot\("([^"]+)"')
_COMMAND = re.compile(r'\[Command\("([^"]*)"')
_PERMISSION = re.compile(r"\[Permission\(MyPromoteLevel\.(\w+)\)\]")
_METHOD = re.compile(r"^\s*public\s")
# csharpier puts the arguments of a long attribute on the lines after it
_WRAPPED = re.compile(r"\[(\w+)\(\s*\n\s*")


@dataclass(frozen=True)
class Command:
    """A chat command: its root, its path under the root and its permission level."""

    root: str
    path: str
    level: str

    @property
    def line(self) -> str:
        """The command as a player types it."""
        return f"!{self.root} {self.path}".strip()

    def allowed(self, level: str) -> bool:
        """Return whether a player of this level may use the command."""
        return LEVELS.index(level) >= LEVELS.index(self.level)


def _scan(text: str) -> list[Command]:
    """Return the commands a source file declares."""
    commands: list[Command] = []
    root = "ess"
    pending: str | None = None
    level: str | None = None
    for line in _WRAPPED.sub(r"[\1(", text).splitlines():
        if m := _ROOT.search(line):
            root = m.group(1)
        if m := _COMMAND.search(line):
            pending, level = m.group(1), None
        if m := _PERMISSION.search(line):
            level = m.group(1)
        if pending is not None and _METHOD.match(line):
            # Commands without a Permission attribute need Admin
            commands.append(Command(root, pending, level or "Admin"))
            pending = None
    return commands


def all_commands() -> list[Command]:
    """Return every command of the plugin, after checking the admin-path rule."""
    found: list[Command] = []
    declared = 0
    for path in sorted(SOURCE.rglob("*.cs")):
        text = path.read_text(encoding="utf-8-sig")
        found.extend(_scan(text))
        declared += text.count("[Command(")
    # A layout the scan misses would drop commands from the tests silently
    expect(len(found) == declared, f"read {len(found)} of {declared} commands")

    # One admin home: elevated commands live under !ess admin.
    for command in found:
        is_admin_path = command.path == "admin" or command.path.startswith("admin ")
        if command.level in ADMIN_LEVELS and not is_admin_path:
            message = (
                f"{command.line} requires {command.level} but is not under !ess admin"
            )
            raise AssertionError(message)
        if is_admin_path and command.level not in ADMIN_LEVELS:
            message = (
                f"{command.line} is under !ess admin but only requires {command.level}"
            )
            raise AssertionError(message)

    return sorted(set(found), key=lambda c: c.line)
