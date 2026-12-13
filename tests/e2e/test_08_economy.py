# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Economy: player and faction accounts, ``econ top``, ``econ check`` and paying.

Players are NPC identities with a bank account (``world.identity``), so every
command that skips NPCs by default gets ``false false`` (onlyOnline, excludeNpcs)
where it takes them. Factions are made with ``world.faction``. Balances are read
back from the helper's ``dump economy`` (``world.balance_of``), keyed by the
identity id for a player and by the faction id for a faction.

Space amounts such as ``5k`` or ``2m`` are not a feature of the source: the
native ``econ`` commands take a plain integer and the ``eco`` aliases take digits
with thousands separators (AmountText.cs). The tests assert exactly that.

Not covered: ``eco deposit`` and ``eco withdraw`` (they need the caller's
character), ``admin TestEconSync`` (a player caller), ``admin eco resetbalances``
and ``admin eco resetplayers`` (they would rewrite every account of the world).
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import TYPE_CHECKING

import pytest

from tests.expect import expect, expect_equal, expect_in, expect_not_in

if TYPE_CHECKING:
    from .harness import Identity, World

pytestmark = pytest.mark.e2e

PLAYER_LINE = re.compile(r"^Player: (?P<name>.+) - Balance: (?P<amount>[\d,]+)$")
FACTION_LINE = re.compile(
    r"^(?P<name>.+) - (?P<tag>[A-Z]{3}) - Balance: (?P<amount>[\d,]+)$"
)
PRIVATE = "Balances are private on this server."
NO_PLAYER = "Player cannot be found!"
NO_FACTION = "Cant find that faction"
BYSTANDER_BALANCE = 777
TOP_BALANCES = (300, 900, 100, 900)
FACTION_TOP_BALANCES = (1200, 50, 640)


@dataclass(frozen=True)
class PlayerCase:
    """One change of one player account and what it must report."""

    name: str
    verb: str
    amount: str
    start: int
    end: int
    reply: str


@dataclass(frozen=True)
class FactionCase:
    """One faction command (``{tag}`` is filled in), its result and its replies."""

    name: str
    line: str
    start: int
    end: int
    replies: tuple[str, ...]


PLAYER_CASES = (
    PlayerCase("give", "give", "1000", 5000, 6000, "1,000 credits given to 1 account"),
    PlayerCase("take", "take", "1000", 5000, 4000, "1,000 credits taken from 1 acc"),
    PlayerCase(
        "take-more-than-balance",
        "take",
        "9000",
        5000,
        0,
        "5,000 credits taken from 1 account",
    ),
    PlayerCase("set", "set", "2500", 5000, 2500, "set to 2,500 on 1 accounts"),
    PlayerCase("set-zero", "set", "0", 5000, 0, "set to 0 on 1 accounts"),
    PlayerCase("set-from-zero", "set", "42", 0, 42, "set to 42 on 1 accounts"),
    PlayerCase("reset", "reset", "", 123, 10000, "set to 10,000 on 1 accounts"),
)

