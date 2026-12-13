# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""The Essentials Quasar operations, called the way the browser page calls them.

Covered: ``servers.list``, ``state.read``, ``config.check``, ``config.apply``
(a changed value, refused values), ``profiles.save`` / ``list`` / ``load`` /
``assign`` / ``delete``, ``automation.read``, ``import.sources`` and Quasar's own
``chat.command.run`` (the replies of the command, joined with a newline, or
``Command ran.`` when there are none: Quasar.Agent/GameBridge.cs).

What a refused ``config.apply`` shows: the companion answers ``success: false``
with the validator's problems (Plugin.Quasar.cs ``ApplyConfig``), the Quasar
operation turns that into a 400 whose text starts with ``config.apply:``
(EssentialsUiOperations.cs ``EnsureSuccess``), and the live config stays as it
was. ``config.check`` validates the live config, which a refused apply never
changes, so it stays clean afterwards.

Every profile a test saves has a unique name and is deleted in a ``finally``.
Profiles that are assigned to the server are made from the default config, so
the automatic apply that Quasar runs for an assigned profile changes nothing.

Not covered: the homes operations (test_09), ``import.check`` / ``import.apply``
(no legacy config exists in the image), ``logs.drain`` / ``logs.post`` (they
need a Discord channel).
"""

from __future__ import annotations

import contextlib
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .quasar import QuasarError, as_dict, as_list, as_str

if TYPE_CHECKING:
    from collections.abc import Callable

    from .harness import World

pytestmark = pytest.mark.e2e

# (option name, kind in the schema, value to apply). The values sit inside the
# range of the option (ServerPlugin/Config/PluginConfig.cs) and differ from the
# default; none of them changes anything the other tests look at.
FLIP_CASES = [
    ("PublicBalances", "bool", False),
    ("HomeCooldownSeconds", "int", 123),
    ("HomeEnemyDistance", "int", 321),
]
# (option name, value, fragment of the refusal): ConfigImport.cs
# ``ConfigValidator.ValidateHomes`` and Plugin.Quasar.cs ``ApplyConfig``.
REFUSED_CASES = [
    ("HomeCooldownSeconds", -5, "cooldown cannot be negative"),
    ("MaxHomesPerPlayer", -1, "home limit cannot be negative"),
    ("HomeCooldownSeconds", "not-a-number", "config payload is not valid"),
]
ADMIN_HELP_LINE = "Admin commands (use !ess admin <command>):"


def refusal_of(action: Callable[[], object]) -> str:
    """Run ``action``, which Quasar must refuse, and return the refusal text."""
    try:
        action()
    except QuasarError as error:
        return str(error)
    message = "the call was accepted but Quasar had to refuse it"
    raise AssertionError(message)


def schema_option(state: dict[str, object], name: str) -> dict[str, object]:
    """Return the schema entry of a config option."""
    schema = as_dict(state.get("schema"), "schema")
    for option in as_list(schema.get("options"), "options"):
        data = as_dict(option, "option")
        if data.get("name") == name:
            return data
    message = f"the schema has no option {name!r}"
    raise AssertionError(message)


def config_value(state: dict[str, object], name: str) -> object:
    """Return a value of the live config; names are PascalCase, case is lenient."""
    config = as_dict(state.get("config"), "config")
    if name in config:
        return config[name]
    for key, value in config.items():
        if key.lower() == name.lower():
            return value
    message = f"the config has no value {name!r}"
    raise AssertionError(message)


def profile_names(world: World) -> list[str]:
    """Return the names ``profiles.list`` reports."""
    answer = world.client.essentials("profiles.list")
    return [as_str(name, "profile name") for name in as_list(answer.get("names"))]


def assignments(answer: dict[str, object], key: str) -> dict[str, list[str]]:
    """Return ``name -> targets`` of the assignment list under ``key``."""
    found: dict[str, list[str]] = {}
    for row in as_list(answer.get(key), key):
        data = as_dict(row, "assignment")
        found[as_str(data.get("name"), "name")] = [
            as_str(target, "target") for target in as_list(data.get("targets"))
        ]
    return found


def server_row(world: World) -> dict[str, object]:
    """Return the ``servers.list`` entry of the server under test."""
    answer = world.client.essentials("servers.list")
    for row in as_list(answer.get("servers"), "servers"):
        data = as_dict(row, "server")
        if data.get("serverId") == world.server_id:
            return data
    message = f"servers.list does not name {world.server_id!r}"
    raise AssertionError(message)


def assign(world: World, name: str, *, on: bool) -> dict[str, object]:
    """Turn the automatic apply of a profile on or off for the server."""
    row = server_row(world)
    return world.client.essentials(
        "profiles.assign",
        {
            "name": name,
            "serverId": world.server_id,
            "clusterId": as_str(row.get("clusterId", ""), "clusterId"),
            "applyToServer": on,
            "applyToCluster": on,
        },
    )


def expected_target(world: World) -> str:
    """Return the assignment target of the server: its cluster, else itself."""
    cluster = as_str(server_row(world).get("clusterId", ""), "clusterId")
    return f"cluster:{cluster}" if cluster else f"server:{world.server_id}"


def delete_quietly(world: World, name: str) -> None:
    """Delete a profile; a profile that is already gone is fine."""
    with contextlib.suppress(QuasarError):
        world.client.essentials("profiles.delete", {"name": name})


def test_servers_list_contains_the_server(world: World) -> None:
    """``servers.list`` names the server with its display name and no cluster."""
    row = server_row(world)
    expect(as_str(row.get("displayName"), "displayName") != "", f"no name: {row}")
    expect_in("clusterId", row, "servers.list row")
    expect_in("clusterSlot", row, "servers.list row")


def test_state_read_has_status_schema_config_and_profiles(world: World) -> None:
    """``state.read`` answers with a status, a schema, a config and the profiles."""
    state = world.state()
    expect_equal(state.get("error", ""), "", "state.read error")
    status = as_dict(state.get("status"), "status")
    expect(status.get("success") is True, f"status: {status}")
    schema = as_dict(state.get("schema"), "schema")
    for part in ("tabs", "sections", "options"):
        expect(len(as_list(schema.get(part), part)) > 0, f"the schema has no {part}")
    tab_ids = [as_dict(tab, "tab").get("id") for tab in as_list(schema.get("tabs"))]
    expect_in("homes", tab_ids, "schema tabs")
    expect(len(as_dict(state.get("config"), "config")) > 0, "the config is empty")
    expect(isinstance(state.get("profiles"), list), "state.read has no profile list")
    expect(
        isinstance(state.get("profileAssignments"), list),
        "state.read has no profileAssignments list",
    )
    expect_equal(state.get("profilesWarning", ""), "", "profilesWarning")
    expect_equal(state.get("homesWarning", ""), "", "homesWarning")
    expect(
        as_str(state.get("backupPath"), "backupPath").endswith(".json"),
        f"unexpected backupPath {state.get('backupPath')!r}",
    )


def test_state_config_holds_the_schema_defaults(world: World) -> None:
    """After the baseline apply, every bool and int option shows its default."""
    state = world.state()
    schema = as_dict(state.get("schema"), "schema")
    checked = 0
    for raw in as_list(schema.get("options"), "options"):
        option = as_dict(raw, "option")
        if option.get("kind") not in ("bool", "int"):
            continue
        name = as_str(option.get("name"), "name")
        expect_equal(config_value(state, name), option.get("value"), f"config {name}")
        checked += 1
    expect(checked > 0, "the schema has no bool or int option")


def test_config_check_is_clean_on_the_default_config(world: World) -> None:
    """``config.check`` reports no problem for the default config."""
    answer = world.client.essentials("config.check", {"serverId": world.server_id})
    expect_equal(answer.get("problems"), [], "config.check problems")


@pytest.mark.parametrize(
    ("name", "kind", "value"),
    FLIP_CASES,
    ids=[case[0] for case in FLIP_CASES],
)
def test_config_apply_changes_a_value(
    world: World,
    default_config: dict[str, object],
    name: str,
    kind: str,
    value: object,
) -> None:
    """``config.apply`` of a changed option shows in ``state.read`` and stays clean."""
    option = schema_option(world.state(), name)
    expect_equal(option.get("kind"), kind, f"kind of {name}")
    expect(option.get("value") != value, f"{name} already defaults to {value!r}")
    config = dict(default_config)
    config[name] = value
    answer = world.client.essentials_upload(
        "config.apply", {"serverId": world.server_id}, config
    )
    expect_in("applied", as_str(answer.get("notice"), "notice"), "config.apply notice")
    expect_equal(config_value(world.state(), name), value, f"{name} after apply")
    check = world.client.essentials("config.check", {"serverId": world.server_id})
    expect_equal(check.get("problems"), [], "config.check after apply")


@pytest.mark.parametrize(
    ("name", "value", "fragment"),
    REFUSED_CASES,
    ids=["negative-cooldown", "negative-limit", "wrong-type"],
)
def test_config_apply_refuses_invalid_values(
    world: World,
    default_config: dict[str, object],
    name: str,
    value: object,
    fragment: str,
) -> None:
    """An invalid value is refused and the live config keeps its value."""
    before = config_value(world.state(), name)
    config = dict(default_config)
    config[name] = value
    text = refusal_of(lambda: world.apply_config(config))
    expect_in(fragment, text, "refusal of config.apply")
    expect_equal(config_value(world.state(), name), before, f"{name} after refusal")
    check = world.client.essentials("config.check", {"serverId": world.server_id})
    expect_equal(check.get("problems"), [], "config.check after refusal")


def test_config_apply_refuses_a_config_that_is_not_an_object(world: World) -> None:
    """A JSON array is not a config object."""
    text = refusal_of(
        lambda: world.client.essentials_upload(
            "config.apply", {"serverId": world.server_id}, [1, 2, 3]
        )
    )
    expect_in("config object is required", text, "refusal of config.apply")


def test_profile_save_list_load_delete(
    world: World, default_config: dict[str, object]
) -> None:
    """A saved profile is listed, loads with its values and goes away on delete."""
    name = world.unique("e2eprofile")
    document = dict(default_config)
    document["HomeCooldownSeconds"] = 123
    try:
        saved = world.client.essentials_upload(
            "profiles.save", {"name": name}, document
        )
        expect_in(name, as_list(saved.get("names")), "names after profiles.save")
        expect_in(name, profile_names(world), "profiles.list")
        expect_in(name, as_list(world.state().get("profiles")), "state.read profiles")

        loaded = world.client.essentials("profiles.load", {"name": name})
        config = as_dict(loaded.get("config"), "config")
        expect_equal(config.get("HomeCooldownSeconds"), 123, "loaded option")
        expect_equal(config, document, "the loaded profile")

        deleted = world.client.essentials("profiles.delete", {"name": name})
        expect_not_in(name, as_list(deleted.get("names")), "names after delete")
        expect_not_in(name, profile_names(world), "profiles.list after delete")
        text = refusal_of(
            lambda: world.client.essentials("profiles.load", {"name": name})
        )
        expect_in("No profile named", text, "profiles.load of a deleted profile")
    finally:
        delete_quietly(world, name)


def test_profile_save_overwrites_the_same_name(
    world: World, default_config: dict[str, object]
) -> None:
    """Saving a name again replaces the stored config and keeps one entry."""
    name = world.unique("e2eprofile")
    first = dict(default_config)
    first["HomeCooldownSeconds"] = 111
    second = dict(default_config)
    second["HomeCooldownSeconds"] = 222
    try:
        world.client.essentials_upload("profiles.save", {"name": name}, first)
        world.client.essentials_upload("profiles.save", {"name": name}, second)
        expect_equal(profile_names(world).count(name), 1, "entries of the profile")
        loaded = world.client.essentials("profiles.load", {"name": name})
        config = as_dict(loaded.get("config"), "config")
        expect_equal(config.get("HomeCooldownSeconds"), 222, "value after overwrite")
    finally:
        delete_quietly(world, name)


def test_profile_operations_refuse_a_missing_profile(world: World) -> None:
    """Deleting, loading or assigning a profile that does not exist is a 404."""
    name = world.unique("e2eprofile")
    for text in (
        refusal_of(lambda: world.client.essentials("profiles.delete", {"name": name})),
        refusal_of(lambda: world.client.essentials("profiles.load", {"name": name})),
        refusal_of(lambda: assign(world, name, on=True)),
    ):
        expect_in("No profile named", text, "refusal for a missing profile")


def test_profile_assignment_shows_in_state_and_is_removed(
    world: World, default_config: dict[str, object]
) -> None:
    """Assigning a profile to the server lists it everywhere; unassigning removes it."""
    name = world.unique("e2eprofile")
    other = world.unique("e2eprofile")
    target = expected_target(world)
    try:
        world.client.essentials_upload("profiles.save", {"name": name}, default_config)
        world.client.essentials_upload("profiles.save", {"name": other}, default_config)

        answer = assign(world, name, on=True)
        expect_in(target, assignments(answer, "assignments").get(name, []), "assign")
        state = world.state()
        expect_in(
            target,
            assignments(state, "profileAssignments").get(name, []),
            "state.read profileAssignments",
        )
        listed = world.client.essentials("profiles.list")
        expect_in(target, assignments(listed, "assignments").get(name, []), "list")

        # A target belongs to one profile: assigning it again moves it.
        moved = assignments(assign(world, other, on=True), "assignments")
        expect_in(target, moved.get(other, []), "target of the second profile")
        expect_not_in(name, moved, "assignments of the first profile")

        removed = assignments(assign(world, other, on=False), "assignments")
        expect_not_in(other, removed, "assignments after unassign")
        state = world.state()
        expect_not_in(
            other,
            assignments(state, "profileAssignments"),
            "state.read profileAssignments after unassign",
        )
    finally:
        for profile in (name, other):
            with contextlib.suppress(QuasarError):
                assign(world, profile, on=False)
            delete_quietly(world, profile)


def test_automation_snapshot_answers(world: World) -> None:
    """``automation.read`` answers with the command and run lists."""
    answer = world.client.essentials("automation.read", {"serverId": world.server_id})
    expect(isinstance(answer.get("commands"), list), f"no commands list: {answer}")
    expect(isinstance(answer.get("runs"), list), f"no runs list: {answer}")


def test_import_sources_answers(world: World) -> None:
    """``import.sources`` answers with a list (empty without a legacy config)."""
    answer = world.client.essentials("import.sources", {"serverId": world.server_id})
    expect(isinstance(answer.get("sources"), list), f"no sources list: {answer}")


def test_chat_console_runs_a_command(world: World) -> None:
    """Quasar's chat console returns the replies of ``!ess admin help``."""
    message = world.client.chat_command("!ess admin help", world.server_id)
    expect_in(ADMIN_HELP_LINE, message, "chat.command.run message")
    replies = world.ess("!ess admin help")
    expect_equal(message, "\n".join(replies), "chat.command.run against commands.run")


def test_chat_console_refuses_an_unknown_command(world: World) -> None:
    """An unknown command is refused with the console runner's text."""
    text = refusal_of(
        lambda: world.client.chat_command("!e2e-no-such-command", world.server_id)
    )
    expect_in("Unknown command", text, "refusal of chat.command.run")


def test_chat_console_needs_a_bang(world: World) -> None:
    """A line without ``!`` is refused before it reaches the server."""
    text = refusal_of(
        lambda: world.client.chat_command("ess admin help", world.server_id)
    )
    expect_in("A command starts with !", text, "refusal of chat.command.run")


def test_commands_run_refuses_an_unknown_command(world: World) -> None:
    """Essentials' ``commands.run`` reports a command it does not know."""
    text = refusal_of(lambda: world.ess("!e2e-no-such-command"))
    expect_in("is not a registered command", text, "refusal of commands.run")
