# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Checks for the Python tests, as plain exceptions instead of ``assert``.

Every helper raises ``AssertionError`` with a message that shows what was
compared, so a failure reads the same as a failed assertion. The helpers take
the values the test already computed.
"""

from __future__ import annotations

from typing import TYPE_CHECKING

if TYPE_CHECKING:
    from collections.abc import Container


def expect(condition: object, message: str = "check failed") -> None:
    """Fail with ``message`` unless ``condition`` is true."""
    if not condition:
        raise AssertionError(message)


def expect_equal(actual: object, expected: object, what: str = "value") -> None:
    """Fail unless ``actual == expected``."""
    if actual != expected:
        message = f"{what}: expected {expected!r}, got {actual!r}"
        raise AssertionError(message)


def expect_not_equal(
    actual: object, unexpected: object, what: str = "value"
) -> None:
    """Fail if ``actual == unexpected``."""
    if actual == unexpected:
        message = f"{what}: did not expect {unexpected!r}"
        raise AssertionError(message)


def expect_in(
    member: object, container: Container[object], what: str = "value"
) -> None:
    """Fail unless ``member in container``."""
    if member not in container:
        message = f"{what}: {member!r} not found in {container!r}"
        raise AssertionError(message)


def expect_not_in(
    member: object, container: Container[object], what: str = "value"
) -> None:
    """Fail if ``member in container``."""
    if member in container:
        message = f"{what}: {member!r} unexpectedly found in {container!r}"
        raise AssertionError(message)


def expect_startswith(text: str, prefix: str) -> None:
    """Fail unless ``text`` starts with ``prefix``."""
    if not text.startswith(prefix):
        message = f"expected text starting with {prefix!r}, got {text!r}"
        raise AssertionError(message)


def expect_endswith(text: str, suffix: str) -> None:
    """Fail unless ``text`` ends with ``suffix``."""
    if not text.endswith(suffix):
        message = f"expected text ending with {suffix!r}, got {text!r}"
        raise AssertionError(message)
