#!/usr/bin/env python3
"""Essentials on a managed cluster: staged, non-default settings must not cost the nodes their admission (SE-2034).

    managed_rig.py LABEL ESSENTIALS_DIR [--lead S] [--gap S] [--auto-commands FILE] [--keep]

Sets up an isolated Quasar with a two node Empty World cluster whose only profile plugin is Essentials, compiled by
Quasar from ESSENTIALS_DIR as a dev folder. Before the first start it stages a Scheduled auto command (the daily
"Network outage warning" of the Octahedron cluster) with its time of day moved --lead seconds ahead, so the nodes'
canonical configuration differs from the plugin's defaults. Then it starts the cluster and watches it until the
auto command has run. It prints one PASS or FAILED line per check and RESULT last; the exit code is 0 on a pass.

A build that reads data/Essentials.cfg instead of the canonical values fails: every node reports
configuration_drift, the registry closes it right after it serves, and no auto command starts.

LABEL names the run: its Quasar data is ES_MANAGED_HOME/root-LABEL, removed and made again on each run and kept
after it for the logs (--keep also leaves the cluster running). README.md next to this file lists the kit.
"""

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import time
import uuid
from datetime import datetime, timedelta
from pathlib import Path

ap = argparse.ArgumentParser()
ap.add_argument("label")
ap.add_argument(
    "essentials",
    type=Path,
    help="Essentials working copy to run, the folder with Essentials.xml",
)
ap.add_argument(
    "--lead",
    type=int,
    default=240,
    help="seconds from staging to the auto command's time of day",
)
ap.add_argument(
    "--gap", type=int, default=20, help="longest delay between two steps, in seconds"
)
ap.add_argument(
    "--auto-commands",
    type=Path,
    help="JSON list of auto commands to stage instead of the built-in one",
)
ap.add_argument(
    "--keep",
    action="store_true",
    help="leave Quasar and the cluster running at the end",
)
args = ap.parse_args()

HOME = Path(
    os.environ.get("ES_MANAGED_HOME", Path.home() / ".se-test/essentials-managed")
).expanduser()
KIT = HOME / "kit"
WEB = HOME / "web/Quasar"
DS = HOME / "ds"
ROOT = HOME / f"root-{args.label}"
SLOT = int(os.environ.get("ES_SLOT") or (HOME / "slot").read_text())
PORT = 25000 + 10 * SLOT + 5
PLAYER = 38000 + 10 * SLOT
URL = f"http://127.0.0.1:{PORT}"
API = URL + "/api/v1/clusters"
CID = "essmanaged"
UNIT = "essentials-managed-rig"
UNIT_FILE = Path.home() / f".config/systemd/user/{UNIT}.service"
CONCEALMENT_ID = "C88741F0-0AA5-4263-BD78-5D21467A84D3"
ESSENTIALS_ID = "DF09925B-6D53-41F2-899C-CA6214B5DD6F"
NAME = "Network outage warning"
TEXT = "In 5 minutes: 2 minutes of network outage on server side every day at 4am CET."
STARTED = f"Auto command '{NAME}' started (Scheduled)"

checks = []


def log(*a):
    print(time.strftime("%H:%M:%SZ", time.gmtime()), *a, flush=True)


def check(label, passed, detail=""):
    checks.append((label, bool(passed), detail))
    log(
        ("PASS " if passed else "FAILED: ")
        + label
        + (f" - {detail}" if detail and not passed else "")
    )


def sh(cmd, timeout=3700, check=True):
    p = subprocess.run(
        cmd, check=False, shell=True, capture_output=True, text=True, timeout=timeout
    )
    if check and p.returncode:
        raise RuntimeError(f"{cmd[:200]}: {p.stdout[-500:]} {p.stderr[-500:]}")
    return p.stdout


def wait(desc, test, timeout, interval=2):
    t0 = time.time()
    while time.time() - t0 < timeout:
        if test():
            log(f"{desc}: {round(time.time() - t0)} s")
            return True
        time.sleep(interval)
    log(f"timeout waiting for {desc}")
    return False


def api(path, timeout=10):
    try:
        return json.loads(sh(f"curl -s -m {timeout} {API}{path}", check=False))["data"]
    except Exception:  # noqa: BLE001 -- a slow or refused API answer means "not yet"
        return None


def cli(command):
    return sh(f"{WEB}/Quasar cluster {command} --url {URL}", check=False)


