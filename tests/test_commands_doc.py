# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The command reference is generated from the source; keep them in step."""

from __future__ import annotations

from . import commands, generate_commands_doc
from .expect import expect, expect_equal, expect_in

LEGACY_COMMANDS = ("!fixshipmod", "!fixshipmodid", "!reload ")


def test_doc_lists_every_command() -> None:
    """Every command of the source is in the doc, with a known permission level."""
    doc = (generate_commands_doc.OUTPUT).read_text(encoding="utf-8")
    source = generate_commands_doc.commands()

    expect_equal(len(source), len(commands.all_commands()), "commands in the doc")
    for root, path, level, _ in source:
        line = f"!{root} {path}".strip()
        expect(f"`{line}`" in doc, line)
        expect_in(level, commands.LEVELS, "permission level")


def test_doc_does_not_advertise_removed_legacy_roots() -> None:
    """The doc names none of the removed alias roots."""
    doc = (generate_commands_doc.OUTPUT).read_text(encoding="utf-8")
    for legacy in LEGACY_COMMANDS:
        expect(legacy not in doc, legacy)
