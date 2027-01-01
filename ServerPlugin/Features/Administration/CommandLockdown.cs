using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PluginSdk.Commands;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// What takes the place of the permission guard when it could not be installed: every command that players
/// below Admin could run needs Admin, so the host's own rank check refuses them. It works by reflection,
/// without Harmony, and covers the commands of every plugin, as the rules do.
/// </summary>
internal sealed class CommandLockdown
{
    private const BindingFlags Members =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly CommandRegistry registry;
    private readonly MethodInfo enumerateRoots;
    private readonly MethodInfo getOverview;
    private readonly FieldInfo defaultCommand;
    private readonly FieldInfo commands;
    private readonly FieldInfo minLevel;
    private readonly Dictionary<object, MyPromoteLevel> raised =
        new Dictionary<object, MyPromoteLevel>();

    /// <summary>Throws when the host's command table does not have the expected shape.</summary>
    internal CommandLockdown(CommandRegistry registry)
    {
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        enumerateRoots = Need(
            typeof(CommandRegistry).GetMethod("EnumerateRoots", Members),
            "EnumerateRoots"
        );
        Type root = Need(
            typeof(CommandRegistry).Assembly.GetType("PluginSdk.Commands.CommandRoot"),
            "CommandRoot"
        );
        getOverview = Need(root.GetMethod("GetOverview", Members), "GetOverview");
        defaultCommand = Need(getOverview.ReturnType.GetField("Default", Members), "Default");
        commands = Need(getOverview.ReturnType.GetField("Commands", Members), "Commands");
        minLevel = Need(
            defaultCommand.FieldType.GetField("<MinPromoteLevel>k__BackingField", Members),
            "MinPromoteLevel"
        );
    }

    /// <summary>The lockdown of the running server's commands.</summary>
    internal static CommandLockdown OfHost()
    {
        ICommandRegistrar host = ServerCommands.Registrar;
        FieldInfo field = host
            ?.GetType()
            .GetFields(Members)
            .FirstOrDefault(f => f.FieldType == typeof(CommandRegistry));
        return new CommandLockdown(
            (CommandRegistry)Need(field, "the host's command registry").GetValue(host)
        );
    }

    internal static bool Passes(in CommandCaller caller) =>
        caller.IsConsole || caller.PromoteLevel >= MyPromoteLevel.Admin;

    /// <summary>Raises the commands registered now. Calling it again covers those added since.</summary>
    internal void Apply()
    {
        foreach (object root in (IEnumerable)enumerateRoots.Invoke(registry, null))
        {
            object overview = getOverview.Invoke(root, new object[] { null });
            Raise(defaultCommand.GetValue(overview));
            foreach (object command in (IEnumerable)commands.GetValue(overview))
                Raise(command);
        }
    }

    /// <summary>Gives the commands their own ranks back.</summary>
    internal void Release()
    {
        foreach (KeyValuePair<object, MyPromoteLevel> command in raised)
            minLevel.SetValue(command.Key, command.Value);
        raised.Clear();
    }

    private void Raise(object command)
    {
        if (command == null || raised.ContainsKey(command))
            return;
        MyPromoteLevel level = (MyPromoteLevel)minLevel.GetValue(command);
        if (level >= MyPromoteLevel.Admin)
            return;
        raised.Add(command, level);
        minLevel.SetValue(command, MyPromoteLevel.Admin);
    }

    private static T Need<T>(T member, string name)
        where T : class =>
        member ?? throw new MissingMemberException("Magnetar's command table changed: " + name);
}
