using System;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using Xunit;

namespace Essentials.Tests;

/// <summary>The suit refill commands run through the host dispatcher against the fake player directory.</summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class RefillSuitCommandTests : IDisposable
{
    private const string BobSteam = "76561198000000002";

    private readonly CommandHarness harness = new CommandHarness(typeof(SuitRefillCommands));

    public RefillSuitCommandTests() =>
        harness.Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob");

    public void Dispose()
    {
        SuitRefillFeature.Clear();
        harness.Dispose();
    }

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    [Theory]
    [InlineData("!ess admin refillsuit " + BobSteam, "Refilling Bob until ")]
    [InlineData("!ess admin refillsuit " + BobSteam + " 30", "Refilling Bob until ")]
    [InlineData("!ess admin refill Bob 30", "Refilling Bob until ")]
    public void Refillsuit_and_refill_start_a_timed_refill_for_the_player(string line, string start)
    {
        string? text = Reply(Callers.Admin, line);

        Assert.StartsWith(start, text, StringComparison.Ordinal);
        Assert.Contains("(30 minutes)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Refillsuit_with_zero_minutes_stops_the_refill()
    {
        Reply(Callers.Admin, "!ess admin refillsuit " + BobSteam + " 10");

        Assert.Equal("Stopped refilling Bob.", Reply(Callers.Admin, "!ess admin refillsuit " + BobSteam + " 0"));
        Assert.Equal("Bob has no timed refill.", Reply(Callers.Admin, "!ess admin refillsuit " + BobSteam + " 0"));
    }

    [Fact]
    public void Refillsuit_of_an_unknown_player_says_so()
    {
        string? text = Reply(Callers.Admin, "!ess admin refillsuit 0");

        Assert.StartsWith("Player '0' not found.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Refillsuit_needs_the_Admin_rank()
    {
        string? text = Reply(Callers.Moderator, "!ess admin refillsuit " + BobSteam);

        Assert.Equal("You do not have permission to use that command.", text);
    }
}
