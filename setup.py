#!/usr/bin/env python3
# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Replace project GUIDs and rename the solution.

Requires Python 3.12 or newer.
"""

from __future__ import annotations

import os
import re
import sys
import uuid
from html import escape
from pathlib import Path
from typing import TYPE_CHECKING

if TYPE_CHECKING:
    from collections.abc import Iterator

if sys.platform == "win32":
    import winreg

DRY_RUN = False

TEMPLATE_NAME = "PluginTemplate"

PT_PROJECT_NAME = r"^([A-Z][a-z_0-9]+)+$"
RX_PROJECT_NAME = re.compile(PT_PROJECT_NAME)

PROJECT_NAMES = (
    "ClientPlugin",
    "ServerPlugin",
    "Shared",
)

# Steam app id of the Dedicated Server providing the build references
DEDICATED_APP_ID = "298740"  # Space Engineers Dedicated Server (DedicatedServer64)

# Local folder path overrides imported by Directory.Build.props, not committed
USER_PROPS = "Directory.Build.props.user"

USER_PROPS_TEMPLATE = """\
<Project>
  <PropertyGroup>
    <!-- Folder containing SpaceEngineersDedicated.exe
         (empty = auto-detect from Steam) -->
    <Dedicated64>{dedicated64}</Dedicated64>

    <!-- Magnetar installation folder, holds the launchers (empty = auto-detect) -->
    <Magnetar></Magnetar>

    <!-- Magnetar config folder to deploy the server plugin into after each build,
         usually the Magnetar subfolder of the folder above (empty = no deployment) -->
    <MagnetarData></MagnetarData>
  </PropertyGroup>