def lifecycle():
    return api(f"/{CID}/lifecycle") or {}


def outage_warning():
    """The Octahedron cluster's daily warning (worlds octahedron/config/essentials.cfg), as Quasar stages it."""

    def step(action, delay="00:00:00", font="Default", ms=0):
        return {
            "delay": delay,
            "action": action,
            "command": TEXT,
            "notifyFont": font,
            "notifyDurationMs": ms,
            "shellTimeoutSeconds": 0,
        }

    return [
        {
            "name": NAME,
            "trigger": "Scheduled",
            "compare": "LessThan",
            "interval": "03:55:00",
            "dayOfWeek": "All",
            "triggerRatio": 0.0,
            "triggerCount": 0.0,
            "steps": [
                step("Announce"),
                step("Notify", "00:04:00", "Red", 15000),
                step("Announce"),
                step("Notify", font="Red", ms=15000),
            ],
        }
    ]


def seconds(span):
    h, m, s = map(int, span.split(":"))
    return 3600 * h + 60 * m + s


def scheduled(commands, fire):
    """The first command at the time of day fire, no step waiting longer than --gap. Returns the steps' total wait."""
    commands[0]["interval"] = fire.strftime("%H:%M:%S")
    total = 0
    for command in commands:
        for step in command.get("steps") or []:
            delay = min(seconds(step.get("delay") or "00:00:00"), args.gap)
            step["delay"] = str(timedelta(seconds=delay)).zfill(8)
            total += delay
    return total


def down():
    if api("") is not None and lifecycle().get("goal") == "On":
        cli(f"goal {CID} Off --idempotency-key {CID}-off-{uuid.uuid4().hex[:8]} --wait")
        wait("Down", lambda: lifecycle().get("clusterPhase") == "Down", 300)
    sh(f"systemctl --user stop {UNIT}", check=False)
    me = os.getpid()
    for sig in (15, 9):
        left = []
        for pid in filter(str.isdigit, os.listdir("/proc")):
            try:
                command = (
                    Path(f"/proc/{pid}/cmdline").read_text().replace("\0", " ").strip()
                )
                environ = Path(f"/proc/{pid}/environ").read_text()
            except OSError:
                continue
            if int(pid) == me or "managed_rig.py" in command:
                continue
            if (
                f"QUASAR_INSTALL_DIR={HOME}/root-" in environ
                or f"{HOME}/root-" in command
            ):
                left.append(int(pid))
        if not left:
            break
        log(f"signal {sig} to {len(left)} processes left of the rig")
        for pid in left:
            try:
                os.kill(pid, sig)
            except OSError:
                pass
        time.sleep(10)


def core_plugins():
    """The plugins every cluster node loads, from local checkouts in kit/core instead of GitHub"""
    data_files = {
        "linux-compat": "ServerPlugin/ServerPlugin.xml",
        "dotnet-compat": "ServerPlugin/ServerPlugin.xml",
        "error-reporting": "ErrorReportingServer.xml",
        "direct-transport": "DirectTransportServer.xml",
        "concealment": "Concealment.xml",
    }
    return [
        {
            "name": name,
            "folderPath": str(KIT / "core" / name),
            "dataFile": data_file,
            "pluginId": CONCEALMENT_ID if name == "concealment" else name,
            "debugBuild": False,
        }
        for name, data_file in data_files.items()
        if (KIT / "core" / name).is_dir()
    ]


