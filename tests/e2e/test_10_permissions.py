# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Permissions: promote levels, the refusal text and the config rules.

``world.as_caller`` hands a made-up non-console caller of a promote level to the
server's command dispatcher (no player connects, no character exists). The level
each command needs is read from Essentials' ``commands.list`` operation, which
reports what the dispatcher itself holds, and the matrix of (level x command)
follows from it. A caller below the level gets ``You do not have permission to
use that command.`` before the command runs (CommandDispatcher.Handle), so a
refused call changes nothing; the tests check that on balances and on the
config. The config rules (``EnableCommandPermissions``, ``PlayerPermissions``,
``GameRolePermissions``) are applied with ``config.apply`` and the baseline
restores the default config afterwards.

No command needs the Owner level in the source, so the highest level a command
asks for is Admin; the Owner caller and the console are tested as the levels
that run all of them.

Not covered: commands that need the caller's character (look-at, seated, home,
teleport), the Discord rules (they are enforced by the Quasar bot) and
``admin permissions check`` (it needs an online player).
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

from .harness import LEVELS
from .quasar import QuasarError, as_dict, as_list, as_str

if TYPE_CHECKING:
    from .harness import Identity, World

pytestmark = pytest.mark.e2e

REFUSAL = "You do not have permission to use that command."
UNKNOWN_COMMAND = "Unknown command. Try !ess help"
NO_SUCH_COMMAND = "No such command: "
ROOT = "!ess "
ADMIN_WORD = 2
STEAM_BASE = 76561198000000000
STEAM_SPAN = 1_000_000
ADMIN = LEVELS.index("Admin")
MODERATOR = LEVELS.index("Moderator")
HELP_LINE = "Admin commands (use !ess admin <command>):"


@dataclass(frozen=True)
class PermissionCase:
    """A command that is harmless to run, with the level the docs give it."""

    path: str
    line: str
    reply: str
    documented: str


PERMISSION_CASES = (
    PermissionCase(
        "!ess econ check",
        "!ess econ check {ghost}",
        "Player cannot be found!",
        "None",
    ),
    PermissionCase("!ess admin help", "!ess admin help", HELP_LINE, "Moderator"),
    PermissionCase(
        "!ess admin entities find",
        "!ess admin entities find {ghost}",
        "Found 0 entities matching",
        "SpaceMaster",
    ),
    PermissionCase(
        "!ess admin worldpcu", "!ess admin worldpcu", "Total world PCU:", "Admin"
    ),
    PermissionCase(
        "!ess admin getfacid",
        "!ess admin getfacid {tag}",
        "Error faction not found.",
        "Admin",
    ),
    PermissionCase(
        "!ess admin permissions",
        "!ess admin permissions",
        "Command permissions are",
        "Admin",
    ),
)


def _field(data: dict[str, object], name: str) -> object:
    """Return a field of a JSON object whatever the case of its name."""
    for key, value in data.items():
        if key.lower() == name:
            return value
    return None


@pytest.fixture(scope="module")
def levels(world: World) -> dict[str, int]:
    """Return the level index every command needs, from ``commands.list``."""
    answer = world.client.essentials("commands.list", {"serverId": world.server_id})
    rows = as_list(_field(answer, "commands"), "commands")
    found: dict[str, int] = {}
    for row in rows:
        data = as_dict(row, "command row")
        path = as_str(_field(data, "path"), "path")
        found[path] = LEVELS.index(as_str(_field(data, "permission"), "permission"))
    return found


def caller_of(world: World, level: str) -> Identity:
    """Create the identity a made-up caller of ``level`` runs as."""
    return world.identity(world.unique(f"perm{level.lower()}"))


def ask(world: World, caller: Identity, level: str, line: str) -> str:
    """Run ``line`` as a made-up caller of ``level`` and return its replies."""
    return "\n".join(world.as_caller(caller.identity_id, level, line))


def case_line(world: World, case: PermissionCase) -> str:
    """Fill the names a case line needs with ones nothing in the world has."""
    return case.line.format(ghost=world.unique("ghost"), tag=world.unique_tag())