</Project>
"""

# An MSBuild property group: the opening tag, but not a self-closing one
_PROPERTY_GROUP = re.compile(r"<PropertyGroup(?:\s[^>]*)?(?<!/)>")


def _say(text: str = "") -> None:
    """Write a line to the console."""
    sys.stdout.write(text + "\n")


def _generate_guid() -> str:
    return str(uuid.uuid4())


def _replace_text_in_file(replacements: dict[str, str], path: str) -> None:
    is_project = path.endswith((".sln", ".csproj", ".shproj"))
    encoding = "utf-8-sig" if is_project else "utf-8"

    text = Path(path).read_text(encoding=encoding)

    original = text

    for k, v in replacements.items():
        text = text.replace(k, v)

    if DRY_RUN or text == original:
        return

    Path(path).write_text(text, encoding=encoding)


def _input_plugin_name() -> str:
    while True:
        plugin_name = input("Name of the plugin (in CapitalizedWords format): ")
        if not plugin_name:
            break

        if RX_PROJECT_NAME.match(plugin_name):
            break

        _say("Invalid plugin name, it must match regexp: " + PT_PROJECT_NAME)

    return plugin_name


def _input_question(prompt: str, *, default: bool | None = None) -> bool:
    while True:
        response = input(prompt).lower()

        if default is not None and len(response) == 0:
            return default

        if response in ["n", "no"]:
            return False

        if response in ["y", "yes"]:
            return True

        _say("Unknown response (Y/N)")


def _iter_paths() -> Iterator[tuple[str, str]]:
    _say("Solution:")
    for filename in (
        f"{TEMPLATE_NAME}.sln",
        f"{TEMPLATE_NAME}Client.xml",
        f"{TEMPLATE_NAME}Server.xml",
    ):
        if Path(filename).exists():
            yield filename, filename

    for project_name in PROJECT_NAMES:
        _say()
        _say(f"{project_name}:")

        for dirpath, _, filenames in os.walk(project_name):
            parts = set(Path(dirpath).parts)
            if "obj" in parts or "bin" in parts:
                continue

            for filename in filenames:
                ext = filename.rsplit(".")[-1]
                if ext in ("xml", "xaml", "cs", "sln", "csproj", "shproj"):
                    path = str(Path(dirpath) / filename)
                    yield filename, path


def _rename_project(name: str) -> None:
    replacements = {
        TEMPLATE_NAME: name,
        "A061FC6C-713E-42CD-B413-151AC8A5074C": _generate_guid().upper(),
        "FFB7FCA3-B168-43F4-8DBF-6247C0D331C8": _generate_guid().upper(),
        "C5784FE0-CF0A-4870-9DEF-7BEA8B64C01A": _generate_guid().upper(),
    }

    rename_files: list[tuple[str, str]] = []
    for filename, path in _iter_paths():
        _say(f"  {filename}")
        _replace_text_in_file(replacements, path)
        if TEMPLATE_NAME in filename:
            rename_files.append((filename, path))

    if not DRY_RUN:
        for filename, path in rename_files:
            dst_name = filename.replace(TEMPLATE_NAME, name)
            Path(path).rename(Path(path).parent / dst_name)


def _get_windows_steam_path() -> str | None:
    path: str | None = None
    if sys.platform == "win32":
        reg = winreg.ConnectRegistry(None, winreg.HKEY_LOCAL_MACHINE)
        key = winreg.OpenKey(reg, r"SOFTWARE\WOW6432Node\Valve\Steam")
        value, _ = winreg.QueryValueEx(key, "InstallPath")
        path = str(value)
    return path


def _get_linux_steam_path() -> str | None:
    candidates = []

    for env_name in ("STEAM_DIR", "STEAM_HOME"):
        env_path = os.environ.get(env_name)
        if env_path:
            candidates.append(Path(env_path).expanduser())

    home = Path.home()
    candidates.extend(
        [
            home / ".steam" / "steam",
            home / ".local" / "share" / "Steam",
            home
            / ".var"
            / "app"
            / "com.valvesoftware.Steam"
            / ".local"
            / "share"
            / "Steam",
        ]
    )

    for path in candidates:
        if (path / "steamapps" / "libraryfolders.vdf").is_file():
            return str(path)

    for path in candidates:
        if path.exists():
            return str(path)

    return None


def _get_steam_path() -> str | None:
    finder = (
        _get_windows_steam_path if sys.platform == "win32" else _get_linux_steam_path
    )
    return finder()


def _parse_valve_key_values(vdf: str) -> dict[str, object]:
    tokens = re.findall(r'"((?:\\.|[^"\\])*)"|([{}])', vdf)
    index = 0

    def decode_value(value: str) -> str:
        return value.replace(r"\\", "\\").replace(r"\"", '"')

    def read_token() -> str:
        nonlocal index
        if index >= len(tokens):
            message = "Unexpected end of Valve VDF data"
            raise ValueError(message)

        quoted, brace = tokens[index]
        index += 1
        return decode_value(quoted) if quoted else brace

    def read_object() -> dict[str, object]:
        result: dict[str, object] = {}

        while index < len(tokens):
            key = read_token()
            if key == "}":
                return result

            value = read_token()
            if value == "{":
                result[key] = read_object()
            elif value == "}":
                message = "Unexpected closing brace in Valve VDF data"
                raise ValueError(message)
            else:
                result[key] = value

        return result

    return read_object()


def _as_section(value: object, what: str) -> dict[str, object]:
    """Return the value if it is a section of Valve VDF data."""
    if not isinstance(value, dict):
        message = f"Valve VDF data: {what} is not a section"
        raise TypeError(message)
    return value


def _as_text(value: object, what: str) -> str:
    """Return the value if it is a text of Valve VDF data."""
    if not isinstance(value, str):
        message = f"Valve VDF data: {what} is not a text"
        raise TypeError(message)
    return value


def _get_install_locations(vdf_path: str, ids: list[str]) -> dict[str, str | None]:
    libraryfolders = _as_section(
        _parse_valve_key_values(Path(vdf_path).read_text(encoding="UTF-8"))[
            "libraryfolders"
        ],
        "libraryfolders",
    )

    game_drives: dict[str, str | None] = dict.fromkeys(ids)

    for folder_value in libraryfolders.values():
        folder = _as_section(folder_value, "a library folder")
        apps = _as_section(folder["apps"], "apps")
        folder_path = _as_text(folder["path"], "path")

        for game in ids:
            if game in apps:
                game_drives[game] = folder_path

    game_install: dict[str, str | None] = {}
    for game_id, drive in game_drives.items():
        if drive is None:
            game_install[game_id] = None

        else:
            path = Path(drive) / "steamapps" / f"appmanifest_{game_id}.acf"
            manifest = _parse_valve_key_values(path.read_text(encoding="UTF-8"))

            app_state = _as_section(manifest["AppState"], "AppState")
            install_dir = _as_text(app_state["installdir"], "installdir")

            game_install[game_id] = str(
                Path(drive) / "steamapps" / "common" / install_dir
            )

    return game_install


def _set_prop(text: str, name: str, value: str) -> str:
    """Set an MSBuild property, adding it to the first property group if missing."""
    element = f"<{name}>{escape(value, quote=False)}</{name}>"
    existing = re.compile(rf"<{name}\s*/>|<{name}>.*?</{name}>", re.DOTALL)

    if existing.search(text):
        return existing.sub(lambda _: element, text, count=1)

    group = _PROPERTY_GROUP.search(text)
    if group is not None:
        close = text.find("</PropertyGroup>", group.end())
        if close >= 0:
            return f"{text[:close]}  {element}\n  {text[close:]}"

    end = text.rindex("</")
    group_xml = f"  <PropertyGroup>\n    {element}\n  </PropertyGroup>\n"
    return f"{text[:end]}{group_xml}{text[end:]}"


def _update_props(server_dir: str | None = None) -> None:
    """Write the detected paths into the git-ignored local overrides file."""
    if not server_dir:
        return

    dedicated64_dir = str(Path(server_dir) / "DedicatedServer64")

    props = Path(USER_PROPS)
    if not props.is_file():
        with props.open("w", encoding="UTF-8", newline="\n") as file:
            file.write(USER_PROPS_TEMPLATE.format(dedicated64=dedicated64_dir))
        _say(f"Created {USER_PROPS}")
        return

    # Keep any other overrides the developer may have added
    text = props.read_text(encoding="UTF-8")
    props.write_text(
        _set_prop(text, "Dedicated64", dedicated64_dir),
        encoding="UTF-8",
        newline="\n",
    )
    _say(f"Updated {USER_PROPS}")


def main() -> None:
    """Run the setup."""
    if Path(f"{TEMPLATE_NAME}.sln").is_file():
        plugin_name = _input_plugin_name()

        if plugin_name:
            _rename_project(plugin_name)
        else:
            _say("Skipping project rename")

    if _input_question("Auto-detect reference locations? (Y/N) [Y]: ", default=True):
        steam_path = _get_steam_path()
        if steam_path is None:
            _say("Could not find Steam install location.")
            input("Done. (Press any key to exit)")
            return

        vdf_path = str(Path(steam_path) / "steamapps" / "libraryfolders.vdf")
        locations = _get_install_locations(vdf_path, [DEDICATED_APP_ID])

        if locations[DEDICATED_APP_ID] is not None:
            _say(f"Found Dedicated Server under {locations[DEDICATED_APP_ID]}")
        else:
            _say("Could not find Dedicated Server install location.")

        _update_props(locations[DEDICATED_APP_ID])
    else:
        _say(f"Please add the paths manually to '{USER_PROPS}'")

    input("Done. (Press any key to exit)")


if __name__ == "__main__":
    main()
