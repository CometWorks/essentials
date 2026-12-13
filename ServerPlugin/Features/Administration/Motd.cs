using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PluginSdk;
using Sandbox.Game;
using Sandbox.Game.World;
using ServerPlugin;
using ServerPlugin.Features.Support;
using Shared.Config;
using VRage.FileSystem;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Message of the day: shown once per connection after the player's character exists, with a
/// separate first-join message and an optional Steam-overlay URL.
/// </summary>
internal static class MotdFeature
{
    private static readonly HashSet<ulong> ShownThisConnection = new HashSet<ulong>();
    private static readonly Dictionary<ulong, DateTime> Waiting = new Dictionary<ulong, DateTime>();
    private static readonly List<KeyValuePair<ulong, DateTime>> WaitingSnapshot =
        new List<KeyValuePair<ulong, DateTime>>();
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(5);
    private static readonly KnownSteamIds KnownIds = new KnownSteamIds();
    private static DateTime nextCheck;

    public static void Init()
    {
        KnownIds.Read(PluginPaths.KnownSteamIdsFile, Plugin.Instance?.Log);
    }

    public static void Clear()
    {
        ShownThisConnection.Clear();
        Waiting.Clear();
    }

    public static void OnClientJoined(ulong steamId)
    {
        Waiting[steamId] = DateTime.UtcNow + WaitLimit;
    }

    public static void OnClientLeft(ulong steamId)
    {
        Waiting.Remove(steamId);
        ShownThisConnection.Remove(steamId);
    }

    public static void Update()
    {
        if (Waiting.Count == 0 || DateTime.UtcNow < nextCheck)
            return;

        nextCheck = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        MySession session = MySession.Static;
        if (session?.Players == null)
            return;

        // The loop below removes from Waiting, so it walks a reused copy.
        WaitingSnapshot.Clear();
        WaitingSnapshot.AddRange(Waiting);

        for (int i = 0; i < WaitingSnapshot.Count; i++)
        {
            KeyValuePair<ulong, DateTime> pair = WaitingSnapshot[i];
            session.Players.TryGetPlayerBySteamId(pair.Key, out MyPlayer player);
            if (player?.Character == null)
            {
                if (DateTime.UtcNow > pair.Value)
                    Waiting.Remove(pair.Key);
                continue;
            }

            Waiting.Remove(pair.Key);
            if (ShownThisConnection.Add(pair.Key))
                Send(player, onSessionChanged: true);
        }
    }

    /// <summary>The message of the day for a player who has just got a character.</summary>
    public static void Send(MyPlayer player, bool onSessionChanged = false)
    {
        PluginConfig config = Plugin.Instance?.PluginConfig;
        if (config == null || !config.Enabled)
            return;

        Deliver(player, config, onSessionChanged);
    }

    /// <summary>
    /// Shows a player the message of the day, the way the spawn message does: the new user text,
    /// %player%, a URL through the Steam overlay and the game's own message when none is set.
    /// The motd command calls this too. A player not seen before is remembered as seen.
    /// </summary>
    /// <param name="player">The player to show it to.</param>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="onSessionChanged">True right after the player joined.</param>
    public static void Deliver(MyPlayer player, PluginConfig config, bool onSessionChanged)
    {
        if (player?.Identity == null)
            return;

        ulong steamId = player.Id.SteamId;
        if (steamId == 0)
            return;

        long identityId = player.Identity.IdentityId;
        MotdChoice choice = ChooseFor(steamId, player.Identity.DisplayName, config, onSessionChanged);
        switch (choice.Kind)
        {
            case MotdKind.Url:
                OpenUrl(identityId, choice.Text);
                break;
            case MotdKind.Text:
                Show(identityId, choice.Title, choice.Text);
                break;
        }
    }

    /// <summary>
    /// The message of the day for a caller with no screen, as text: what a player who has been
    /// seen before would get.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    public static string DescribeForConsole(PluginConfig config) =>
        MotdRules.ConsoleReply(
            MotdRules.Choose(
                config.Motd,
                config.NewUserMotd,
                config.MotdUrl,
                config.NewUserMotdUrl,
                isNewUser: false,
                playerName: null,
                onSessionChanged: false,
                DefaultText
            )
        );

    /// <summary>
    /// The URL to give a player's Steam overlay: whitelisted URLs as they are, others through
    /// Steam's link filter.
    /// </summary>
    /// <param name="absoluteUrl">The absolute http or https URL.</param>
    public static string OverlayUrl(string absoluteUrl) =>
        MotdRules.MakeUrl(absoluteUrl, IsWhitelisted);

    private static MotdChoice ChooseFor(
        ulong steamId,
        string playerName,
        PluginConfig config,
        bool onSessionChanged
    )
    {
        // Remembered first, so a player who only ever sees the URL is still known as seen
        bool isNewUser = !KnownIds.Contains(steamId);
        if (isNewUser)
            Remember(steamId);

        return MotdRules.Choose(
            config.Motd,
            config.NewUserMotd,
            config.MotdUrl,
            config.NewUserMotdUrl,
            isNewUser,
            playerName,
            onSessionChanged,
            DefaultText
        );
    }

    /// <summary>The game's own message of the day, which the server owner sets in the dedicated config.</summary>
    private static string DefaultText()
    {
        try
        {
            return SpaceEngineers.Game.World.MySpaceRespawnComponent.MOTDData.Construct().Message ?? string.Empty;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.Warning(e, "Failed to load the game's message of the day");
            return "The message of the day could not be loaded. Please tell a server admin.";
        }
    }

    private static bool IsWhitelisted(string url)
    {
        try
        {
            return Sandbox.Graphics.GUI.MyGuiSandbox.IsUrlWhitelisted(url);
        }
        catch (Exception e)
        {
            // Not knowing is treated as not whitelisted, which goes through Steam's warning page
            Plugin.Instance?.Log.Warning(e, "Could not check the URL whitelist");
            return false;
        }
    }

    // The screen is titled with the server name; the line below it says which message it is.
    private static void Show(long identityId, string subtitle, string text)
    {
        bool opened = MissionScreens.ShowToPlayer(
            identityId,
            MySession.Static?.Name ?? "Essentials",
            null,
            subtitle,
            text,
            "Close"
        );
        if (!opened)
        {
            MyVisualScriptLogicProvider.SendChatMessage(
                text,
                "Essentials",
                identityId,
                MyFontEnum.White
            );
        }
    }

    private static void OpenUrl(long identityId, string url)
    {
        if (
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            MyVisualScriptLogicProvider.SendChatMessage(
                "The MOTD URL is invalid.",
                "Essentials",
                identityId,
                MyFontEnum.Red
            );
            return;
        }

        MyVisualScriptLogicProvider.SendChatMessage(
            uri.AbsoluteUri,
            "Essentials",
            identityId,
            MyFontEnum.White
        );
        MyVisualScriptLogicProvider.OpenSteamOverlay(OverlayUrl(uri.AbsoluteUri), identityId);
    }

    private static void Remember(ulong steamId)
    {
        KnownIds.Add(steamId, Plugin.Instance?.Log);
    }
}
