# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The Discord, Tools and Overview tabs.

Covered: draining the log buffer (and the disabled Post and Copy buttons while
nothing is drained), finding legacy configs, checking and importing a path that
does not exist (the server refuses and keeps its config; the import dialog is
cancelled once and confirmed once), the command list against ``commands.list``,
its filter, Use, running a command (the button, a history chip and the Enter
key) against the server's reply, the Overview summary and details against
``state.read``, the Copy buttons (the clipboard is read back), and axe on each
state.

Not covered: posting drained entries to Discord (needs a bot and a channel).
"""

from __future__ import annotations

import json
from pathlib import Path
from typing import TYPE_CHECKING

import pytest

from tests.e2e.quasar import as_dict, as_list, as_str
from tests.expect import expect, expect_equal, expect_in

from .page import button
from .support import config_entry

if TYPE_CHECKING:
    from playwright.sync_api import Locator

    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

COOLDOWN = "HomeCooldownSeconds"
MISSING_CONFIG = "/nonexistent/legacy-config.xml"
STATUS_COMMAND = "!e2e status"
PERMISSIONS_COMMAND = "!ess admin permissions"
CLIPBOARD = "navigator.clipboard.readText()"


def listed_commands(world: World) -> list[dict[str, object]]:
    """Return the rows of ``commands.list``."""
    answer = world.client.essentials("commands.list", {"serverId": world.server_id})
    return [
        as_dict(row, "command") for row in as_list(answer.get("commands"), "commands")
    ]


def command_input(ui: EssentialsUi) -> Locator:
    """Return the command box of the Commands tab."""
    return ui.page.get_by_placeholder("!ess status")


def test_logs_drain_reports_what_the_server_had(ui: EssentialsUi) -> None:
    """Drain reports its result; Post and Copy wait for entries."""
    ui.select_tab("Discord", "Log buffer")
    expect(
        button(ui.page, "Post to Discord").is_disabled(),
        "Post is enabled with no entries",
    )
    expect(button(ui.page, "Copy").is_disabled(), "Copy is enabled with no entries")
    ui.check_axe("logs-empty")
    ui.dismiss_alerts()
    button(ui.page, "Drain 50 entries").click()
    ui.wait_notice("No log entries were pending.", "Drained ")
    ui.page.get_by_label("Filter drained log entries").fill("anything")
    ui.check_axe("logs-after-drain")


def test_migration_finds_nothing_and_refuses_a_missing_file(
    ui: EssentialsUi, world: World, default_config: dict[str, object]
) -> None:
    """Check and Import of a missing file fail; the config stays as it was."""
    ui.select_tab("Tools", "Legacy import")
    ui.allow_refusals()
    ui.dismiss_alerts()
    ui.page.locator(".ess-server-path summary").click()
    button(ui.page, "Find legacy configs").click()
    ui.idle()
    expect_equal(ui.error_text(), "", "error after Find legacy configs")
    ui.check_axe("migration-sources")

    box = ui.page.get_by_placeholder("For example /data/Instance/Essentials.cfg")
    box.fill(MISSING_CONFIG)
    box.press("Tab")
    button(ui.page, "Check").click()
    ui.page.locator(".ess-pre, .ess-alert-error").first.wait_for()
    outcome = ui.page.locator(".ess-pre, .ess-alert-error").first.inner_text()
    expect(
        "Failed" in outcome or MISSING_CONFIG in outcome or "not" in outcome.lower(),
        f"Check of a missing file did not fail: {outcome!r}",
    )
    ui.check_axe("migration-check-result")

    ui.dismiss_alerts()
    button(ui.page, "Copy path").click()
    ui.wait_notice("Copied config path.", allow_error=True)
    expect_equal(
        ui.page.evaluate(CLIPBOARD), MISSING_CONFIG, "clipboard after Copy path"
    )

    ui.dismiss_alerts()
    button(ui.page, "Import").click()
    ui.wait_dialog("Import legacy config")
    ui.check_axe("import-dialog")
    ui.cancel_dialog()
    button(ui.page, "Import").click()
    ui.wait_dialog("Import legacy config")
    ui.confirm_dialog("Import config")
    ui.page.locator(
        ".ess-alert-success:has-text('Import failed'), .ess-alert-error"
    ).first.wait_for()
    expect_equal(
        config_entry(world, COOLDOWN), default_config[COOLDOWN], "config after Import"
    )


def test_a_server_path_config_is_checked_imported_and_archived(
    ui: EssentialsUi, world: World, default_config: dict[str, object]
) -> None:
    """The legacy file on the server is checked, imported, and archived."""
    ui.select_tab("Tools", "Legacy import")
    world.ess("!e2e legacy write ui-path-import")
    ui.dismiss_alerts()
    ui.page.locator(".ess-server-path summary").click()
    button(ui.page, "Find legacy configs").click()
    source = ui.page.locator(".ess-source-card", has_text="Essentials.cfg").first
    source.wait_for()
    button(source, "Use").click()
    ui.dismiss_alerts()
    button(ui.page, "Check").click()
    ui.page.locator(".ess-subhead", has_text="Import report").wait_for()
    expect_in("Essentials config", ui.panel.inner_text(), "the check report")
    expect_equal(config_entry(world, "Motd"), default_config["Motd"], "Motd after Check")

    ui.dismiss_alerts()
    button(ui.page, "Import").click()
    ui.wait_dialog("Import legacy config")
    ui.confirm_dialog("Import config")
    ui.wait_notice("Import complete")
    expect_equal(config_entry(world, "Motd"), "ui-path-import", "Motd after Import")

    raw = world.ess_text("!e2e legacy status")
    status = json.loads(raw.strip().splitlines()[-1])
    expect(status.get("legacyExists") is False, f"the legacy file was not archived: {status}")
    expect(
        any(str(name).endswith("Essentials.cfg") for name in status.get("archived", [])),
        f"no archived copy: {status}",
    )


def test_a_server_path_config_without_read_permission_is_refused(
    ui: EssentialsUi, world: World, default_config: dict[str, object]
) -> None:
    """A path the server cannot read is reported and the config is not changed."""
    ui.select_tab("Tools", "Legacy import")
    world.ess("!e2e legacy write ui-path-denied")
    ui.allow_refusals()
    try:
        world.ess("!e2e legacy lock")
        ui.dismiss_alerts()
        ui.page.locator(".ess-server-path summary").click()
        button(ui.page, "Find legacy configs").click()
        source = ui.page.locator(".ess-source-card", has_text="Essentials.cfg").first
        source.wait_for()
        button(source, "Use").click()
        ui.dismiss_alerts()
        button(ui.page, "Check").click()
        ui.page.locator(".ess-subhead", has_text="Import report").wait_for()
        report = ui.panel.inner_text().lower()
        expect_in("cannot read", report, "the read-permission warning")
        expect_in("permission", report, "the read-permission warning")
        expect_equal(
            config_entry(world, "Motd"), default_config["Motd"], "Motd after a refused Check"
        )
    finally:
        world.ess("!e2e legacy unlock")


def test_an_uploaded_config_is_checked_and_imported(
    ui: EssentialsUi,
    world: World,
    default_config: dict[str, object],
    tmp_path: Path,
) -> None:
    """A config uploaded from the admin's computer is checked, then imported in memory."""
    ui.select_tab("Tools", "Legacy import")
    path = tmp_path / "Essentials.cfg"
    path.write_text(
        "<PluginConfig><Motd>Imported greeting</Motd></PluginConfig>", encoding="utf-8"
    )
    ui.page.get_by_label("Choose a legacy config file").set_input_files(str(path))
    ui.page.locator(".ess-dropzone", has_text="Essentials.cfg").wait_for()
    ui.dismiss_alerts()
    button(ui.page, "Check").click()
    ui.page.locator(".ess-subhead", has_text="Import report").wait_for()
    expect_in("Essentials config", ui.panel.inner_text(), "the check report")
    expect_equal(
        config_entry(world, "Motd"), default_config["Motd"], "Motd after Check"
    )

    ui.dismiss_alerts()
    button(ui.page, "Import").click()
    ui.wait_dialog("Import legacy config")
    ui.confirm_dialog("Import config")
    ui.wait_notice("Import complete")
    expect_equal(
        config_entry(world, "Motd"), "Imported greeting", "Motd after Import"
    )