def up():
    (ROOT / "Updates").mkdir(parents=True)
    # Quasar 1.5 and later refuse to start without the 1.4.1 migration receipt, on a new install too
    (ROOT / "Updates/migration-1.4.1.json").write_text(
        '{"version": "1.4.1", "healthyAtUtc": "2026-11-03T00:00:00Z"}'
    )
    (ROOT / "appsettings.json").write_text(
        json.dumps({"Quasar": {"Host": "127.0.0.1", "Port": PORT}}) + "\n"
    )
    (ROOT / "dev-folders.json").write_text(
        json.dumps(
            [
                {
                    "name": "Essentials",
                    "folderPath": str(args.essentials.resolve()),
                    "dataFile": "Essentials.xml",
                    "pluginId": ESSENTIALS_ID,
                    "debugBuild": False,
                }
            ]
            + core_plugins()
        )
    )
    template = ROOT / "WorldTemplates" / CID
    (template / "World").mkdir(parents=True)
    for name in ("Sandbox.sbc", "Sandbox_config.sbc", "SANDBOX_0_0_0_.sbs"):
        shutil.copy2(
            DS / "Content/CustomWorlds/Empty World" / name, template / "World" / name
        )
    (template / "template.json").write_text(
        json.dumps(
            {
                "worldTemplateId": CID,
                "name": CID,
                "description": "",
                "updatedAtUtc": "2026-11-28T00:00:00Z",
            }
        )
    )
    profile = json.loads((KIT / "base-profile.json").read_text())
    profile.update(
        configProfileId=CID,
        sourceWorldTemplateId=CID,
        name=CID,
        description="Essentials managed rig",
    )
    profile.update(
        mods=[],
        plugins=[
            {
                "pluginId": ESSENTIALS_ID,
                "displayName": "Essentials",
                "selectedVersion": "",
            }
        ],
    )
    (ROOT / "ConfigProfiles" / CID).mkdir(parents=True)
    (ROOT / "ConfigProfiles" / CID / "profile.json").write_text(
        json.dumps(profile, indent=2)
    )

    env = {
        "QUASAR_INSTALL_DIR": ROOT,
        "QUASAR_OPEN_BROWSER_ON_START": "false",
        "QUASAR_WEB_HOST": "127.0.0.1",
        "QUASAR_WEB_PORT": PORT,
        "QUASAR_HOST_BINARY": WEB / "Host/Quasar.Host",
        "QUASAR_UPDATES_AUTO_STAGE_WEB": "false",
        "QUASAR_UPDATES_AUTO_APPLY": "false",
        "QUASAR_UPDATES_AUTO_UPDATE_UI_PLUGINS": "false",
        "QUASAR_DS_INSTALL_DIR": DS,
        "QUASAR_DS_LAUNCH_UPDATE_MODE": "Skip",
        "QUASAR_CLUSTER_ARCHIVE_URL": f"file://{max(KIT.glob('ClusterForLinux-*.tar.gz'))}",
        "QUASAR_CLUSTER_TEST_DIRECT_LISTEN": f"127.0.0.1:{PLAYER + 270}",
        "QUASAR_CLUSTER_TEST_DISABLE_STEAM": "true",
        "QUASAR_CONSOLE_LOGGING": "true",
    }
    if magnetar := sorted(KIT.glob("MagnetarForLinux-*.7z")):
        env |= {
            "QUASAR_MAGNETAR_ARCHIVE_URL": f"file://{magnetar[-1]}",
            "QUASAR_UPDATES_ENABLED": "false",
            "HTTPS_PROXY": "http://127.0.0.1:9",  # Closed: a download fails
            "https_proxy": "http://127.0.0.1:9",
            # Quasar stages Magnetar's Workshop mod with SteamCMD
            "NO_PROXY": "127.0.0.1,localhost,.steampowered.com,.steamstatic.com,"
            ".steamcontent.com,.steamserver.net,steamcdn-a.akamaihd.net",
        }
    UNIT_FILE.parent.mkdir(parents=True, exist_ok=True)
    UNIT_FILE.write_text(
        "[Unit]\nDescription=Essentials managed cluster rig\n\n[Service]\nType=simple\n"
        f"WorkingDirectory={WEB}\nExecStart={WEB}/Quasar serve --service\nRestart=no\nKillMode=process\n"
        + "".join(f'Environment="{k}={v}"\n' for k, v in env.items())
    )
    sh("systemctl --user daemon-reload")
    sh(f"systemctl --user start {UNIT}")
    if not wait("Quasar up", lambda: api("") is not None, 300):
        raise RuntimeError(f"Quasar did not come up; journalctl --user -u {UNIT}")
    # The local Host starts when the Hosts page asks for it; a setup on a stopped Host fails
    sh(f"curl -s -o /dev/null {URL}/hosts", check=False)
    wait(
        "local Host",
        lambda: '"connected":true'
        in sh(f"curl -s {URL}/api/v1/host-enrollment", check=False),
        300,
    )


