using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Game;
using Sandbox.Game.Components;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using ServerPlugin;
using ServerPlugin.Ports;
using Shared.Config;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Keeps suits topped up for admins, everyone in lobby mode, or one player for a while.
/// </summary>
internal static class SuitRefillFeature
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private static readonly Dictionary<ulong, DateTime> Timed = new Dictionary<ulong, DateTime>();
    private static DateTime nextRun = DateTime.MinValue;

    public static void Clear() => Timed.Clear();

    public static string SetTimedRefill(string player, int minutes)
    {
        ulong steamId;
        string displayName;
        PlayerRecord? online = EssentialsPorts.Players.FindOnline(player);
        if (online.HasValue)
        {
            steamId = online.Value.SteamId;
            displayName = online.Value.Name;
        }
        else if (ulong.TryParse(player, out steamId) && steamId != 0)
        {
            displayName = steamId.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            return $"Player '{player}' not found. Use their name while online, or their Steam ID.";
        }

        if (minutes <= 0)
        {
            return Timed.Remove(steamId)
                ? $"Stopped refilling {displayName}."
                : $"{displayName} has no timed refill.";
        }

        DateTime until = EssentialsPorts.UtcNow() + TimeSpan.FromMinutes(minutes);
        Timed[steamId] = until;
        nextRun = DateTime.MinValue;

        string text = Inv(
            $"Refilling {displayName} until {until.ToLocalTime():HH:mm} ({minutes} minute{(minutes == 1 ? "" : "s")})."
        );
        if (EssentialsPorts.Config()?.SuitRefillEnabled != true)
            text += " Suit Refill is turned off on the Admin Tools tab.";
        return text;
    }

    public static void Update()
    {
        DateTime now = DateTime.UtcNow;
        if (now < nextRun)
            return;
        nextRun = now + Interval;
        Run(now);
    }

    // The once-per-interval part of Update, kept out of the per-tick member itself.
    private static void Run(DateTime now)
    {
        PruneExpired(now);

        PluginConfig config = Plugin.Instance?.PluginConfig;
        if (config == null || !config.SuitRefillEnabled || MySession.Static?.Ready != true)
            return;

        RefillOnlinePlayers(config);
    }

    private static void PruneExpired(DateTime now)
    {
        foreach (ulong expired in Timed.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
            Timed.Remove(expired);
    }

    private static void RefillOnlinePlayers(PluginConfig config)
    {
        foreach (MyPlayer player in MySession.Static.Players.GetOnlinePlayers().ToList())
        {
            try
            {
                if (ShouldRefill(config, player))
                    Refill(config, player);
            }
            catch (Exception e)
            {
                Plugin.Instance?.Log.Warning(
                    e,
                    "Suit refill failed for {0}",
                    player.DisplayName
                );
            }
        }
    }

    private static bool ShouldRefill(PluginConfig config, MyPlayer player)
    {
        if (config.SuitRefillEveryone || Timed.ContainsKey(player.Id.SteamId))
            return true;

        return config.SuitRefillAdmins
            && MySession.Static.GetUserPromoteLevel(player.Id.SteamId) >= MyPromoteLevel.Admin;
    }

    private static void Refill(PluginConfig config, MyPlayer player)
    {
        MyCharacter character = player.Character;
        long identityId = player.Identity?.IdentityId ?? 0;
        if (character == null || character.IsDead || character.MarkedForClose || identityId == 0)
            return;

        if (config.SuitRefillOxygen)
            MyVisualScriptLogicProvider.SetPlayersOxygenLevel(identityId, 1f);
        if (config.SuitRefillHydrogen)
            MyVisualScriptLogicProvider.SetPlayersHydrogenLevel(identityId, 1f);
        if (config.SuitRefillEnergy)
            MyVisualScriptLogicProvider.SetPlayersEnergyLevel(identityId, 1f);

        MyCharacterStatComponent stats = character.StatComp;
        if (stats == null)
            return;

        if (config.SuitRefillHealth && stats.Health is { } health && health.Value < health.MaxValue)
            MyVisualScriptLogicProvider.SetPlayersHealth(identityId, health.MaxValue);
        if (config.SuitRefillFood && stats.Food is { } food)
            food.Value = food.MaxValue;
        if (config.SuitRefillRadiationImmunity && stats.RadiationImmunity is { } immunity)
            immunity.Value = immunity.MaxValue;
        if (config.SuitResetRadiation && stats.Radiation is { } radiation && radiation.Value > 5f)
            radiation.Value = 2f;
    }
}

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class SuitRefillCommands : CommandModule
{
    [Command("admin refill", "Keep a player's suit topped up for the given minutes. Use 0 to stop.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Refill(string player, int minutes = 30) =>
        SuitRefillFeature.SetTimedRefill(player, minutes);

    [Command(
        "admin refillsuit",
        "Keep a player's suit topped up for the given minutes, by Steam ID: the Senxs Utilities name of admin refill."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public string RefillSuit(string steamId, int minutes = 30) =>
        SuitRefillFeature.SetTimedRefill(steamId, minutes);
}