FACTION_CASES = (
    FactionCase(
        "eco-give",
        "!ess admin eco give faction {tag} 2500",
        1000,
        3500,
        ("Balance Before Change : 1,000", "Balance After Change : 3,500"),
    ),
    FactionCase(
        "eco-take",
        "!ess admin eco take faction {tag} 400",
        1000,
        600,
        ("Balance Before Change : 1,000", "Balance After Change : 600"),
    ),
    FactionCase(
        "givefac",
        "!ess admin eco givefac {tag} 750",
        250,
        1000,
        ("Balance Before Change : 250", "Balance After Change : 1,000"),
    ),
    FactionCase(
        "takefac",
        "!ess admin eco takefac {tag} 250",
        1000,
        750,
        ("Balance Before Change : 1,000", "Balance After Change : 750"),
    ),
    FactionCase(
        "take-exactly-the-balance",
        "!ess admin eco take faction {tag} 1000",
        1000,
        0,
        ("Balance After Change : 0",),
    ),
    FactionCase(
        "take-more-than-balance",
        "!ess admin eco take faction {tag} 5000",
        1000,
        1000,
        ("They cant afford that.", "Current Balance : 1,000"),
    ),
    FactionCase(
        "takefac-more-than-balance",
        "!ess admin eco takefac {tag} 1500",
        1000,
        1000,
        ("They cant afford that.", "Current Balance : 1,000"),
    ),
    FactionCase(
        "resetfac",
        "!ess admin eco resetfac {tag}",
        5000,
        0,
        ("faction balance before change: 5,000", "faction balance after change: 0"),
    ),
    FactionCase(
        "give-zero",
        "!ess admin eco give faction {tag} 0",
        1000,
        1000,
        ("Amount must be positive.",),
    ),
    FactionCase(
        "give-negative",
        "!ess admin eco give faction {tag} -5",
        1000,
        1000,
        ("Amount must be positive.",),
    ),
    FactionCase(
        "give-text",
        "!ess admin eco give faction {tag} abc",
        1000,
        1000,
        ("Error parsing into number",),
    ),
    FactionCase(
        "give-suffix-k",
        "!ess admin eco give faction {tag} 5k",
        1000,
        1000,
        ("Error parsing into number",),
    ),
    FactionCase(
        "take-suffix-m",
        "!ess admin eco take faction {tag} 2m",
        1000,
        1000,
        ("Error parsing into number",),
    ),
    FactionCase(
        "unknown-type",
        "!ess admin eco give guild {tag} 10",
        1000,
        1000,
        ("Incorrect usage, example: !ess admin eco give player",),
    ),
)


def new_player(world: World, balance: int) -> Identity:
    """Create an NPC identity with a bank account holding ``balance``."""
    return world.identity(world.unique("eco"), balance=balance)


def new_faction(world: World, balance: int) -> tuple[str, int]:
    """Create a faction whose account holds ``balance``; return its tag and id."""
    founder = world.identity(world.unique("fnd"), balance=0)
    tag = world.unique_tag()
    faction_id = world.faction(tag, founder.identity_id)
    if world.balance_of(faction_id) is None:
        # The faction came without a bank account: this command creates one at zero.
        world.ess("!ess admin eco resetfactions")
    expect_equal(world.balance_of(faction_id), 0, f"new account of faction {tag}")
    if balance:
        world.ess(f"!ess admin eco givefac {tag} {balance}")
    expect_equal(world.balance_of(faction_id), balance, f"start of faction {tag}")
    return tag, faction_id


def player_lines(text: str) -> list[tuple[str, int]]:
    """Return the (name, balance) rows of a player balance report in its order."""
    rows = []
    for line in text.splitlines():
        found = PLAYER_LINE.match(line.strip())
        if found:
            amount = int(found.group("amount").replace(",", ""))
            rows.append((found.group("name"), amount))
    return rows


def faction_lines(text: str) -> list[tuple[str, int]]:
    """Return the (tag, balance) rows of a faction balance report in its order."""
    rows = []
    for line in text.splitlines():
        found = FACTION_LINE.match(line.strip())
        if found:
            amount = int(found.group("amount").replace(",", ""))
            rows.append((found.group("tag"), amount))
    return rows


# player accounts: econ give / take / set / reset ----------------------------


@pytest.mark.parametrize("target_kind", ["name", "id"])
@pytest.mark.parametrize("case", PLAYER_CASES, ids=[case.name for case in PLAYER_CASES])
def test_player_account_change(
    world: World, case: PlayerCase, target_kind: str
) -> None:
    """give, take, set and reset change one account, by name or by identity id."""
    player = new_player(world, case.start)
    bystander = new_player(world, BYSTANDER_BALANCE)
    target = player.name if target_kind == "name" else str(player.identity_id)
    words = ["!ess admin econ", case.verb, target]
    if case.amount:
        words.append(case.amount)
    words += ["false", "false"]
    text = world.ess_text(" ".join(words))
    expect_in(case.reply, text, "reply")
    expect_equal(world.balance_of(player.identity_id), case.end, "account")
    expect_equal(
        world.balance_of(bystander.identity_id), BYSTANDER_BALANCE, "other account"
    )