def setup():
    plugins = f"curl -s {URL}/api/v1/config-profiles/{CID}/plugins"
    wait("profile loaded", lambda: '"data":[' in sh(plugins, check=False), 60, 1)
    time.sleep(3)
    body = {
        "uniqueName": CID,
        "displayName": CID,
        "worldTemplateId": CID,
        "configProfileId": CID,
        "gatewayHost": "local",
        "playerPort": PLAYER,
        "machines": [{"hostId": "local", "regularNodes": 2}],
        "hotSpares": 0,
        "defaultPlugins": False,
    }
    t0 = time.time()
    for _ in range(3):
        out = sh(
            f"curl -s -m 3600 -X POST {API}/setup -H 'Content-Type: application/json' "
            f"-H 'Idempotency-Key: setup-{args.label}-{uuid.uuid4().hex[:8]}' -d '{json.dumps(body)}'",
            check=False,
        )
        if "Cannot reach Host executor" not in out:
            break
        time.sleep(10)
    status = ROOT / f"ClusterSetup/{CID}/status.json"
    phase = json.loads(status.read_text()).get("phase") if status.exists() else None
    log(f"setup: {phase} in {time.time() - t0:.0f} s")
    if phase != "Ready to start":
        raise RuntimeError(f"setup: {out[:600]}")


def stage(commands):
    """Stages the auto commands over the prepared values of Essentials. Returns the deployment to apply."""
    spec = json.loads(
        json.loads((ROOT / f"Clusters/{CID}/cluster.json").read_text())["preparation"][
            "specificationJson"
        ]
    )
    plugin = spec["pluginConfigurations"][ESSENTIALS_ID]
    values = plugin["configuration"]["values"] | {"autoCommands": commands}
    body = json.dumps(
        {
            "pluginId": ESSENTIALS_ID,
            "configType": plugin["configType"],
            "values": values,
        }
    )
    (ROOT / "staged.json").write_text(body)
    out = sh(
        f"curl -sS -m 3600 -X POST -H 'Content-Type: application/json' -H 'Idempotency-Key: stage-{uuid.uuid4().hex[:8]}' "
        f"--data @{ROOT}/staged.json {API}/{CID}/plugin-configuration-preparation"
    )
    operation = (json.loads(out) if out else {}).get("data") or {}
    if operation.get("state") != "Succeeded":
        raise RuntimeError(f"plugin-configuration-preparation: {out[:600]}")
    return operation["result"]


def update(deployment):
    """Applies the staged deployment and gives the cluster the goal On, without waiting for it to serve."""
    (ROOT / "update.json").write_text(
        json.dumps({"id": str(uuid.uuid4()), "deployment": deployment})
    )
    out = cli(
        f"update {CID} {ROOT}/update.json --idempotency-key {CID}-update-{uuid.uuid4().hex[:8]}"
    )
    if '"state":"Succeeded"' not in out:
        raise RuntimeError(f"cluster update: {out[:600]}")
    phase = lambda: (
        re.search(r'"phase":"(\w+)"', cli(f"update-status {CID}")) or [None, None]
    )[1]
    wait("the update", lambda: phase() in ("Complete", "Failed", "Abandoned"), 900)
    if phase() != "Complete":
        raise RuntimeError(f"cluster update: {cli(f'update-status {CID}')[:600]}")
    for _ in range(
        10
    ):  # a start right after an activation can answer cluster_start_unavailable
        if lifecycle().get("goal") == "On":
            return
        out = cli(f"goal {CID} On --idempotency-key {CID}-on-{uuid.uuid4().hex[:8]}")
        time.sleep(3)
    raise RuntimeError(f"goal On: {out[:600]}")


def runtime():
    return next(iter((ROOT / "LocalHost/state/conversions").glob("*/runtime")), None)


def node_dirs():
    return sorted(
        p.parent.parent for p in runtime().glob("nodes/*/config/canonical.json")
    )


def text_of(folder, *patterns):
    """The logs under folder, or the files matching patterns"""
    return "".join(
        p.read_text(errors="replace")
        for pattern in patterns or ("*.log",)
        for p in folder.rglob(pattern)
        if p.is_file()
    )


def node_name(node):
    """world-authority, local-node-0, ...: the node's slot"""
    return json.loads((node / "config/.quasar-config.json").read_text())["slotKey"]


def essentials_build(node):
    """The commit and sha256 of the Essentials build the node runs"""
    folder = node / f"config/Local/{ESSENTIALS_ID}"
    commit = re.search(r"<Commit>(\w+)", (folder / "source-metadata.xml").read_text())
    digest = hashlib.sha256((folder / f"{ESSENTIALS_ID}.dll").read_bytes()).hexdigest()
    return f"{commit[1][:7] if commit else '?'} sha256 {digest[:12]}"


