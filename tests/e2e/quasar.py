# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""A small client for Quasar's browser SDK, using only the standard library.

The runner container shares the network of the Quasar container, so every call
comes from loopback and Quasar's trusted-network bypass signs it in. A call
first fetches a session (``GET /_quasar/sdk/v1/session``), which sets the
cookies and hands out the antiforgery token; every operation then goes to
``POST /_quasar/sdk/v1/operations/<plugin id>/<operation id>`` with that token
in the header the session named. Operations of kind upload (``config.apply``,
``profiles.save``) take a second step: a ``POST`` to ``/resources/...`` returns
a transfer URL and the body is sent with ``PUT``.

Nothing here opens a window, sends input to a game or connects as a player.
"""

from __future__ import annotations

import http.client
import json
import os
from dataclasses import dataclass
from http.cookies import SimpleCookie

HOST = os.environ.get("E2E_QUASAR_HOST", "127.0.0.1")
PORT = int(os.environ.get("E2E_QUASAR_PORT", "8080"))
SERVER_ID = os.environ.get("E2E_SERVER_ID", "e2e")
CORE_PLUGIN = "quasar.core"
ESSENTIALS_PLUGIN = os.environ.get("E2E_ESSENTIALS_PLUGIN", "essentials.quasar.test")

SDK_PREFIX = "/_quasar/sdk/v1"
HEALTH_PATH = "/api/health"
HTTP_OK = 200
HTTP_UNAUTHORIZED = 401
REQUEST_TIMEOUT_SECONDS = 180.0
JSON_CONTENT_TYPE = "application/json"


class QuasarError(Exception):
    """A call that Quasar or an operation refused."""

    def __init__(self, status: int, detail: str) -> None:
        """Keep the HTTP status and the problem detail."""
        super().__init__(f"HTTP {status}: {detail}")
        self.status = status
        self.detail = detail


def as_dict(value: object, what: str = "value") -> dict[str, object]:
    """Return ``value`` as a JSON object or raise ``TypeError``."""
    if not isinstance(value, dict):
        message = f"{what}: expected a JSON object, got {value!r}"
        raise TypeError(message)
    return {str(key): item for key, item in value.items()}


def as_list(value: object, what: str = "value") -> list[object]:
    """Return ``value`` as a JSON array or raise ``TypeError``."""
    if not isinstance(value, list):
        message = f"{what}: expected a JSON array, got {value!r}"
        raise TypeError(message)
    return list(value)


def as_str(value: object, what: str = "value") -> str:
    """Return ``value`` as a string or raise ``TypeError``."""
    if not isinstance(value, str):
        message = f"{what}: expected a string, got {value!r}"
        raise TypeError(message)
    return value


def as_int(value: object, what: str = "value") -> int:
    """Return ``value`` as an integer or raise ``TypeError``."""
    if isinstance(value, bool) or not isinstance(value, int):
        message = f"{what}: expected an integer, got {value!r}"
        raise TypeError(message)
    return value


def as_float(value: object, what: str = "value") -> float:
    """Return ``value`` as a number or raise ``TypeError``."""
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        message = f"{what}: expected a number, got {value!r}"
        raise TypeError(message)
    return float(value)


def as_bool(value: object, what: str = "value") -> bool:
    """Return ``value`` as a boolean or raise ``TypeError``."""
    if not isinstance(value, bool):
        message = f"{what}: expected a boolean, got {value!r}"
        raise TypeError(message)
    return value


@dataclass(frozen=True)
class Response:
    """One HTTP answer: the status, the body and the cookies it set."""

    status: int
    body: bytes
    cookies: dict[str, str]


def _problem_detail(response: Response) -> str:
    """Return the ``detail`` of a problem document, else the raw body."""
    text = response.body.decode("utf-8", errors="replace")
    try:
        document = json.loads(text)
    except ValueError:
        return text
    if isinstance(document, dict):
        detail = document.get("detail") or document.get("title")
        if isinstance(detail, str):
            return detail
    return text


class QuasarClient:
    """One signed-in browser session against Quasar's SDK."""

    def __init__(
        self,
        host: str = HOST,
        port: int = PORT,
        timeout: float = REQUEST_TIMEOUT_SECONDS,
    ) -> None:
        """Create a client; nothing is sent until the first call."""
        self._host = host
        self._port = port
        self._timeout = timeout
        self._cookies: dict[str, str] = {}
        self._header_name = ""
        self._guard: str | None = None

    def request(
        self,
        method: str,
        path: str,
        body: bytes | None = None,
        headers: dict[str, str] | None = None,
    ) -> Response:
        """Send one request and keep the cookies the answer sets."""
        sent = dict(headers or {})
        if self._cookies:
            sent["Cookie"] = "; ".join(f"{k}={v}" for k, v in self._cookies.items())
        connection = http.client.HTTPConnection(
            self._host, self._port, timeout=self._timeout
        )
        try:
            connection.request(method, path, body=body, headers=sent)
            answer = connection.getresponse()
            data = answer.read()
            set_cookies = answer.msg.get_all("Set-Cookie") or []
            status = answer.status
        finally:
            connection.close()
        fresh: dict[str, str] = {}
        for line in set_cookies:
            jar: SimpleCookie = SimpleCookie()
            jar.load(line)
            for name, morsel in jar.items():
                fresh[name] = morsel.value
        self._cookies.update(fresh)
        return Response(status, data, fresh)

    def healthy(self) -> bool:
        """Return whether ``/api/health`` answers 200; connection errors count as no."""
        try:
            return self.request("GET", HEALTH_PATH).status == HTTP_OK
        except OSError:
            return False

    def open_session(self) -> None:
        """Fetch the antiforgery token and the cookies of a new SDK session."""
        answer = self.request("GET", f"{SDK_PREFIX}/session")
        if answer.status != HTTP_OK:
            raise QuasarError(answer.status, _problem_detail(answer))
        document = as_dict(json.loads(answer.body), "session")
        self._guard = as_str(document.get("requestToken"), "requestToken")
        self._header_name = as_str(document.get("headerName"), "headerName")

    def _guarded(self, content_type: str) -> dict[str, str]:
        """Return the headers of a protected request, opening a session when needed."""
        if self._guard is None:
            self.open_session()
        return {self._header_name: self._guard or "", "Content-Type": content_type}

    def _post(
        self, path: str, body: bytes, content_type: str, *, put: bool
    ) -> Response:
        """Send an antiforgery-protected request, once more after a new session."""
        method = "PUT" if put else "POST"
        answer = self.request(method, path, body, self._guarded(content_type))
        if answer.status == HTTP_UNAUTHORIZED:
            self.open_session()
            answer = self.request(method, path, body, self._guarded(content_type))
        return answer

    def call(
        self,
        plugin_id: str,
        operation_id: str,
        payload: dict[str, object] | None = None,
    ) -> object:
        """Run a JSON operation and return its decoded answer."""
        path = f"{SDK_PREFIX}/operations/{plugin_id}/{operation_id}"
        body = json.dumps(payload or {}).encode("utf-8")
        answer = self._post(path, body, JSON_CONTENT_TYPE, put=False)
        return self._decode(answer)

    def upload(
        self,
        plugin_id: str,
        operation_id: str,
        payload: dict[str, object],
        document: object,
    ) -> object:
        """Run an upload operation: prepare a transfer, then PUT the JSON document."""
        prepare = self._post(
            f"{SDK_PREFIX}/resources/{plugin_id}/{operation_id}",
            json.dumps(payload).encode("utf-8"),
            JSON_CONTENT_TYPE,
            put=False,
        )
        transfer = as_dict(self._decode(prepare), "transfer")
        url = as_str(transfer.get("url"), "transfer url")
        answer = self._post(
            url,
            json.dumps(document).encode("utf-8"),
            JSON_CONTENT_TYPE,
            put=True,
        )
        return self._decode(answer)

    @staticmethod
    def _decode(answer: Response) -> object:
        """Return the JSON body of a successful answer or raise ``QuasarError``."""
        if answer.status != HTTP_OK:
            raise QuasarError(answer.status, _problem_detail(answer))
        if not answer.body:
            return {}
        return json.loads(answer.body)

    def core(
        self, operation_id: str, payload: dict[str, object] | None = None
    ) -> dict[str, object]:
        """Run an operation of Quasar itself (plugin ``quasar.core``)."""
        return as_dict(self.call(CORE_PLUGIN, operation_id, payload), operation_id)

    def essentials(
        self, operation_id: str, payload: dict[str, object] | None = None
    ) -> dict[str, object]:
        """Run an operation of the Essentials Quasar plugin."""
        return as_dict(
            self.call(ESSENTIALS_PLUGIN, operation_id, payload), operation_id
        )

    def essentials_upload(
        self, operation_id: str, payload: dict[str, object], document: object
    ) -> dict[str, object]:
        """Run an upload operation of the Essentials Quasar plugin."""
        return as_dict(
            self.upload(ESSENTIALS_PLUGIN, operation_id, payload, document),
            operation_id,
        )

    def server_status(self, server_id: str = SERVER_ID) -> dict[str, object]:
        """Return Quasar's ``servers.status`` for one server."""
        return self.core("servers.status", {"uniqueName": server_id})

    def log_lines(
        self,
        kind: str,
        needle: str = "",
        lines: int = 2000,
        server_id: str = SERVER_ID,
    ) -> list[str]:
        """Return lines of the newest ``server`` or ``magnetar`` log.

        ``needle`` keeps only lines containing it, ignoring case.
        """
        payload: dict[str, object] = {
            "uniqueName": server_id,
            "lines": lines,
            "maxBytes": 65536,
        }
        if needle:
            payload["filter"] = needle
        answer = self.core(f"logs.{kind}.tail", payload)
        found = as_list(answer.get("lines"), "lines")
        return [as_str(line, "log line") for line in found]

    def run_command(self, line: str, server_id: str = SERVER_ID) -> list[str]:
        """Run a ``!`` command as the server console (Essentials ``commands.run``).

        Returns the replies the command sent before it returned. Replies sent
        later are not captured; the helper's and Essentials' commands reply
        synchronously.
        """
        answer = self.essentials(
            "commands.run", {"serverId": server_id, "command": line}
        )
        replies = as_list(answer.get("replies"), "replies")
        return [as_str(reply, "reply") for reply in replies]

    def chat_command(self, line: str, server_id: str = SERVER_ID) -> str:
        """Run a ``!`` command through ``chat.command.run``; return its text."""
        answer = self.core("chat.command.run", {"uniqueName": server_id, "text": line})
        return as_str(answer.get("message"), "message")