@pytest.mark.parametrize(
    ("command", "fragment"),
    [
        ("give {name} 100", "100 credits given to 0 account(s)"),
        ("take {name} 100", "0 credits taken from 0 account(s)"),
        ("set {name} 9", "set to 9 on 0 accounts"),
        ("reset {name}", "set to 10,000 on 0 accounts"),
    ],
    ids=["give", "take", "set", "reset"],
)
def test_player_commands_skip_npcs_by_default(
    world: World, command: str, fragment: str
) -> None:
    """Without ``false false`` the NPC identity is skipped and nothing changes."""
    player = new_player(world, 500)
    line = "!ess admin econ " + command.format(name=player.name)
    expect_in(fragment, world.ess_text(line), "reply")
    expect_equal(world.balance_of(player.identity_id), 500, "account")


def test_player_commands_unknown_player(world: World) -> None:
    """A name that is nobody changes nothing and says so."""
    ghost = world.unique("ghost")
    for verb in ("give", "take", "set"):
        expect_in(NO_PLAYER, world.ess_text(f"!ess admin econ {verb} {ghost} 10"))
    expect_in(NO_PLAYER, world.ess_text(f"!ess admin econ reset {ghost}"))


@pytest.mark.parametrize("verb", ["give", "take", "set"])
@pytest.mark.parametrize("amount", ["5k", "2m", "1.5", "abc"])
def test_player_amount_without_suffixes(world: World, verb: str, amount: str) -> None:
    """The native commands take an integer only: ``5k`` is a usage error."""
    player = new_player(world, 1000)
    text = world.ess_text(f"!ess admin econ {verb} {player.name} {amount} false false")
    expect_in("is not a valid integer for <amount>", text, "reply")
    expect_in("Usage: !ess admin econ", text, "usage")
    expect_equal(world.balance_of(player.identity_id), 1000, "account")


def test_player_all_accounts_with_star(world: World) -> None:
    """``*`` with ``excludeNpcs`` false reaches every account, mine included."""
    first = new_player(world, 100)
    second = new_player(world, 2000)
    text = world.ess_text("!ess admin econ give * 50 false false")
    expect_in("50 credits given to", text, "reply")
    expect_equal(world.balance_of(first.identity_id), 150, "first account")
    expect_equal(world.balance_of(second.identity_id), 2050, "second account")
    world.ess("!ess admin econ set * 7 false false")
    expect_equal(world.balance_of(first.identity_id), 7, "first after set")
    expect_equal(world.balance_of(second.identity_id), 7, "second after set")


def test_player_alias_amount_must_be_positive(world: World) -> None:
    """``giveplayer`` and ``takeplayer`` refuse zero and negative amounts."""
    player = new_player(world, 400)
    for verb in ("giveplayer", "takeplayer"):
        for amount in ("0", "-20"):
            text = world.ess_text(f"!ess admin eco {verb} {player.name} {amount}")
            expect_in("Amount must be positive.", text, f"{verb} {amount}")
    expect_equal(world.balance_of(player.identity_id), 400, "account")


@pytest.mark.parametrize(
    ("amount", "reply"),
    [
        ("0", "Amount must be positive."),
        ("-1", "Amount must be positive."),
        ("x1", "Error parsing into number"),
        ("5k", "Error parsing into number"),
    ],
)
def test_player_alias_give_rejects_bad_amounts(
    world: World, amount: str, reply: str
) -> None:
    """``eco give player`` validates the amount text before it touches anything."""
    player = new_player(world, 400)
    text = world.ess_text(f"!ess admin eco give player {player.name} {amount}")
    expect_in(reply, text, "reply")
    expect_equal(world.balance_of(player.identity_id), 400, "account")


def test_eco_resetplayer_sets_zero(world: World) -> None:
    """``eco resetplayer`` reports the balance before and after and sets zero."""
    player = new_player(world, 5000)
    text = world.ess_text(f"!ess admin eco resetplayer {player.name}")
    expect_in(f"{player.name} balance before change: 5,000", text, "before")
    expect_in(f"{player.name} balance after change: 0", text, "after")
    expect_equal(world.balance_of(player.identity_id), 0, "account")
    expect_in("Could not find that player.", world.ess_text(
        f"!ess admin eco resetplayer {world.unique('ghost')}"
    ))


# faction accounts -----------------------------------------------------------


