using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Game.GameSystems.BankingAndCurrency;
using Sandbox.Game.World;
using VRage.Game;
using VRage.Plugins;

namespace E2EHelper;

/// <summary>
/// World state the helper creates and reports: the status line, NPC identities, factions and
/// bank accounts. Everything here runs on the game thread, inside a chat command.
/// </summary>
internal static class E2EWorld
{
    private const string HelperName = "E2EHelper";

    private const string EssentialsName = "Essentials";

    private const int FactionTagMaxLength = 3;

    /// <summary>The world is loaded and the session components exist.</summary>
    public static bool IsLoaded() => MySession.Static != null && MySession.Static.Ready;

    public static void RequireSession()
    {
        if (!IsLoaded())
            throw new E2EFailure("the world is not loaded yet");
    }

    public static JsonObject Status()
    {
        bool loaded = IsLoaded();
        return JsonObject
            .Ok()
            .Int("helper", 1)
            .Bool("worldLoaded", loaded)
            .Str("sessionName", loaded ? MySession.Static.Name : string.Empty)
            .Str("gameVersion", MyFinalBuildConstants.APP_VERSION_STRING_DOTS.ToString())
            .Strs("plugins", PluginNames())
            .Int("gridCount", loaded ? E2EGrids.LiveGrids().Count : 0)
            .Int("identityCount", loaded ? MySession.Static.Players.GetAllIdentities().Count : 0);
    }

    // The PluginSdk has no list of loaded plugins. The names are the assemblies of the process
    // whose name contains "Essentials" or "E2EHelper" (a dev folder compiles to E2EHelper_<random>),
    // plus the assembly of every plugin that MyPlugins lists. Whether Magnetar's plugin host fills
    // MyPlugins on net10 is not verified, which is why the assembly scan is the main source.
    private static IEnumerable<string> PluginNames()
    {
        SortedSet<string> names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string name = assembly.GetName().Name;
            if (
                name != null
                && (
                    name.IndexOf(EssentialsName, StringComparison.Ordinal) >= 0
                    || name.IndexOf(HelperName, StringComparison.Ordinal) >= 0
                )
            )
                names.Add(name);
        }

