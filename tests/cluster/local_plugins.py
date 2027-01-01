"""Builds Essentials and the test probe as local plugins of a cluster bench"""

from __future__ import annotations

import os
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]


def plugin(
    folder: Path, name: str, project: Path, plugin_id: str, *properties: str
) -> Path:
    """Builds a project as a local plugin: a DLL with a manifest"""
    target = folder / name
    out = folder / ".build" / name
    subprocess.run(
        ["nice", "dotnet", "build", str(project), "-c", "Release", "--nologo", "-v", "q",
         f"-p:Magnetar={os.environ['MAGNETAR_HOME']}", "-p:RunPostBuildEvent=Never", *properties, "-o", str(out)],
        check=True,
    )  # fmt: skip
    target.mkdir(parents=True, exist_ok=True)
    (target / f"{name}.dll").write_bytes((out / f"{name}.dll").read_bytes())
    (target / f"{name}.xml").write_text(
        '<?xml version="1.0"?>\n<PluginData xmlns:xsd="http://www.w3.org/2001/XMLSchema" '
        'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="GitHubPlugin">'
        f"<Id>{plugin_id}</Id><FriendlyName>{name}</FriendlyName><RepoId>CometWorks/{name}</RepoId>"
        "<Commit>0000000000000000000000000000000000000000</Commit><Runtimes>CoreCLR</Runtimes></PluginData>\n",
        encoding="utf-8",
    )
    return target


def build(folder: Path) -> list[Path]:
    """Essentials of this checkout and the test probe, built into the folder"""
    server = REPO / "ServerPlugin" / "ServerPlugin.csproj"
    essentials = plugin(
        folder, "Essentials", server, "DF09925B-6D53-41F2-899C-CA6214B5DD6F", "-p:AssemblyName=Essentials"
    )  # fmt: skip
    # The probe is a source plugin without a project: it gets one, with the references of Essentials
    project = folder / ".build" / "probe" / "EssentialsProbe.csproj"
    project.parent.mkdir(parents=True, exist_ok=True)
    tree = ET.parse(server)
    references = "".join(
        ET.tostring(item, encoding="unicode")
        for group in tree.getroot().findall("ItemGroup")
        for item in group.findall("Reference")
    )
    project.write_text(
        '<Project Sdk="Microsoft.NET.Sdk">'
        f'<Import Project="{REPO}/Directory.Build.props" />'
        "<PropertyGroup><TargetFramework>net10.0</TargetFramework><LangVersion>latest</LangVersion>"
        "<AllowUnsafeBlocks>true</AllowUnsafeBlocks><NoWarn>$(NoWarn);CS0436;CS1701;CS1702;NU1701</NoWarn>"
        "<GenerateAssemblyInfo>false</GenerateAssemblyInfo>"
        "<EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>"
        f'<Compile Include="{REPO}/tests/probe/*.cs" />{references}</ItemGroup></Project>\n',
        encoding="utf-8",
    )
    probe = plugin(
        folder, "EssentialsProbe", project, "6A1F0C3E-58B2-4D7A-9E4C-2B8D7F1E0A93"
    )
    return [essentials, probe]


class Node:
    """What links.Driver needs of a server: here a node's data folder"""

    def __init__(self, bench, name: str):
        self.name = name
        self.bench = bench
        self.data = bench.run_root / f"{name}-data"
        self.log = bench.run_root / f"{name}.log"

    def pid(self) -> int | None:
        return self.bench.cluster._node_pid(self.name)
