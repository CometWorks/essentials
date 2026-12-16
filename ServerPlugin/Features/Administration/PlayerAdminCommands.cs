using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using PluginSdk.Commands;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using Shared.Config;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class PlayerAdminCommands : EssentialsCommandModule
{
    [Command("motd", "Show the server Message of the Day.")]
    [Permission(MyPromoteLevel.None)]
    public void Motd()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
        {
            Context.Respond("MOTD is not configured.");
            return;
        }

        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
        {
            Context.Respond(MotdFeature.DescribeForConsole(config));
            return;
        }

        // The same code the spawn message runs: new user text, %player%, the URL and the game's
        // own message when none is set
        MyPlayer player = Utilities.GetPlayerByIdentityId(Context.Caller.IdentityId);
        if (player == null)
        {
            Context.Respond("The MOTD can only be shown to a player in-game.");
            return;
        }

        MotdFeature.Deliver(player, config, onSessionChanged: false);
    }

    [Command("admin stats", "Show server runtime statistics.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Stats()
    {
        MySession session = MySession.Static;
        Process process = Process.GetCurrentProcess();
        int entities = MyEntities.GetEntities().Count;
        int grids = MyEntities
            .GetEntities()
            .OfType<MyCubeGrid>()
            .Count(grid => grid.Projector == null);
        int floatingObjects = MyEntities.GetEntities().OfType<MyFloatingObject>().Count();
        int onlinePlayers = Utilities.GetOnlinePlayerCount();
        int maxPlayers =
            MyMultiplayer.Static != null
                ? MyMultiplayer.Static.MemberLimit
                : session?.MaxPlayers ?? 0;
        TimeSpan processUptime = DateTime.UtcNow - process.StartTime.ToUniversalTime();

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Server stats:");
        sb.AppendLine(Inv($"World: {session?.Name ?? "Unknown"}"));
        sb.AppendLine(Inv($"Players: {onlinePlayers:#,##0}/{maxPlayers:#,##0}"));
        sb.AppendLine(
            Inv($"Sim speed: server {session?.SessionSimSpeedServer ?? 0f:0.00}, player {session?.SessionSimSpeedPlayer ?? 0f:0.00}")
        );
        sb.AppendLine(
            Inv($"Entities: {entities:#,##0} total, {grids:#,##0} grids, {floatingObjects:#,##0} floating objects")
        );
        sb.AppendLine(
            Inv($"PCU: {session?.TotalSessionPCU ?? 0:#,##0} session / {session?.TotalPCU ?? 0:#,##0} limit")
        );
        sb.AppendLine(Inv($"Game time: {FormatDuration(session?.ElapsedGameTime ?? TimeSpan.Zero)}"));
        sb.AppendLine(Inv($"Process uptime: {FormatDuration(processUptime)}"));
        sb.AppendLine(
            Inv($"Memory: {FormatBytes(process.WorkingSet64)} working set, {FormatBytes(GC.GetTotalMemory(false))} managed")
        );
        AppendGameCounters(sb);
        return sb.ToString();
    }

    /// <summary>
    /// The game's own statistics: the generic, network and timing counters its stats screen shows.
    /// A failure to read them is logged and does not take the rest of the report away.
    /// </summary>
    private static void AppendGameCounters(StringBuilder sb)
    {
        try
        {
            // The full name is needed: the command method above is also called Stats
            sb.AppendLine("Generic:");
            VRageRender.Utils.Stats.Generic.WriteTo(sb);
            sb.AppendLine("Network:");
            VRageRender.Utils.Stats.Network.WriteTo(sb);
            sb.AppendLine("Timing:");
            VRageRender.Utils.Stats.Timing.WriteTo(sb);
        }
        catch (Exception ex)
        {
            PluginLog.Warning(ex, "The game statistics counters could not be read.");
            sb.AppendLine("Game statistics counters are not available.");
        }
    }

    [Command("admin playerlist", "List current online players.")]
    [Permission(MyPromoteLevel.Admin)]
    public string PlayerList()
    {
        List<MyPlayer> players = Utilities
            .GetOnlinePlayers()
            .OrderBy(player => player.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (players.Count == 0)
            return "No players online.";

        StringBuilder sb = new StringBuilder();
        sb.AppendLine(Inv($"Found {players.Count:#,##0} player(s) online:"));
        foreach (MyPlayer player in players)
        {
            sb.AppendLine(Inv($"{player.DisplayName}"));
            sb.AppendLine(Inv($"> IdentityId: {player.Identity?.IdentityId ?? 0}"));
            sb.AppendLine(Inv($"> SteamId: {player.Id.SteamId}"));
            sb.AppendLine(Inv($"> Promote: {MySession.Static.GetUserPromoteLevel(player.Id.SteamId)}"));
        }

        return sb.ToString();
    }

    [Command("admin mute", "Mute a player in chat for minutes, or indefinitely with 0.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Mute(string player, int minutes = 0)
    {
        if (minutes < 0)
            return "Mute minutes must be 0 or greater.";

        if (!TryResolvePlayer(player, out PlayerLookup lookup))
            return $"Could not find user {player}.";

        string refusal = HarmRefusal(
            Context.Caller,
            Admin.GetPromoteLevel(lookup.SteamId),
            "mute",
            lookup.DisplayName
        );
        if (refusal != null)
            return refusal;

        if (ChatMuteService.IsMuted(lookup.SteamId, out _))
            return $"Failed to mute user {lookup.DisplayName}. They are already muted.";

        DateTime? expires = minutes > 0 ? NowUtc.AddMinutes(minutes) : null;
        ChatMuteService.Mute(lookup.SteamId, lookup.IdentityId, lookup.DisplayName, expires);

        PluginLog.Info(
            "Muted chat for {0} ({1}) until {2}",
            lookup.DisplayName,
            lookup.SteamId,
            expires?.ToString("O", CultureInfo.InvariantCulture) ?? "forever"
        );
        return minutes > 0
            ? Inv($"Muted user {lookup.DisplayName} for {minutes:#,##0} minute(s).")
            : $"Muted user {lookup.DisplayName} indefinitely.";
    }

    [Command("admin unmute", "Remove a chat mute from a player.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Unmute(string player)
    {
        if (!TryResolvePlayer(player, out PlayerLookup lookup))
            return $"Could not find user {player}.";

        if (!ChatMuteService.Unmute(lookup.SteamId))
            return $"Failed to unmute user {lookup.DisplayName}. They are not muted.";

        PluginLog.Info("Unmuted chat for {0} ({1})", lookup.DisplayName, lookup.SteamId);
        return $"Unmuted user {lookup.DisplayName}.";
    }

    [Command("admin list mute", "List muted players and remaining mute time.")]
    [Permission(MyPromoteLevel.Admin)]
    public string ListMute()
    {
        List<ChatMuteRecord> records = ChatMuteService.List();
        if (records.Count == 0)
            return "No muted users.";

        DateTime now = DateTime.UtcNow;
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Muted users:");
        foreach (ChatMuteRecord record in records)
            sb.AppendLine(Inv($"{record.DisplayName} ({record.SteamId}): {record.RemainingText(now)}"));

        return sb.ToString();
    }

    [Command("msg", "Message another online player.")]
    [Permission(MyPromoteLevel.None)]
    public void Message(string player, params string[] words) => PrivateMessage(player, words);

    [Command("whis", "Message another online player.")]
    [Permission(MyPromoteLevel.None)]
    public void Whisper(string player, params string[] words) => PrivateMessage(player, words);

    // The sender's name is the chat author and the line is red, so the receiver sees who wrote it
    internal const string WhisperFont = "Red";
    internal const string ConsoleSenderName = "Server";

    private void PrivateMessage(string player, string[] words)
    {
        // The console may whisper too, as "Server"; a player must have an identity and a Steam id
        bool fromConsole = Context.Caller.IsConsole;
        if (
            !fromConsole
            && (Context.Caller.IdentityId == 0 || Context.Caller.SteamId == 0)
        )
        {
            Context.Respond("Only players can use this command.");
            return;
        }

        if (!fromConsole && ChatMuteService.IsMuted(Context.Caller.SteamId, out _))
        {
            Context.Respond("You are muted in chat.");
            return;
        }

        string message = JoinWith(' ', words);
        if (string.IsNullOrWhiteSpace(player) || string.IsNullOrWhiteSpace(message))
        {
            Context.Respond("Usage: !ess msg <player> <message>");
            return;
        }

        string senderName = fromConsole
            ? ConsoleSenderName
            : string.IsNullOrWhiteSpace(Context.Caller.Name)
                ? Players.NameOf(Context.Caller.IdentityId)
                : Context.Caller.Name;

        // On a cluster the recipient may be on any node: the node it is connected to shows it
        if (Players.FindCluster(player) is PlayerRecord online && online.IdentityId != 0)
        {
            ClusterCommands.SendMessage(online.IdentityId, senderName, message);
            ConfirmWhisper(online.Name, message);
            return;
        }

        if (
            Players.FindOnline(player) is PlayerRecord target
            && target.SteamId != 0
            && target.IdentityId != 0
        )
        {
            Messenger.SendChat(target.IdentityId, message, senderName, WhisperFont);
            ConfirmWhisper(target.Name, message);
            return;
        }

        Context.Respond($"Could not find online player {player}.");
    }

    // The sender sees what was sent and to whom; the console has no chat, so it gets a reply
    private void ConfirmWhisper(string receiverName, string message)
    {
        if (Context.Caller.IsConsole)
        {
            Context.Respond($"Message sent to {receiverName}.");
            return;
        }

        Messenger.SendChat(Context.Caller.IdentityId, message, "PM to " + receiverName, "White");
    }

    private static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
            span = TimeSpan.Zero;

        return span.TotalDays >= 1
            ? string.Format(
                CultureInfo.InvariantCulture,
                "{0:#,##0}d {1:00}:{2:00}:{3:00}",
                (int)span.TotalDays,
                span.Hours,
                span.Minutes,
                span.Seconds
            )
            : string.Format(
                CultureInfo.InvariantCulture,
                "{0:00}:{1:00}:{2:00}",
                span.Hours,
                span.Minutes,
                span.Seconds
            );
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1}", value, units[unit]);
    }
}