def rule(subject: str, command: str, *, allowed: bool) -> dict[str, object]:
    """Return one permission rule for both command surfaces."""
    return {
        "Subject": subject,
        "Command": command,
        "Allowed": allowed,
        "Scope": "Both",
    }


def apply_rules(
    world: World,
    base: dict[str, object],
    *,
    roles: tuple[dict[str, object], ...] = (),
    players: tuple[dict[str, object], ...] = (),
    enabled: bool = True,
) -> None:
    """Apply the default config with the given rules and the master switch."""
    world.apply_config(
        {
            **base,
            "EnableCommandPermissions": enabled,
            "GameRolePermissions": list(roles),
            "PlayerPermissions": list(players),
        }
    )


# the levels the commands ask for ---------------------------------------------


def test_levels_match_the_documented_ones(levels: dict[str, int]) -> None:
    """``commands.list`` reports the level the docs give the case commands."""
    expect(
        len(levels) > len(PERMISSION_CASES),
        f"too few commands in the list: {len(levels)}",
    )
    for case in PERMISSION_CASES:
        expect_in(case.path, levels, "commands.list")
        expect_equal(LEVELS[levels[case.path]], case.documented, case.path)
    expect(
        max(levels.values()) <= ADMIN,
        "a command needs more than Admin; the module docstring says none does",
    )
    expect_in("!ess admin econ give", levels, "commands.list")
    expect_equal(LEVELS[levels["!ess admin econ give"]], "Admin", "econ give")


@pytest.mark.parametrize("level", LEVELS)
@pytest.mark.parametrize(
    "case", PERMISSION_CASES, ids=[case.path for case in PERMISSION_CASES]
)
def test_level_matrix(
    world: World, levels: dict[str, int], case: PermissionCase, level: str
) -> None:
    """A caller at or above a command's level gets its reply, below it the refusal."""
    caller = caller_of(world, level)
    text = ask(world, caller, level, case_line(world, case))
    if LEVELS.index(level) >= levels[case.path]:
        expect_in(case.reply, text, f"{level} runs {case.path}")
        expect_not_in(REFUSAL, text, f"{level} runs {case.path}")
    else:
        expect_in(REFUSAL, text, f"{level} is refused {case.path}")
        expect_not_in(case.reply, text, f"{level} is refused {case.path}")


@pytest.mark.parametrize("level", ["None", "Scripter", "Moderator", "Owner"])
def test_unknown_command_is_not_a_permission_error(world: World, level: str) -> None:
    """A command nobody registered is reported as unknown at every level."""
    caller = caller_of(world, level)
    text = ask(world, caller, level, f"!ess {world.unique('nosuch')}")
    expect_in(UNKNOWN_COMMAND, text, "reply")
    expect_not_in(REFUSAL, text, "reply")


def test_below_the_level_every_command_is_hidden(
    world: World, levels: dict[str, int]
) -> None:
    """``help <command>`` of a caller one level below says there is no such command."""
    caller = caller_of(world, "None")
    wrong = []
    for path, need in sorted(levels.items()):
        if not path.startswith(ROOT) or need == 0:
            continue
        words = path[len(ROOT) :]
        text = ask(world, caller, LEVELS[need - 1], f"!ess help {words}")
        if f"{NO_SUCH_COMMAND}{ROOT}{words}" not in text:
            wrong.append(f"{path} (needs {LEVELS[need]}): {text!r}")
    expect(not wrong, f"commands visible below their level: {wrong}")


def test_at_the_level_no_command_is_hidden(
    world: World, levels: dict[str, int]
) -> None:
    """``help <command>`` of a caller at the command's level does not hide it."""
    caller = caller_of(world, "None")
    wrong = []
    for path, need in sorted(levels.items()):
        if not path.startswith(ROOT):
            continue
        words = path[len(ROOT) :]
        text = ask(world, caller, LEVELS[need], f"!ess help {words}")
        if NO_SUCH_COMMAND in text or REFUSAL in text:
            wrong.append(f"{path} (needs {LEVELS[need]}): {text!r}")
    expect(not wrong, f"commands hidden at their own level: {wrong}")