def test_commands_tab_lists_filters_and_runs_commands(
    ui: EssentialsUi, world: World
) -> None:
    """The list matches ``commands.list``; Use, Run, history and Enter work."""
    rows = listed_commands(world)
    ui.select_tab("Tools", "Console")
    cards = ui.page.locator(".ess-command-card")
    cards.nth(0).wait_for()
    expect_equal(cards.count(), len(rows), "registered commands on the page")
    ui.shot("commands-listed")
    ui.check_axe("commands-listed")

    needle = "fixship"
    wanted = [
        row
        for row in rows
        if needle in " ".join(str(value) for value in row.values()).lower()
    ]
    ui.page.get_by_label("Filter registered commands").fill(needle)
    ui.page.wait_for_timeout(500)
    expect_equal(cards.count(), len(wanted), "commands after the filter")
    cards.first.get_by_role("button", name="Use").click()
    path = as_str(wanted[0].get("path"), "path")
    expect_equal(command_input(ui).input_value(), path, "command box after Use")
    ui.page.get_by_label("Filter registered commands").fill("")

    box = command_input(ui)
    box.fill(STATUS_COMMAND)
    button(ui.page, "Run").click()
    ui.page.locator(".ess-terminal", has_text='"ok":true').wait_for()
    ui.page.locator(".ess-chip", has_text=STATUS_COMMAND).wait_for()
    ui.check_axe("commands-after-run")

    box.fill(PERMISSIONS_COMMAND)
    box.press("Enter")
    ui.page.locator(".ess-terminal", has_text="Command permissions are").wait_for()
    ui.page.locator(".ess-chip", has_text=STATUS_COMMAND).click()
    expect_equal(box.input_value(), STATUS_COMMAND, "command box after a history chip")
    ui.dismiss_alerts()
    ui.page.get_by_role("button", name="Copy command output").click()
    ui.wait_notice("Copied command output.")
    expect_in("Command permissions are", str(ui.page.evaluate(CLIPBOARD)), "clipboard")


def test_overview_shows_what_the_server_reports(
    ui: EssentialsUi, world: World
) -> None:
    """The Overview summary and details equal ``state.read``; Copy fills the clipboard."""
    status = as_dict(world.state().get("status"), "status")
    ui.select_tab("Overview")
    cards = ui.page.locator(".ess-kv")
    cards.nth(0).wait_for()
    summary = ui.panel.locator(".ess-summary").inner_text()
    expect_in(as_str(status.get("sessionName"), "sessionName"), summary, "session name")
    expect_in(f"v{as_str(status.get('version'), 'version')}", summary, "version")
    config_path = as_str(status.get("configPath"), "configPath")
    expect_equal(
        ui.panel.locator(".ess-copy-row code").inner_text(), config_path, "config path"
    )
    ui.check_axe("overview")
    ui.dismiss_alerts()
    ui.page.get_by_role("button", name="Copy config path").click()
    ui.wait_notice("Copied config path.")
    expect_equal(
        ui.page.evaluate(CLIPBOARD), config_path, "clipboard after Copy config path"
    )
