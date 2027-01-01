using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Essentials.Tests.Fakes;
using HarmonyLib;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using Shared.Tools;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The guard on the dispatcher of the referenced Magnetar, and on that dispatcher changed in ways a later
/// Magnetar might. The changes are Harmony patches that run after the guard's own.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class GuardSelfCheckTests : IDisposable
{
    private static readonly MethodInfo Handle = AccessTools.Method(
        typeof(CommandDispatcher),
        nameof(CommandDispatcher.Handle)
    );

    private readonly Harmony plugin = new Harmony(
        "essentials.tests.guard." + Guid.NewGuid().ToString("N")
    );
    private readonly Harmony magnetar = new Harmony(
        "essentials.tests.host." + Guid.NewGuid().ToString("N")
    );
    private readonly CapturingLogger log = new CapturingLogger();
    private readonly bool wasInstalled = CommandPermissions.IsInstalled;

    public void Dispose()
    {
        CommandPermissions.Uninstall(plugin);
        magnetar.Unpatch(Handle, HarmonyPatchType.Prefix, magnetar.Id);
        CommandPermissions.IsInstalled = wasInstalled;
    }

    /// <summary>Such a check would keep the whole plugin from loading on the next Magnetar.</summary>
    [Fact]
    public void Loading_does_not_depend_on_the_code_of_the_dispatcher() =>
        Assert.DoesNotContain(
            AccessTools.GetDeclaredMethods(typeof(CommandPermissionPatch)),
            method => method.IsDefined(typeof(EnsureCode))
        );

    [Fact]
    public void The_guard_works_on_the_referenced_Magnetar()
    {
        Assert.True(CommandPermissions.TryInstall(plugin, log), string.Join("\n", log.Entries));

        Assert.True(CommandPermissions.IsInstalled);
        Assert.Empty(log.Entries);
        Assert.Null(GuardSelfCheck.Rules);
    }

    [Fact]
    public void A_dispatcher_with_other_code_and_the_same_behavior_is_accepted()
    {
        Change(transpiler: nameof(MoreCode));

        Assert.True(CommandPermissions.TryInstall(plugin, log), string.Join("\n", log.Entries));
    }

    [Theory]
    [InlineData(nameof(AnotherPrefix), "'#ess eco' with # = U+002F")]
    [InlineData(nameof(AnotherSeparator), "with # = U+003A")]
    [InlineData(nameof(AnotherQuote), "'!ess #eco' with # = U+0027")]
    [InlineData(nameof(SkippedCharacter), "with # = U+200B")]
    [InlineData(nameof(ShortenedWord), "'!ess ec#' with # = U+")]
    [InlineData(nameof(SecondCommand), "'!ess help#!ess eco' with # = U+003B")]
    [InlineData(
        nameof(SecondCommandThroughHandle),
        "the rank lent for one command runs another as '!ess admin permissions list #!ess admin permissions' with # = U+003B"
    )]
    [InlineData(nameof(AliasOfAlias), "a denied command runs through an alias of an alias")]
    [InlineData(nameof(NoRankCheck), "a player can run an Admin command")]
    [InlineData(nameof(NoCommands), "a command without a rule does not run")]
    public void A_dispatcher_the_guard_cannot_control_is_refused(string change, string reason)
    {
        Change(prefix: change);

        Assert.False(CommandPermissions.TryInstall(plugin, log));

        Assert.False(CommandPermissions.IsInstalled);
        CapturingLogger.Entry entry = Assert.Single(log.Entries);
        Assert.Contains(reason, entry.Exception!.Message, StringComparison.Ordinal);
        Assert.Null(GuardSelfCheck.Rules);
        Assert.DoesNotContain(Harmony.GetPatchInfo(Handle).Prefixes, p => p.owner == plugin.Id);
    }

    [Fact]
    public void A_dispatcher_whose_aliases_cannot_be_read_is_refused()
    {
        MethodInfo expand = AccessTools.Method(
            typeof(CommandAliases),
            nameof(CommandAliases.Expand)
        );
        magnetar.Patch(
            expand,
            prefix: new HarmonyMethod(typeof(GuardSelfCheckTests), nameof(AsTyped))
        );
        try
        {
            Assert.False(CommandPermissions.TryInstall(plugin, log));
        }
        finally
        {
            magnetar.Unpatch(expand, HarmonyPatchType.Prefix, magnetar.Id);
        }

        Assert.Contains(
            "through an alias",
            Assert.Single(log.Entries).Exception!.Message,
            StringComparison.Ordinal
        );
    }

    private void Change(string? prefix = null, string transpiler = nameof(CopyableCode)) =>
        magnetar.Patch(
            Handle,
            prefix: prefix == null
                ? null
                : new HarmonyMethod(typeof(GuardSelfCheckTests), prefix)
                {
                    priority = Priority.Last,
                },
            transpiler: new HarmonyMethod(typeof(GuardSelfCheckTests), transpiler)
        );

    // Harmony 3.0.0-rc.11 needs it to patch this method at all
    private static IEnumerable<CodeInstruction> CopyableCode(IEnumerable<CodeInstruction> code) =>
        CommandPermissionPatch.ReadVolatileFieldsByReflection(code);

    private static IEnumerable<CodeInstruction> MoreCode(IEnumerable<CodeInstruction> code)
    {
        yield return new CodeInstruction(OpCodes.Ldstr, "translated");
        yield return new CodeInstruction(OpCodes.Pop);
        foreach (CodeInstruction instruction in CopyableCode(code))
            yield return instruction;
    }

    private static void AnotherPrefix(ref string message)
    {
        if (message.Length > 0 && message[0] == '/')
            message = "!" + message.Substring(1);
    }

    private static void AnotherSeparator(ref string message) => message = message.Replace(':', ' ');

    private static void AnotherQuote(ref string message) => message = message.Replace('\'', '"');

    private static void SkippedCharacter(ref string message) =>
        message = string.Concat(message.Split('\u200B'));

    private static void ShortenedWord(ref string message)
    {
        if (message.Trim() == "!ess ec")
            message = "!ess eco";
    }

    private static void SecondCommand(ref string message)
    {
        int end = message.IndexOf(";!", StringComparison.Ordinal);
        if (end > 0 && message[0] == '!')
            message = message.Substring(end + 1);
    }

    // The guard sees the second command here, but with the rank lent for the first
    private static void SecondCommandThroughHandle(
        CommandDispatcher __instance,
        ref string message,
        ref CommandCaller caller,
        ICommandResponder responder
    )
    {
        int end = message.IndexOf(";!", StringComparison.Ordinal);
        if (end <= 0 || message[0] != '!')
            return;

        string second = message.Substring(end + 1);
        message = message.Substring(0, end);
        __instance.Handle(second, caller, responder);
    }

    private static void AliasOfAlias(ref string message)
    {
        if (message == "!shorter")
            message = "!short";
    }

    private static bool AsTyped(string line, ref string __result)
    {
        __result = line;
        return false;
    }

    private static void NoRankCheck(ref CommandCaller caller) =>
        caller = new CommandCaller(
            caller.SteamId,
            caller.IdentityId,
            caller.Name,
            MyPromoteLevel.Owner
        );

    private static bool NoCommands() => false;
}
