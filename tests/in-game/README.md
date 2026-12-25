# In-game test suite

This is the suite from the 1.1.5 mainline: a Magnetar server, two headless game
clients and the Remote plugin. A full run starts the server and clients, types
chat commands and checks the world through the test probe.

**Status:** restored during the Sens Essentials rebase. The tests still call the
pre-merge command paths and expect some pre-merge replies; porting them to the
`!ess` / `!ess admin` surface and the merged command messages is pending, except
for the ship fixer tests (`test_shipfixer.py`, `test_shipfixer_links.py`), which
are up to date. The
C# tests in `../Essentials.Tests` and the Docker suite in `../e2e` are the
verified checks for the merged branch.

Run it from the repository root:

```bash
uv run pytest tests/in-game -n 6
```

It needs the `se` workspace, working copies of
[Remote](https://github.com/CometWorks/remote) and
[DirectTransport](https://github.com/CometWorks/direct-transport), and the
Space Engineers Dedicated Server and client from Steam. `tests/in-game/rig.py`
lists the environment variables that point it at other installations.
