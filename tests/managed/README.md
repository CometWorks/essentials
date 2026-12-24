# Essentials on a managed cluster

`managed_rig.py` checks that a Quasar cluster can run Essentials with settings off its defaults.
On such a cluster the settings don't come from `Essentials.cfg` in the server's data folder.
The cluster hands every node one approved set of values, and each node proves that its plugins
run on exactly those. A plugin that loads something else is reported as `configuration_drift`,
and the cluster's registry closes the node.

The rig sets up its own Quasar with a two node Empty World cluster, stages a Scheduled auto
command a few minutes ahead, starts the cluster and waits for the command to run. It passes when
the cluster serves and keeps serving, no node reports drift, and every node started the command
once. A run takes about ten minutes, most of it Quasar's cluster setup.

```bash
ES_MANAGED_HOME=~/.se-test/essentials-managed python3 tests/managed/managed_rig.py after /path/to/essentials
```

The second argument is the Essentials working copy to test. Quasar compiles it as a dev folder,
which needs a git checkout with nothing uncommitted. To compare two builds, run the rig once per
checkout with different labels.

## Kit

Everything lives in `ES_MANAGED_HOME` (default `~/.se-test/essentials-managed`):

| Path | Content |
|---|---|
| `web/Quasar` | an unpacked Quasar release (`quasar-linux-x64.tar.gz`) |
| `ds` | a Space Engineers Dedicated Server install, the folder holding `DedicatedServer64` |
| `kit/ClusterForLinux-*.tar.gz`, `kit/SHA256SUMS` | a cluster package release |
| `kit/base-profile.json` | any Quasar config profile; the rig replaces its plugins and mods |
| `kit/MagnetarForLinux-*.7z` | optional: a Magnetar release. With it the run downloads nothing from GitHub, only SteamCMD and Magnetar's Workshop mod from Steam |
| `kit/core/` | needed with it: git checkouts of `linux-compat`, `dotnet-compat`, `error-reporting`, `direct-transport` and `concealment` at the commits the hub pins |
| `slot` | the test slot number, or set `ES_SLOT` |

The slot gives the ports: Quasar listens on `25005 + 10 * slot`, the cluster's player port is
`38000 + 10 * slot`. In the se workspace, claim the slot with `testing/parallel-test-work/slot.sh`
and start the rig under `run-test.sh`, which waits for free memory. The cluster needs about 12 GiB.

The rig runs Quasar as the systemd user unit `essentials-managed-rig`, one run at a time. Each
run deletes `root-LABEL` and builds it again. The folder stays after the run with Quasar's
state and the nodes' logs; `--keep` also leaves the cluster running.
