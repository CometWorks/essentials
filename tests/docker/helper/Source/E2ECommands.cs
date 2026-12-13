using System;
using PluginSdk.Commands;
using VRage.Game.ModAPI;
using VRageMath;

namespace E2EHelper;

/// <summary>
/// The !e2e commands. Each one answers with exactly one line of JSON, built by the helper
/// classes; the reply shapes are the contract the Python tests read. A command that cannot run
/// answers {"ok":false,"error":"..."} and never throws into the dispatcher.
/// </summary>
[CommandRoot("e2e", "E2E", "Test helper of the Essentials end-to-end suite")]
public sealed class E2ECommands : CommandModule
{
    [Command("status", "Report the helper, the world and the loaded plugins.")]
    [Permission(MyPromoteLevel.Owner)]
    public string Status() => Run(E2EWorld.Status);

    [Command("identity", "Create an NPC identity: identity <name> [faction <tag>] [balance <n>].")]
    [Permission(MyPromoteLevel.Owner)]
    public string Identity(string name, params string[] options) =>
        Run(() => E2EWorld.CreateIdentity(name, options));

    [Command("faction", "Create a player-made faction: faction <tag> <founderIdentityId>.")]
    [Permission(MyPromoteLevel.Owner)]
    public string Faction(string tag, long founderIdentityId) =>
        Run(() => E2EWorld.CreateFaction(tag, founderIdentityId));

    [Command(
        "grid",
        "Spawn a blueprint: grid <blueprint> <name> <ownerIdentityId> <x> <y> <z> [static]."
    )]
    [Permission(MyPromoteLevel.Owner)]
    public string Grid(
        string blueprint,
        string name,
        long ownerIdentityId,
        double x,
        double y,
        double z,
        string mode = null
    ) =>
        Run(() =>
            E2EGrids.Spawn(blueprint, name, ownerIdentityId, new Vector3D(x, y, z), IsStatic(mode))
        );

    [Command("safezone", "Create an enabled sphere safe zone: safezone <name> <x> <y> <z> <radius>.")]
    [Permission(MyPromoteLevel.Owner)]
    public string SafeZone(string name, double x, double y, double z, double radius) =>
        Run(() => E2ECleanup.CreateSafeZone(name, new Vector3D(x, y, z), radius));

    [Command("dump grids", "List the grids, optionally only those whose name starts with a prefix.")]
    [Permission(MyPromoteLevel.Owner)]
    public string DumpGrids(string namePrefix = null) => Run(() => E2EGrids.DumpGrids(namePrefix));

    [Command("dump identities", "List every identity of the world.")]
    [Permission(MyPromoteLevel.Owner)]
    public string DumpIdentities() => Run(E2EWorld.DumpIdentities);

    [Command("dump economy", "List every bank account of the world.")]
    [Permission(MyPromoteLevel.Owner)]
    public string DumpEconomy() => Run(E2EWorld.DumpEconomy);

    [Command("dump safezones", "List every safe zone of the world.")]
    [Permission(MyPromoteLevel.Owner)]
    public string DumpSafeZones() => Run(E2ECleanup.DumpSafeZones);

    [Command("legacy write", "Write a main-branch legacy config for the import tests: legacy write [motd].")]
    [Permission(MyPromoteLevel.Owner)]
    public string LegacyWrite(string motd = null) => Run(() => E2ELegacy.Write(motd));

    [Command("legacy status", "Report the legacy config and the archived copies.")]
    [Permission(MyPromoteLevel.Owner)]
    public string LegacyStatus() => Run(E2ELegacy.Status);

    [Command("legacy lock", "Make the legacy config unreadable for the read-permission test.")]
    [Permission(MyPromoteLevel.Owner)]
    public string LegacyLock() => Run(E2ELegacy.Lock);

    [Command("legacy unlock", "Restore read/write permission on the legacy config.")]
    [Permission(MyPromoteLevel.Owner)]
    public string LegacyUnlock() => Run(E2ELegacy.Unlock);

    [Command("as", "Run a command line as an identity: as <identityId> <level> <line...>.")]
    [Permission(MyPromoteLevel.Owner)]
    public string RunAs(long identityId, string level, params string[] line) =>
        Run(() => E2EAs.Run(identityId, level, line));

    [Command("clear", "Remove every grid and floating object and what the helper created.")]
    [Permission(MyPromoteLevel.Owner)]
    public string Clear() => Run(E2ECleanup.Clear);

    [Command("reset", "Clear, then forget the helper's own bookkeeping.")]
    [Permission(MyPromoteLevel.Owner)]
    public string Reset() => Run(E2ECleanup.Reset);

    private static bool IsStatic(string mode)
    {
        if (mode == null)
            return false;
        if (ArgParse.Same(mode, "static"))
            return true;
        throw new E2EFailure("the last argument of grid can only be static");
    }

    // Runs one command body and turns its outcome into the one reply line. A refusal the caller
    // can fix is reported as it is; any other exception is logged and reported by type and text.
    private string Run(Func<JsonObject> body)
    {
        try
        {
            return body().ToString();
        }
        catch (E2EFailure failure)
        {
            return JsonObject.Fail(failure.Message).ToString();
        }
        catch (Exception ex)
        {
            E2EPlugin.Log.Error("An !e2e command failed for " + Context.Caller.Name, ex);
            return JsonObject.Fail(ex.GetType().Name + ": " + ex.Message).ToString();
        }
    }
}