@pytest.mark.parametrize("level", LEVELS)
def test_admin_overview_follows_the_level(
    world: World, levels: dict[str, int], level: str
) -> None:
    """``admin help`` lists the groups of commands up to the caller's own level."""
    lowest: dict[str, int] = {}
    for path, need in levels.items():
        words = path.lower().split()
        if words[:2] == ["!ess", "admin"] and len(words) > ADMIN_WORD:
            lowest[words[2]] = min(need, lowest.get(words[2], need))
    groups = {LEVELS[need] for need in lowest.values()}
    caller = caller_of(world, level)
    text = ask(world, caller, level, "!ess admin help")
    if LEVELS.index(level) < MODERATOR:
        expect_in(REFUSAL, text, "refused")
        return
    expect_in(HELP_LINE, text, "header")
    for name in LEVELS:
        shown = name in groups and LEVELS.index(name) <= LEVELS.index(level)
        expect_equal(f"{name} and above:" in text, shown, f"group {name} for {level}")


# a refused call changes nothing ------------------------------------------------


@pytest.mark.parametrize("level", LEVELS)
def test_refused_econ_give_changes_nothing(
    world: World, levels: dict[str, int], level: str
) -> None:
    """A caller below Admin cannot change an account; an Admin and above can."""
    target = world.identity(world.unique("target"), balance=1000)
    bystander = world.identity(world.unique("other"), balance=300)
    caller = caller_of(world, level)
    text = ask(
        world, caller, level, f"!ess admin econ give {target.name} 500 false false"
    )
    allowed = LEVELS.index(level) >= levels["!ess admin econ give"]
    expect_equal(world.balance_of(target.identity_id), 1500 if allowed else 1000, level)
    expect_equal(world.balance_of(bystander.identity_id), 300, "other account")
    if allowed:
        expect_in("500 credits given to 1 account(s)", text, "reply")
    else:
        expect_in(REFUSAL, text, "reply")


@pytest.mark.parametrize("level", LEVELS)
def test_refused_permissions_switch_changes_nothing(
    world: World, levels: dict[str, int], level: str
) -> None:
    """Only Admin and above can switch the rules on; below that the switch stays."""
    caller = caller_of(world, level)
    text = ask(world, caller, level, "!ess admin permissions on")
    state = world.ess_text("!ess admin permissions")
    if LEVELS.index(level) >= levels["!ess admin permissions on"]:
        expect_in("Command permissions are now on.", text, "reply")
        expect_in("Command permissions are on.", state, "state")
    else:
        expect_in(REFUSAL, text, "reply")
        expect_in("Command permissions are off.", state, "state")


# config rules ----------------------------------------------------------------


def test_rules_do_nothing_while_the_switch_is_off(
    world: World, default_config: dict[str, object]
) -> None:
    """Rules are kept but not enforced while ``EnableCommandPermissions`` is off."""
    apply_rules(
        world,
        default_config,
        roles=(rule("None", "*", allowed=False),),
        enabled=False,
    )
    caller = caller_of(world, "None")
    text = ask(world, caller, "None", f"!ess econ check {world.unique('ghost')}")
    expect_in("Player cannot be found!", text, "reply")
    expect_not_in(REFUSAL, text, "reply")


def test_role_rule_denies_one_command_to_one_level(
    world: World, default_config: dict[str, object]
) -> None:
    """A deny rule for ``None`` refuses that command to None only."""
    apply_rules(
        world,
        default_config,
        roles=(rule("None", "econ check", allowed=False),),
    )
    ghost = world.unique("ghost")
    refused = caller_of(world, "None")
    expect_in(REFUSAL, ask(world, refused, "None", f"!ess econ check {ghost}"))
    other = ask(world, refused, "None", "!ess econ top")
    expect_in("Summary of balances", other, "another command of the same level")
    higher = caller_of(world, "Moderator")
    text = ask(world, higher, "Moderator", f"!ess econ check {ghost}")
    expect_in("Player cannot be found!", text, "Moderator")
    expect_not_in(REFUSAL, text, "Moderator")
    expect_in("Player cannot be found!", world.ess_text(f"!ess econ check {ghost}"))