@pytest.mark.parametrize(
    "case", FACTION_CASES, ids=[case.name for case in FACTION_CASES]
)
def test_faction_account_change(world: World, case: FactionCase) -> None:
    """Giving, taking and resetting a faction account, and what refuses."""
    tag, faction_id = new_faction(world, case.start)
    other_tag, other_id = new_faction(world, BYSTANDER_BALANCE)
    text = world.ess_text(case.line.format(tag=tag))
    for fragment in case.replies:
        expect_in(fragment, text, "reply")
    expect_equal(world.balance_of(faction_id), case.end, f"account of {tag}")
    expect_equal(
        world.balance_of(other_id), BYSTANDER_BALANCE, f"account of {other_tag}"
    )


@pytest.mark.parametrize("amount", ["1000", "1,000", "1.000", '"1 000"'])
def test_faction_amount_formats(world: World, amount: str) -> None:
    """Thousands separators (comma, point, space) all mean the same amount."""
    tag, faction_id = new_faction(world, 0)
    world.ess(f"!ess admin eco give faction {tag} {amount}")
    expect_equal(world.balance_of(faction_id), 1000, "after give")
    world.ess(f"!ess admin eco take faction {tag} {amount}")
    expect_equal(world.balance_of(faction_id), 0, "after take")


def test_faction_commands_unknown_tag(world: World) -> None:
    """A tag no faction has is refused by every faction command."""
    tag = world.unique_tag()
    for line in (
        f"!ess admin eco give faction {tag} 10",
        f"!ess admin eco take faction {tag} 10",
        f"!ess admin eco givefac {tag} 10",
        f"!ess admin eco takefac {tag} 10",
    ):
        expect_in(NO_FACTION, world.ess_text(line), line)
    text = world.ess_text(f"!ess admin eco resetfac {tag}")
    expect_in("Error faction not found.", text, "resetfac")
    expect_in(NO_FACTION, world.ess_text(f"!ess admin eco balance faction {tag}"))


def test_faction_reports(world: World) -> None:
    """``eco balance`` and ``econ debug account`` report a faction's balance."""
    tag, faction_id = new_faction(world, 4321)
    expect_in(
        "Faction Balance : 4,321",
        world.ess_text(f"!ess admin eco balance faction {tag}"),
        "eco balance",
    )
    expect_in(
        f"({faction_id}) balance: 4,321",
        world.ess_text(f"!ess admin econ debug account {tag}"),
        "debug account",
    )
    expect_in(
        "Incorrect usage",
        world.ess_text(f"!ess admin eco balance guild {tag}"),
        "unknown type",
    )


def test_player_reports(world: World) -> None:
    """``eco balance player`` and ``econ debug account`` report a player's balance."""
    player = new_player(world, 8765)
    expect_in(
        "balance is 8,765 credits",
        world.ess_text(f"!ess admin eco balance player {player.name}"),
        "eco balance",
    )
    expect_in(
        f"{player.name} ({player.identity_id}) balance: 8,765",
        world.ess_text(f"!ess admin econ debug account {player.name}"),
        "debug account",
    )


def test_resetfactions_zeroes_every_faction(world: World) -> None:
    """``eco resetfactions`` sets every faction account to zero, players stay."""
    player = new_player(world, 900)
    first_tag, first_id = new_faction(world, 1500)
    second_tag, second_id = new_faction(world, 20)
    text = world.ess_text("!ess admin eco resetfactions")
    expect_in("faction balance(s) reset.", text, "reply")
    expect_equal(world.balance_of(first_id), 0, f"account of {first_tag}")
    expect_equal(world.balance_of(second_id), 0, f"account of {second_tag}")
    expect_equal(world.balance_of(player.identity_id), 900, "player account")


# econ top ---------------------------------------------------------------------


def test_top_lists_players_highest_first(world: World) -> None:
    """``econ top`` sorts by balance, then by name, and matches the dump."""
    players = [new_player(world, amount) for amount in TOP_BALANCES]
    text = world.ess_text("!ess econ top false false")
    expect_in("Summary of balances across the server", text, "header")
    balances = {account.owner_id: account.balance for account in world.accounts()}
    mine = {player.name: balances[player.identity_id] for player in players}
    expected = sorted(mine.items(), key=lambda row: (-row[1], row[0].casefold()))
    listed = [row for row in player_lines(text) if row[0] in mine]
    expect_equal(listed, expected, "order and balances of my players")


