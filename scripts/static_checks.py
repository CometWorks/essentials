# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Checks of the plugin's source that need no game, no Magnetar and no build.

Run from the repository root:

    python scripts/static_checks.py
    python -m scripts.static_checks

Exit code 0 means every check passed. The checks guard the rules of the command
surface and of the code that are easy to break by accident:

* every elevated command is under ``!ess admin`` and every command under it is
  elevated;
* every command registers under the one ``ess`` root, with no alias attribute;
* ``Docs/Commands.md`` is exactly what the source generates;
* no webhook code or URL, no ``async void``, no blocking ``Task.Wait`` and no
  machine path in the shipped source.
"""

from __future__ import annotations

import re
import sys
import tempfile
from pathlib import Path
from typing import TYPE_CHECKING

if TYPE_CHECKING:
    from collections.abc import Iterator

# Run as a script, python puts this folder on the path and not the repository
# root, which the tests package is imported from
sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

from tests import commands, generate_commands_doc

ROOT = Path(__file__).resolve().parent.parent
SHIPPED = [
    ROOT / "ServerPlugin",
    ROOT / "Shared",
    ROOT / "QuasarPlugin",
    ROOT / "Contracts",
]
SKIPPED_DIRS = {"obj", "bin"}

# The Senxs Utilities importer reads the old plugin's webhook element to say it is
# not imported.
WEBHOOK_ALLOWED = {Path("ServerPlugin/Features/Administration/ConfigImport.cs")}


def source_files(*suffixes: str) -> Iterator[Path]:
    """Yield the shipped source files with these suffixes."""
    for base in SHIPPED:
        for path in base.rglob("*"):
            if path.suffix in suffixes and not (
                SKIPPED_DIRS & set(path.relative_to(ROOT).parts)
            ):
                yield path


def check_command_surface() -> list[str]:
    """Check that every command is under the one ess root, with no alias."""
    problems: list[str] = []
    try:
        found = commands.all_commands()
    except AssertionError as error:
        return [f"command surface: {error}"]

    roots = {command.root for command in found}
    allowed_roots = {"ess", "fixship", "stone"}
    if roots - allowed_roots:
        problems.append(
            f"command roots must be within {sorted(allowed_roots)}, found {sorted(roots)}"
        )

    for command in found:
        if command.root != "ess" and command.level != "None":
            problems.append(
                f"!{command.root} {command.path} is a short player root but requires "
                f"{command.level}"
            )

    for path in source_files(".cs"):
        text = path.read_text(encoding="utf-8-sig")
        if re.search(r"\[(Command)?Alias\(", text):
            problems.append(
                f"{path.relative_to(ROOT)}: an alias attribute; commands have one form"
            )
    return problems


def check_command_reference() -> list[str]:
    """Check that Docs/Commands.md is what the source generates."""
    with tempfile.TemporaryDirectory() as folder:
        generated = Path(folder) / "Commands.md"
        original = generate_commands_doc.OUTPUT
        generate_commands_doc.OUTPUT = generated
        try:
            generate_commands_doc.main()
        finally:
            generate_commands_doc.OUTPUT = original
        expected = generated.read_text(encoding="utf-8")

    actual = original.read_text(encoding="utf-8")
    if actual.replace("\r\n", "\n") != expected.replace("\r\n", "\n"):
        message = (
            "Docs/Commands.md is out of date: "
            "run python -m tests.generate_commands_doc"
        )
        return [message]
    return []


def check_readme_counts() -> list[str]:
    """Check that the README states the command counts of the source."""
    found = commands.all_commands()
    admin = [
        c
        for c in found
        if c.root == "ess" and (c.path == "admin" or c.path.startswith("admin "))
    ]
    player_ess = [
        c
        for c in found
        if c.root == "ess" and c.path != "admin" and not c.path.startswith("admin ")
    ]
    short_roots = [c for c in found if c.root != "ess"]
    text = (ROOT / "README.md").read_text(encoding="utf-8")
    match = re.search(
        r"exposes \*\*(\d+)\*\* commands: (\d+) player commands under `!ess`, "
        r"(\d+)\s+short-root player commands and (\d+)\s+admin commands",
        text,
    )
    expected = (len(found), len(player_ess), len(short_roots), len(admin))
    if match is None:
        return ["README.md no longer states the command counts"]
    if tuple(int(group) for group in match.groups()) != expected:
        message = (
            f"README.md command counts {match.groups()} "
            f"do not match the source {expected}"
        )
        return [message]
    return []


def check_source_rules() -> list[str]:
    """Check the shipped source for webhooks, async void, blocking waits and paths."""
    problems: list[str] = []
    for path in source_files(".cs", ".razor"):
        relative = path.relative_to(ROOT)
        text = path.read_text(encoding="utf-8-sig")

        if re.search(r"\basync\s+void\b", text):
            problems.append(
                f"{relative}: async void (only an event handler may, and none does)"
            )
        if re.search(r"\.Wait\(|GetAwaiter\(\)\.GetResult\(", text):
            problems.append(f"{relative}: blocks on a task")
        if re.search(r"[A-Za-z]:\\\\?Users\\\\?", text):
            problems.append(f"{relative}: a machine path")
        if relative not in WEBHOOK_ALLOWED and re.search(
            r"discord(app)?\.com/api/webhooks|WebhookUrl|DiscordWebHook",
            text,
            re.IGNORECASE,
        ):
            problems.append(
                f"{relative}: webhook code or URL; Discord goes through the Quasar bot"
            )
    return problems


def main() -> int:
    """Run every check, print the result of each and return the exit code."""
    problems: list[str] = []
    for name, check in (
        ("command surface", check_command_surface),
        ("command reference", check_command_reference),
        ("readme counts", check_readme_counts),
        ("source rules", check_source_rules),
    ):
        found = check()
        sys.stdout.write(f"{'FAIL' if found else 'ok  '} {name}\n")
        problems.extend(found)

    for problem in problems:
        sys.stdout.write(f"  - {problem}\n")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