def test_the_switch_command_turns_enforcement_on_and_off(
    world: World, default_config: dict[str, object]
) -> None:
    """``admin permissions on`` and ``off`` start and stop the rules at run time."""
    apply_rules(
        world,
        default_config,
        roles=(rule("None", "econ check", allowed=False),),
        enabled=False,
    )
    caller = caller_of(world, "None")
    line = f"!ess econ check {world.unique('ghost')}"
    expect_not_in(REFUSAL, ask(world, caller, "None", line), "while off")
    expect_in("now on", world.ess_text("!ess admin permissions on"), "switch on")
    expect_in(REFUSAL, ask(world, caller, "None", line), "while on")
    expect_in("now off", world.ess_text("!ess admin permissions off"), "switch off")
    expect_not_in(REFUSAL, ask(world, caller, "None", line), "after off")


@pytest.mark.parametrize("subject_kind", ["name", "steam"])
def test_player_rule_names_one_caller(
    world: World, default_config: dict[str, object], subject_kind: str
) -> None:
    """A rule whose subject is a caller's name or Steam id refuses only that caller."""
    first = caller_of(world, "Admin")
    second = caller_of(world, "Admin")
    if subject_kind == "name":
        subject = f"E2E-{first.identity_id}"
    else:
        subject = str(STEAM_BASE + first.identity_id % STEAM_SPAN)
    apply_rules(
        world,
        default_config,
        players=(rule(subject, "admin worldpcu", allowed=False),),
    )
    expect_in(REFUSAL, ask(world, first, "Admin", "!ess admin worldpcu"), "first")
    text = ask(world, second, "Admin", "!ess admin worldpcu")
    expect_in("Total world PCU:", text, "second")
    expect_not_in(REFUSAL, text, "second")
    other = ask(world, first, "Admin", "!ess admin getfacid ZZZ")
    expect_in("Error faction not found.", other, "another command of the first")


def test_the_longest_matching_rule_wins(
    world: World, default_config: dict[str, object]
) -> None:
    """A deny on ``admin`` and an allow on ``admin worldpcu`` lets only that by."""
    apply_rules(
        world,
        default_config,
        roles=(
            rule("Admin", "admin", allowed=False),
            rule("Admin", "admin worldpcu", allowed=True),
        ),
    )
    caller = caller_of(world, "Admin")
    expect_in("Total world PCU:", ask(world, caller, "Admin", "!ess admin worldpcu"))
    expect_in(REFUSAL, ask(world, caller, "Admin", "!ess admin getfacid ZZZ"))
    expect_in(REFUSAL, ask(world, caller, "Admin", "!ess admin presets"))


def test_deny_wins_a_tie(world: World, default_config: dict[str, object]) -> None:
    """A player allow and a role deny of the same length: the deny applies."""
    caller = caller_of(world, "Admin")
    apply_rules(
        world,
        default_config,
        roles=(rule("Admin", "admin worldpcu", allowed=False),),
        players=(rule(f"E2E-{caller.identity_id}", "admin worldpcu", allowed=True),),
    )
    expect_in(REFUSAL, ask(world, caller, "Admin", "!ess admin worldpcu"))


@pytest.mark.parametrize(
    ("command", "line"),
    [
        ("*", "!ess econ check {ghost}"),
        ("econ *", "!ess econ check {ghost}"),
        ("econ check", "!ess econ check {ghost}"),
    ],
    ids=["everything", "branch-wildcard", "exact"],
)
def test_wildcard_rules(
    world: World, default_config: dict[str, object], command: str, line: str
) -> None:
    """``*`` and a trailing ``*`` match every command below them."""
    apply_rules(world, default_config, roles=(rule("None", command, allowed=False),))
    caller = caller_of(world, "None")
    text = ask(world, caller, "None", line.format(ghost=world.unique("ghost")))
    expect_in(REFUSAL, text, command)


def test_an_allow_rule_of_everything_is_refused(
    world: World, default_config: dict[str, object]
) -> None:
    """An Allow of ``*`` would lend every Admin command; the server refuses the config."""
    with pytest.raises(QuasarError, match="lends every command"):
        apply_rules(
            world,
            default_config,
            roles=(rule("None", "*", allowed=True),),
        )