def test_top_follows_changes(world: World) -> None:
    """The order of ``econ top`` changes when a balance passes another."""
    low = new_player(world, 10)
    high = new_player(world, 5000)

    def mine() -> list[str]:
        rows = player_lines(world.ess_text("!ess econ top false false"))
        return [name for name, _ in rows if name in {low.name, high.name}]

    expect_equal(mine(), [high.name, low.name], "before")
    world.ess(f"!ess admin econ set {low.name} 9000 false false")
    expect_equal(mine(), [low.name, high.name], "after")


def test_top_skips_npcs_by_default(world: World) -> None:
    """With the defaults the NPC identities of the helper are not listed."""
    players = [new_player(world, amount) for amount in (10, 20)]
    text = world.ess_text("!ess econ top")
    for player in players:
        expect_not_in(player.name, text, "default report")


def test_admin_top_limit(world: World) -> None:
    """``admin eco top`` needs a positive limit; factions are listed on request."""
    expect_in(
        "Limit must be greater than 0.", world.ess_text("!ess admin eco top 0"), "zero"
    )
    expect_in(
        "Limit must be greater than 0.", world.ess_text("!ess admin eco top -3"), "neg"
    )
    expect_in("Top 5 player balances", world.ess_text("!ess admin eco top 5"), "header")
    expect_in(
        "Top 5 faction balances",
        world.ess_text("!ess admin eco top 5 true"),
        "faction header",
    )


def test_admin_top_lists_factions_highest_first(world: World) -> None:
    """``admin eco top <n> true`` sorts faction accounts highest to lowest."""
    made = [new_faction(world, amount) for amount in FACTION_TOP_BALANCES]
    text = world.ess_text("!ess admin eco top 50 true")
    balances = {account.owner_id: account.balance for account in world.accounts()}
    mine = {tag: balances[faction_id] for tag, faction_id in made}
    expected = sorted(mine.items(), key=lambda row: (-row[1], row[0].casefold()))
    listed = [row for row in faction_lines(text) if row[0] in mine]
    expect_equal(listed, expected, "order and balances of my factions")


def test_admin_top_limit_cuts_the_faction_list(world: World) -> None:
    """A limit of one lists only the richest faction."""
    made = [new_faction(world, amount) for amount in FACTION_TOP_BALANCES]
    rows = faction_lines(world.ess_text("!ess admin eco top 1 true"))
    expect_equal(len(rows), 1, "listed factions")
    richest = max(FACTION_TOP_BALANCES)
    expect(
        rows[0][1] >= richest,
        f"first row {rows[0]} is not at least the richest of {made}",
    )


# econ check -------------------------------------------------------------------


@pytest.mark.parametrize("target_kind", ["name", "id"])
def test_check_reports_the_balance(world: World, target_kind: str) -> None:
    """``econ check`` names the player and the balance, by name or identity id."""
    player = new_player(world, 31415)
    target = player.name if target_kind == "name" else str(player.identity_id)
    text = world.ess_text(f"!ess econ check {target}")
    expect_in(f"{player.name}'s balance is 31,415 credits", text, "reply")
    world.ess(f"!ess admin econ give {player.name} 585 false false")
    text = world.ess_text(f"!ess econ check {target}")
    expect_in("balance is 32,000 credits", text, "after give")


def test_check_unknown_player(world: World) -> None:
    """``econ check`` of nobody says so."""
    expect_in(NO_PLAYER, world.ess_text(f"!ess econ check {world.unique('ghost')}"))


# private balances -----------------------------------------------------------


def test_balances_are_public_by_default(world: World) -> None:
    """A caller without a rank sees the report and other players' balances."""
    viewer = new_player(world, 10)
    other = new_player(world, 2468)
    top = "\n".join(world.as_caller(viewer.identity_id, "None", "!ess econ top"))
    expect_not_in(PRIVATE, top, "top")
    check = "\n".join(
        world.as_caller(viewer.identity_id, "None", f"!ess econ check {other.name}")
    )
    expect_in("balance is 2,468 credits", check, "check")


