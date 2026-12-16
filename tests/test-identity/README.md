# Test identity

Build a package whose Quasar plugin, companion plugin and Magnetar plugin use
distinct ids and names, so it can be tested next to the real hub-installed
Essentials.

| Item | Release | Test |
|---|---|---|
| Quasar plugin id | `essentials.quasar` | `essentials.quasar.test` |
| Quasar name | `Essentials` | `Essentials Test` |
| Quasar route | `/essentials` | `/essentials-test` |
| Quasar worker assembly | `EssentialsQuasar.dll` | `EssentialsQuasarTest.dll` |
| Quasar browser assembly | `Essentials.Quasar.Browser.dll` | `Essentials.Quasar.Browser.Test.dll` |
| Companion id | `Essentials` | `EssentialsTest` |
| Magnetar plugin id | `DF09925B-6D53-41F2-899C-CA6214B5DD6F` | `9C4E7A21-6B3D-4F8A-9E2C-5A1D7B0F3C64` |
| Magnetar assembly | `Essentials.dll` | `EssentialsTest.dll` |
| Server data folder | `UserData/Essentials` | `UserData/EssentialsTest` |
| Discord command | `/essentials` | `/essentials-test` |

Build with `-p:EssentialsTestIdentity=true`.

```powershell
dotnet build ServerPlugin/ServerPlugin.csproj -c Release -p:EssentialsTestIdentity=true
dotnet build QuasarPlugin/Essentials.Quasar/Essentials.Quasar.csproj -c Release -p:EssentialsTestIdentity=true
```

For Quasar, register a dev folder in `dev-folders.json` whose manifest is
`EssentialsTest.xml`, then select its manifest id in the config profile. The
dev folder must contain the `ServerPlugin` and `Shared` sources at the paths
named in `<SourceDirectories>`. Refresh that folder from this repository before
each test run.

The server plugin detects the test identity from an assembly name that starts
with `EssentialsTest`. Magnetar names a dev-folder build `<FriendlyName>_<id>`,
so the same source produces the test identity from this manifest and the
production identity from `Essentials.xml` without a compiler switch.

For a Quasar dev folder, copy the worker output, the browser assembly and
`wwwroot`, then copy `quasar-plugin.test.json` over the package manifest as
`quasar-plugin.json`. The manifest and the compiled assembly must both come
from the test build; mixing them will break the SDK operation ids.

The older Local-DLL route still works when Magnetar's profile is managed by
hand: copy `EssentialsTest.dll` into the server's `Magnetar\Local` folder and
add it to that profile's `<Local>` list. Do not use it for a Quasar-managed
server: Quasar regenerates the Magnetar profile on every start and drops
`<Local>` entries it does not know about.
