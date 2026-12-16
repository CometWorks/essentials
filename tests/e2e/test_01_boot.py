# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Boot smoke: the server runs, the world is loaded and both plugins answer.

Every test reads state only and changes nothing. What is compared:

* the companion's ``status`` through Essentials' ``state.read`` operation;
* the number and the paths of the commands ``commands.list`` returns against
  ``Docs/Commands.md``. The server counts every ``[Command]`` method of the
  non-abstract command modules of the plugin assembly (Plugin.Quasar.cs,
  ``CommandsJson``). The document counts the distinct ``(command, permission,
  description)`` triples that a pattern finds in ``ServerPlugin/**/*.cs``
  (tests/generate_commands_doc.py). The two can differ for a command that is
  declared twice or sits outside a command module, so the paths are compared
  as sets as well: that comparison is exact and names every difference;
* Magnetar's log has no ``[ERROR]`` line;
* the Dedicated Server's log has no line that names an exception and one of
  the plugins. This check is lenient on purpose: a stack trace spreads over
  many lines and only a line holding both ``Exception`` and a plugin name
  counts, so an exception of the game itself never fails the run;
* the helper plugin's ``!e2e status`` and Quasar's ``servers.status``.

Not covered: the browser page of the Quasar plugin (nothing here renders it).
"""

from __future__ import annotations

import re
from pathlib import Path
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in

from .quasar import as_dict, as_list, as_str

if TYPE_CHECKING:
    from .harness import World

pytestmark = pytest.mark.e2e

COMMANDS_DOC = Path(__file__).resolve().parents[2] / "Docs" / "Commands.md"
COUNT_PATTERN = re.compile(r"\*\*(\d+) commands\*\*")
ROW_PATTERN = re.compile(r"^\| `(![^`]+)` \| (\w+) \|", re.MULTILINE)
PLUGIN_MARKERS = ("essentials", "e2ehelper", "serverplugin")
KNOWN_PATHS = (
    "!ess admin cleanup scan",
    "!ess admin save",
    "!ess admin help",
    "!ess admin homes list",
    "!ess home add",
)
# Lines of Magnetar's log that are known noise of the test image and may be
# ignored. Empty: the first run shows whether the image needs an entry.
KNOWN_ERROR_FRAGMENTS: tuple[str, ...] = ()


def doc_text() -> str:
    """Return the text of Docs/Commands.md."""
    return COMMANDS_DOC.read_text(encoding="utf-8")


def stated_count() -> int:
    """Return the command count Docs/Commands.md states."""
    found = COUNT_PATTERN.search(doc_text())
    if found is None:
        message = f"{COMMANDS_DOC} states no '**N commands**' count"
        raise AssertionError(message)
    return int(found.group(1))


def documented_commands() -> dict[str, str]:
    """Return the paths of the document's tables with their permission level."""
    return dict(ROW_PATTERN.findall(doc_text()))


def listed_commands(world: World) -> list[dict[str, object]]:
    """Return the rows of the ``commands.list`` operation."""
    answer = world.client.essentials("commands.list", {"serverId": world.server_id})
    return [as_dict(row, "command row") for row in as_list(answer.get("commands"))]


def test_companion_reports_status_ok(world: World) -> None:
    """The companion's status says the plugin is enabled and the world loaded."""
    state = world.state()
    expect_equal(state.get("error", ""), "", "state.read error")
    status = as_dict(state.get("status"), "status")
    expect(status.get("success") is True, f"status was not a success: {status}")
    expect(
        as_str(status.get("plugin"), "plugin").startswith("Essentials"),
        f"unexpected plugin name in {status}",
    )
    expect(as_str(status.get("version"), "version") != "", "no plugin version")
    expect(status.get("enabled") is True, f"the plugin is not enabled: {status}")
    expect(status.get("worldLoaded") is True, f"no world is loaded: {status}")
    expect(as_str(status.get("sessionName"), "sessionName") != "", "no session name")


def test_command_count_matches_docs(world: World) -> None:
    """``commands.list`` returns as many commands as Docs/Commands.md states."""
    documented = documented_commands()
    expect_equal(
        len(documented),
        stated_count(),
        "rows of Docs/Commands.md against the count it states",
    )
    listed = [as_str(row.get("path"), "path") for row in listed_commands(world)]
    extra = sorted(set(listed) - set(documented))
    missing = sorted(set(documented) - set(listed))
    repeated = sorted({path for path in listed if listed.count(path) > 1})
    expect_equal(
        len(listed),
        stated_count(),
        f"commands listed by the server (not documented: {extra}, "
        f"not listed: {missing}, listed twice: {repeated})",
    )


def test_command_paths_match_docs(world: World) -> None:
    """Every documented path is listed by the server and the other way round."""
    documented = set(documented_commands())
    listed = {as_str(row.get("path"), "path") for row in listed_commands(world)}
    expect_equal(sorted(listed - documented), [], "listed but not documented")
    expect_equal(sorted(documented - listed), [], "documented but not listed")


@pytest.mark.parametrize("path", KNOWN_PATHS)
def test_known_command_is_listed_with_its_permission(world: World, path: str) -> None:
    """A few known commands are listed, with the permission the docs name."""
    documented = documented_commands()
    expect_in(path, documented, "Docs/Commands.md")
    rows = {as_str(row.get("path"), "path"): row for row in listed_commands(world)}
    expect_in(path, rows, "commands.list")
    expect_equal(
        rows[path].get("permission"),
        documented[path],
        f"permission of {path}",
    )
    expect(as_str(rows[path].get("description"), "description") != "", "no description")


def test_magnetar_log_has_no_errors(world: World) -> None:
    """Magnetar's newest log has no line of level ERROR."""
    lines = world.client.log_lines("magnetar", "[ERROR]", server_id=world.server_id)
    found = [
        line
        for line in lines
        if not any(fragment in line for fragment in KNOWN_ERROR_FRAGMENTS)
    ]
    expect(not found, "Magnetar logged errors:\n" + "\n".join(found))


def test_server_log_has_no_plugin_exceptions(world: World) -> None:
    """No line of the Dedicated Server's log names an exception of a plugin."""
    lines = world.client.log_lines("server", "Exception", server_id=world.server_id)
    found = [
        line
        for line in lines
        if any(marker in line.lower() for marker in PLUGIN_MARKERS)
    ]
    expect(not found, "the server log names plugin exceptions:\n" + "\n".join(found))


def test_helper_answers_status(world: World) -> None:
    """The helper plugin reports a loaded world and the plugins it sees."""
    status = world.helper("!e2e status")
    expect(status.get("ok") is True, f"helper status was not ok: {status}")
    expect(status.get("worldLoaded") is True, f"helper sees no world: {status}")
    names = " ".join(
        as_str(name, "plugin name").lower()
        for name in as_list(status.get("plugins"), "plugins")
    )
    expect_in("essentials", names, "plugins the helper lists")
    expect_in("e2e", names, "plugins the helper lists")


def test_quasar_reports_the_server_running(world: World) -> None:
    """Quasar's ``servers.status`` says Running and the agent is connected."""
    status = world.client.server_status(world.server_id)
    expect_equal(str(status.get("state", "")).lower(), "running", "server state")
    expect(status.get("agentConnected") is True, f"agent not connected: {status}")