def test_a_denied_command_changes_nothing(
    world: World, default_config: dict[str, object]
) -> None:
    """A rule that refuses an Admin command stops its effect."""
    apply_rules(
        world,
        default_config,
        roles=(rule("Admin", "admin econ give", allowed=False),),
    )
    target = world.identity(world.unique("target"), balance=1000)
    caller = caller_of(world, "Admin")
    text = ask(
        world, caller, "Admin", f"!ess admin econ give {target.name} 500 false false"
    )
    expect_in(REFUSAL, text, "reply")
    expect_equal(world.balance_of(target.identity_id), 1000, "account")
    text = ask(
        world, caller, "Admin", f"!ess admin econ take {target.name} 100 false false"
    )
    expect_in("100 credits taken from 1 account(s)", text, "take is not denied")
    expect_equal(world.balance_of(target.identity_id), 900, "after take")


def test_admin_keeps_the_permissions_commands(
    world: World, default_config: dict[str, object]
) -> None:
    """A deny on everything cannot lock an Admin out of ``admin permissions``."""
    apply_rules(world, default_config, roles=(rule("Admin", "*", allowed=False),))
    caller = caller_of(world, "Admin")
    expect_in(REFUSAL, ask(world, caller, "Admin", "!ess admin worldpcu"), "worldpcu")
    state = ask(world, caller, "Admin", "!ess admin permissions")
    expect_in("Command permissions are on.", state, "permissions")
    listing = ask(world, caller, "Admin", "!ess admin permissions list")
    expect_in("Game role 'Admin': deny '*' [Both]", listing, "list")


def test_owner_and_console_pass_every_rule(
    world: World, default_config: dict[str, object]
) -> None:
    """Rules that deny everything to every level never refuse Owner or the console."""
    roles = tuple(rule(name, "*", allowed=False) for name in LEVELS)
    owner = caller_of(world, "Owner")
    apply_rules(
        world,
        default_config,
        roles=roles,
        players=(rule(f"E2E-{owner.identity_id}", "*", allowed=False),),
    )
    text = ask(world, owner, "Owner", "!ess admin worldpcu")
    expect_in("Total world PCU:", text, "Owner")
    expect_not_in(REFUSAL, text, "Owner")
    expect_in("Total world PCU:", world.ess_text("!ess admin worldpcu"), "console")
    admin = caller_of(world, "Admin")
    expect_in(REFUSAL, ask(world, admin, "Admin", "!ess admin getfacid ZZZ"), "Admin")


def test_permission_overview_counts_the_rules(
    world: World, default_config: dict[str, object]
) -> None:
    """The console sees the switch and the rules it applied."""
    apply_rules(
        world,
        default_config,
        roles=(
            rule("None", "econ check", allowed=False),
            rule("Moderator", "admin kick", allowed=False),
        ),
        players=(rule("SomeoneElse", "home add", allowed=True),),
    )
    text = world.ess_text("!ess admin permissions")
    expect_in("Command permissions are on.", text, "state")
    expect_in("1 player rule(s), 2 game-role rule(s)", text, "counts")
    listing = world.ess_text("!ess admin permissions list")
    expect_in("Game role 'None': deny 'econ check' [Both]", listing, "role rule")
    expect_in("Player 'SomeoneElse': allow 'home add' [Both]", listing, "player rule")


# the console ---------------------------------------------------------------------


def test_the_console_runs_admin_commands(world: World) -> None:
    """The server console has Owner level and runs the Admin commands."""
    expect_in("Total world PCU:", world.ess_text("!ess admin worldpcu"), "worldpcu")
    expect_in(HELP_LINE, world.ess_text("!ess admin help"), "admin help")
    expect_in("Command permissions are", world.ess_text("!ess admin permissions"))
    target = world.identity(world.unique("target"), balance=1000)
    world.ess(f"!ess admin econ give {target.name} 250 false false")
    expect_equal(world.balance_of(target.identity_id), 1250, "console changes accounts")
