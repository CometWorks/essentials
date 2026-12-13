# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The Permissions and Discord groups of the Settings tab.

Covered: the command permission switch and the three rule lists (player, game
role, Discord role) with their table editors, Apply, and what the server then
does: the permission overview of the console (``!ess admin permissions``), a
made-up caller of a promote level being refused or allowed by a rule, the
removal of a rule; the Discord log relay settings (switch, rate limit, a
channel entry with its levels), and axe on both editors.

Not covered: that a message reaches a Discord channel (needs a bot and a
channel; the relay's operations are in the operations suite).
"""

from __future__ import annotations

from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .support import config_entry, config_list, member

if TYPE_CHECKING:
    from tests.e2e.harness import World

    from .page import EssentialsUi

pytestmark = [pytest.mark.e2e, pytest.mark.ui]

SWITCH = "EnableCommandPermissions"
GAME_ROLES = "GameRolePermissions"
PLAYERS = "PlayerPermissions"
DISCORD_ROLES = "DiscordRolePermissions"
HANDLERS = "DiscordLogHandlers"
REFUSAL = "You do not have permission to use that command."
BOTH = "Game and Discord"
CHANNEL_ID = "123456789012345678"
RATE_LIMIT = 5
RULE_LISTS = (
    (PLAYERS, "SomeoneElse", "home add"),
    (GAME_ROLES, "Moderator", "admin kick"),
    (DISCORD_ROLES, "SomeRole", "admin fixship"),
)


def test_a_role_rule_made_in_the_editor_is_enforced(
    ui: EssentialsUi, world: World
) -> None:
    """A deny rule for a game role is enforced, and Remove lifts it."""
    ghost = world.unique("ghost")
    caller = world.identity(world.unique("uiperm"))
    ui.set_switch(SWITCH, on=True)
    editor = ui.list_editor(GAME_ROLES)
    editor.add()
    editor.put(0, "Subject", "None")
    editor.put(0, "Command", "econ check")
    editor.check(0, "Allowed", on=False)
    editor.pick(0, "Scope", BOTH)
    ui.shot("permission-rule-edited")
    ui.check_axe("permission-rule-editor")
    ui.apply()

    saved = config_list(world, GAME_ROLES)
    expect_equal(len(saved), 1, "game role rules on the server")
    expect_equal(member(saved[0], "Command"), "econ check", "command")
    expect(member(saved[0], "Allowed") is False, "the rule was stored as allow")
    expect_in(
        "Command permissions are on.", world.ess_text("!ess admin permissions"), "state"
    )
    expect_in(
        "Game role 'None': deny 'econ check' [Both]",
        world.ess_text("!ess admin permissions list"),
        "rule listing",
    )
    refused = "\n".join(
        world.as_caller(caller.identity_id, "None", f"!ess econ check {ghost}")
    )
    expect_in(REFUSAL, refused, "reply to a caller of the denied role")

    editor.check(0, "Allowed", on=True)
    ui.apply()
    allowed = "\n".join(
        world.as_caller(caller.identity_id, "None", f"!ess econ check {ghost}")
    )
    expect_not_in(REFUSAL, allowed, "reply after the rule allows the command")

    editor.remove(0)
    expect_equal(editor.count(), 0, "rules after Remove")
    ui.apply()
    expect_equal(config_list(world, GAME_ROLES), [], "game role rules on the server")


@pytest.mark.parametrize(
    ("option", "subject", "command"), RULE_LISTS, ids=[row[0] for row in RULE_LISTS]
)
def test_each_rule_list_adds_and_applies_a_rule(
    ui: EssentialsUi, world: World, option: str, subject: str, command: str
) -> None:
    """Each of the three rule lists stores an entry made in its editor."""
    editor = ui.list_editor(option)
    editor.add()
    editor.put(0, "Subject", subject)
    editor.put(0, "Command", command)
    editor.check(0, "Allowed", on=True)
    editor.pick(0, "Scope", BOTH)
    ui.apply()
    saved = config_list(world, option)
    expect_equal(len(saved), 1, f"{option} on the server")
    expect_equal(member(saved[0], "Subject"), subject, "subject")
    expect_equal(member(saved[0], "Command"), command, "command")
    expect(member(saved[0], "Allowed") is True, "the rule was stored as deny")


def test_the_discord_relay_settings_and_a_channel_are_applied(
    ui: EssentialsUi, world: World
) -> None:
    """The relay switch, the rate limit and a channel entry reach the server."""
    ui.set_switch("DiscordLoggingEnabled", on=True)
    ui.set_number("DiscordLogRateLimitSeconds", RATE_LIMIT)
    editor = ui.list_editor(HANDLERS)
    editor.add()
    editor.fill(0, "Name", "ui-channel")
    editor.fill(0, "ChannelId", CHANNEL_ID)
    editor.check(0, "Enabled", on=True)
    editor.pick(0, "MinLevel", "Warning")
    editor.pick(0, "MaxLevel", "Fatal")
    editor.fill(0, "LoggerNames", "Essentials*")
    ui.shot("discord-handler-edited")
    ui.check_axe("discord-handler-editor")
    ui.apply()

    expect(
        config_entry(world, "DiscordLoggingEnabled") is True,
        "the relay was not turned on",
    )
    expect_equal(
        config_entry(world, "DiscordLogRateLimitSeconds"), RATE_LIMIT, "rate limit"
    )
    saved = config_list(world, HANDLERS)
    expect_equal(len(saved), 1, "channels on the server")
    expect_equal(member(saved[0], "Name"), "ui-channel", "name")
    expect_equal(member(saved[0], "ChannelId"), CHANNEL_ID, "channel id")
    expect(member(saved[0], "Enabled") is True, "the channel was not enabled")
    expect_in(member(saved[0], "MinLevel"), ("Warning", 3), "lowest level")
    expect_in(member(saved[0], "MaxLevel"), ("Fatal", 5), "highest level")
    expect_equal(member(saved[0], "LoggerNames"), "Essentials*", "logger names")
    check = world.client.essentials("config.check", {"serverId": world.server_id})
    expect_equal(check.get("problems"), [], "config.check with a channel")

    editor.fill(0, "ChannelId", "999")
    ui.apply()
    expect_equal(
        member(config_list(world, HANDLERS)[0], "ChannelId"), "999", "edited channel"
    )
    editor.remove(0)
    ui.apply()
    expect_equal(config_list(world, HANDLERS), [], "channels after Remove")