        foreach (IPlugin plugin in MyPlugins.Plugins)
            names.Add(plugin.GetType().Assembly.GetName().Name);
        return names;
    }

    public static JsonObject CreateIdentity(string name, string[] options)
    {
        RequireSession();
        if (string.IsNullOrWhiteSpace(name))
            throw new E2EFailure("the identity needs a name");
        ParseIdentityOptions(options, out string factionTag, out long? balance);
        MyFaction faction = null;
        if (factionTag != null)
        {
            faction =
                FindFactionByTag(factionTag)
                ?? throw new E2EFailure("no faction with the tag " + factionTag);
        }

        MyIdentity identity = MySession.Static.Players.CreateNewNpcIdentity(name);
        E2EState.Identities.Add(identity.IdentityId);
        if (faction != null)
            MySession.Static.Factions.AddPlayerToFaction(identity.IdentityId, faction.FactionId);
        if (balance.HasValue)
            SetBalance(identity.IdentityId, balance.Value);
        return DescribeIdentity(JsonObject.Ok(), identity);
    }

    private static void ParseIdentityOptions(
        string[] options,
        out string factionTag,
        out long? balance
    )
    {
        factionTag = null;
        balance = null;
        if (options.Length % 2 != 0)
            throw new E2EFailure("options come in pairs: faction <tag> and balance <n>");
        for (int i = 0; i < options.Length; i += 2)
        {
            string key = options[i];
            string value = options[i + 1];
            if (ArgParse.Same(key, "faction"))
                factionTag = value;
            else if (ArgParse.Same(key, "balance"))
                balance = ParseBalance(value);
            else
                throw new E2EFailure("unknown option " + key);
        }
    }

    private static long ParseBalance(string text)
    {
        if (!ArgParse.TryLong(text, out long balance) || balance < 0)
            throw new E2EFailure("the balance must be a whole number of at least 0");
        return balance;
    }

    /// <summary>Adds the identity fields of the contract to <paramref name="json"/>.</summary>
    public static JsonObject DescribeIdentity(JsonObject json, MyIdentity identity)
    {
        long id = identity.IdentityId;
        MyFaction faction = MySession.Static.Factions.GetPlayerFaction(id);
        return json.Int("identityId", id)
            .Str("name", identity.DisplayName)
            .Bool("npc", MySession.Static.Players.IdentityIsNpc(id))
            .Int("factionId", faction == null ? 0 : faction.FactionId)
            .Str("factionTag", faction == null ? string.Empty : faction.Tag)
            .Int("balance", BalanceOf(id));
    }

    public static JsonObject DumpIdentities()
    {
        RequireSession();
        IEnumerable<JsonObject> rows = MySession
            .Static.Players.GetAllIdentities()
            .OrderBy(identity => identity.IdentityId)
            .Select(identity => DescribeIdentity(new JsonObject(), identity));
        return JsonObject.Ok().Objects("identities", rows);
    }

    public static JsonObject DumpEconomy()
    {
        RequireSession();
        List<JsonObject> rows = new List<JsonObject>();
        foreach (MyIdentity identity in MySession.Static.Players.GetAllIdentities().OrderBy(i => i.IdentityId))
            AddAccountRow(rows, identity.IdentityId, "player");
        foreach (MyFaction faction in MySession.Static.Factions.Select(pair => pair.Value).OrderBy(f => f.FactionId))
            AddAccountRow(rows, faction.FactionId, "faction");
        return JsonObject.Ok().Objects("accounts", rows);
    }

    private static void AddAccountRow(List<JsonObject> rows, long ownerId, string kind)
    {
        if (
            MyBankingSystem.Static == null
            || !MyBankingSystem.Static.TryGetAccountInfo(ownerId, out MyAccountInfo account)
        )
            return;
        rows.Add(
            new JsonObject()
                .Int("ownerId", ownerId)
                .Str("kind", kind)
                .Int("balance", account.Balance)
        );
    }

    /// <summary>The balance of the account, or 0 when the owner has none.</summary>
    public static long BalanceOf(long ownerId) =>
        MyBankingSystem.Static != null
        && MyBankingSystem.Static.TryGetAccountInfo(ownerId, out MyAccountInfo account)
            ? account.Balance
            : 0;

    // The way Essentials' own economy commands set an exact balance: the account is replaced.
    private static void SetBalance(long ownerId, long balance)
    {
        MyBankingSystem bank =
            MyBankingSystem.Static ?? throw new E2EFailure("the banking system is not available");
        bank.RemoveAccount(ownerId);
        bank.CreateAccount(ownerId, balance);
    }

    public static MyFaction FindFactionByTag(string tag)
    {
        foreach (KeyValuePair<long, MyFaction> pair in MySession.Static.Factions)
        {
            if (string.Equals(pair.Value.Tag, tag, StringComparison.Ordinal))
                return pair.Value;
        }

        return null;
    }

    public static JsonObject CreateFaction(string tag, long founderId)
    {
        RequireSession();
        ValidateNewFaction(tag, founderId);
        // The same call the game's faction screen makes. A [Server] event raised on the server
        // runs at once in this call stack, so the faction exists when it returns.
        MySession.Static.Factions.CreateFaction(
            founderId,
            tag,
            tag,
            string.Empty,
            string.Empty,
            MyFactionTypes.PlayerMade.ToString()
        );
        MyFaction created =
            FindFactionByTag(tag)
            ?? throw new E2EFailure("the game did not create the faction (faction limit?)");
        E2EState.Factions.Add(created.FactionId);
        return JsonObject
            .Ok()
            .Int("factionId", created.FactionId)
            .Str("tag", created.Tag)
            .Int("founderId", created.FounderId);
    }

    private static void ValidateNewFaction(string tag, long founderId)
    {
        if (tag == null || tag.Length > FactionTagMaxLength || !ArgParse.IsPlainWord(tag, string.Empty))
            throw new E2EFailure("the tag must be 1 to 3 letters or digits");
        if (!MySession.Static.Players.HasIdentity(founderId))
            throw new E2EFailure("no identity " + ArgParse.Inv(founderId));
        if (MySession.Static.Factions.GetPlayerFaction(founderId) != null)
            throw new E2EFailure("the founder already belongs to a faction");
        if (FindFactionByTag(tag) != null || MySession.Static.Factions.FactionNameExists(tag))
            throw new E2EFailure("a faction with the tag or name " + tag + " exists");
    }
}