def test_private_balances_hide_other_players(
    world: World, default_config: dict[str, object]
) -> None:
    """With ``PublicBalances`` off a rank-less caller sees only their own balance."""
    viewer = new_player(world, 10)
    other = new_player(world, 2468)
    world.apply_config({**default_config, "PublicBalances": False})
    top = "\n".join(world.as_caller(viewer.identity_id, "None", "!ess econ top"))
    expect_in(PRIVATE, top, "top")
    other_check = world.as_caller(
        viewer.identity_id, "None", f"!ess econ check {other.name}"
    )
    expect_in(PRIVATE, "\n".join(other_check), "other player")
    expect_not_in("2,468", "\n".join(other_check), "other player's number")
    own = world.as_caller(viewer.identity_id, "None", f"!ess econ check {viewer.name}")
    expect_in("balance is 10 credits", "\n".join(own), "own balance")
    console = world.ess_text(f"!ess econ check {other.name}")
    expect_in("balance is 2,468 credits", console, "console")
    expect_in("Summary of balances", world.ess_text("!ess econ top"), "console top")


# paying -----------------------------------------------------------------------


def test_pay_player(world: World) -> None:
    """``eco pay player`` moves credits from the caller to the target."""
    payer = new_player(world, 1000)
    target = new_player(world, 50)
    replies = world.as_caller(
        payer.identity_id, "None", f"!ess eco pay player {target.name} 300"
    )
    expect_in(f"Sent 300 credits to {target.name}.", "\n".join(replies), "reply")
    expect_equal(world.balance_of(payer.identity_id), 700, "payer")
    expect_equal(world.balance_of(target.identity_id), 350, "target")


def test_pay_faction(world: World) -> None:
    """``eco pay faction`` moves credits from the caller to the faction account."""
    payer = new_player(world, 1000)
    tag, faction_id = new_faction(world, 100)
    replies = world.as_caller(
        payer.identity_id, "None", f"!ess eco pay faction {tag} 250"
    )
    expect_in("Sent 250 credits to", "\n".join(replies), "reply")
    expect_equal(world.balance_of(payer.identity_id), 750, "payer")
    expect_equal(world.balance_of(faction_id), 350, f"account of {tag}")


def test_pay_more_than_the_balance(world: World) -> None:
    """A payment above the balance is refused with the shortfall."""
    payer = new_player(world, 500)
    target = new_player(world, 50)
    replies = world.as_caller(
        payer.identity_id, "None", f"!ess eco pay player {target.name} 1,200"
    )
    expect_in("Sorry, but you are short 700 credits!", "\n".join(replies), "reply")
    expect_equal(world.balance_of(payer.identity_id), 500, "payer")
    expect_equal(world.balance_of(target.identity_id), 50, "target")


@pytest.mark.parametrize(
    ("amount", "reply"),
    [("0", "Amount must be positive."), ("-4", "Amount must be positive.")],
)
def test_pay_needs_a_positive_amount(world: World, amount: str, reply: str) -> None:
    """Zero and negative payments are refused before any account is read."""
    payer = new_player(world, 500)
    target = new_player(world, 50)
    replies = world.as_caller(
        payer.identity_id, "None", f"!ess eco pay player {target.name} {amount}"
    )
    expect_in(reply, "\n".join(replies), "reply")
    expect_equal(world.balance_of(payer.identity_id), 500, "payer")
    expect_equal(world.balance_of(target.identity_id), 50, "target")


def test_pay_to_nobody_and_to_self(world: World) -> None:
    """Unknown targets and paying oneself change nothing."""
    payer = new_player(world, 500)
    line = f"!ess eco pay player {world.unique('ghost')} 10"
    expect_in("Cant find that player", "\n".join(
        world.as_caller(payer.identity_id, "None", line)
    ))
    line = f"!ess eco pay faction {world.unique_tag()} 10"
    expect_in(NO_FACTION, "\n".join(world.as_caller(payer.identity_id, "None", line)))
    line = f"!ess eco pay player {payer.name} 10"
    expect_in("You cannot pay yourself!", "\n".join(
        world.as_caller(payer.identity_id, "None", line)
    ))
    expect_equal(world.balance_of(payer.identity_id), 500, "payer")


def test_pay_is_for_players_only(world: World) -> None:
    """The console has no account to pay from."""
    target = new_player(world, 50)
    text = world.ess_text(f"!ess eco pay player {target.name} 10")
    expect_in("Only players can use this command", text, "reply")
    expect_equal(world.balance_of(target.identity_id), 50, "target")