def main():
    down()
    shutil.rmtree(ROOT, ignore_errors=True)
    up()
    setup()

    commands = (
        json.loads(args.auto_commands.read_text())
        if args.auto_commands
        else outage_warning()
    )
    fire = (datetime.now() + timedelta(seconds=args.lead)).replace(microsecond=0)
    steps_wait = scheduled(commands, fire)
    end = fire + timedelta(seconds=steps_wait + 20)
    log(
        f"staging '{commands[0]['name']}' for {fire:%H:%M:%S} local time, watching until {end:%H:%M:%S}"
    )
    update(stage(commands))

    # Lifecycle transitions from the start to the end of the watch
    seen, serving_at, left_at, last = [], None, None, None
    while datetime.now() < end or (
        serving_at is None and datetime.now() < fire + timedelta(seconds=600)
    ):
        phase = lifecycle().get("clusterPhase")
        if phase and phase != last:
            seen.append(f"{datetime.now():%H:%M:%S} {phase}")
            log(f"cluster phase: {phase}")
            if phase == "Serving" and serving_at is None:
                serving_at = datetime.now()
            elif serving_at and left_at is None and phase != "Serving":
                left_at = datetime.now()
            last = phase
        if serving_at is None and datetime.now() > fire:
            break
        time.sleep(1)
    registry = json.dumps(api(f"/{CID}/nodes") or [])
    (ROOT / "nodes-at-end.json").write_text(registry)

    nodes = node_dirs()
    names = {node: node_name(node) for node in nodes}
    builds = {essentials_build(node) for node in nodes}
    log(f"nodes: {', '.join(sorted(names.values()))}; Essentials {', '.join(builds)}")

    staged = 0
    for node in nodes:
        for plugin in json.loads((node / "config/canonical.json").read_text())[
            "plugins"
        ]:
            if plugin["id"].upper() == ESSENTIALS_ID:
                held = plugin["configuration"]["values"].get("autoCommands") or []
                staged += bool(held) and held[0].get("name") == commands[0]["name"]
    check(
        f"SETUP: the canonical configuration of all {len(nodes)} nodes holds the staged auto command",
        nodes and staged == len(nodes),
        f"{staged} of {len(nodes)}",
    )
    check("the cluster reached Serving", serving_at, "; ".join(seen))
    check(
        "SETUP: it served before the auto command's time",
        serving_at and serving_at < fire,
        f"Serving {serving_at}, fire {fire}",
    )
    watched = (
        f"{(end - serving_at).total_seconds():.0f} s" if serving_at else "not at all"
    )
    check(
        f"it stayed Serving to the end of the watch ({watched})",
        serving_at and not left_at and last == "Serving",
        "; ".join(seen),
    )

    everything = text_of(runtime(), "*.log", "*.json") if runtime() else ""
    drift = sorted(
        set(re.findall(r"configuration_drift[^\"\\\n]{0,120}", everything + registry))
    )
    check(
        "no configuration_drift in the registry, the Gateway's or the nodes' logs",
        not drift,
        f"{len(drift)} distinct: {drift[:2]}",
    )
    for node in sorted(nodes, key=names.get):
        own_file = text_of(node).count("Essentials: Writing default configuration file")
        check(
            f"{names[node]}: Essentials took the staged values, it wrote no Essentials.cfg of its own",
            not own_file,
            f"{own_file} times",
        )
        drifted = text_of(node).count("The settings are no longer the ones")
        check(
            f"{names[node]}: Essentials kept the staged values",
            not drifted,
            f"{drifted} failed saves",
        )
        started = text_of(node).count(STARTED)
        check(
            f"{names[node]}: Essentials started the auto command once",
            started == 1,
            f"{started} times",
        )


try:
    main()
# A broken setup is a failed run, with the lines so far
except Exception as error:  # noqa: BLE001
    check("the run completed", False, str(error))
finally:
    if not args.keep:
        down()
passed = sum(ok for _, ok, _ in checks)
print()
for label, ok, detail in checks:
    print(
        ("PASS " if ok else "FAILED: ")
        + label
        + ("" if ok or not detail else f" - {detail}")
    )
print(
    f"RESULT: {'PASS' if passed == len(checks) else 'FAIL'} ({passed}/{len(checks)} checks)"
)
sys.exit(0 if passed == len(checks) else 1)
