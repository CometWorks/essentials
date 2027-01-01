using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PluginSdk.Commands;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// The host's chat aliases, such as "!claim" for "!ess claim". The host replaces them inside its
/// dispatcher, after the permission guard has seen the line, and has no public way to read them.
/// When the private fields below are gone, lines stay as typed and <see cref="GuardSelfCheck"/> refuses
/// the dispatcher.
/// </summary>
internal static class CommandAliases
{
    private const BindingFlags Members =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly FieldInfo Aliases = typeof(CommandDispatcher).GetField(
        "aliases",
        Members
    );
    private static readonly FieldInfo Source = AliasField("Source");
    private static readonly FieldInfo Target = AliasField("Target");

    /// <summary>
    /// The line the host runs for <paramref name="line"/>: with the alias at its start replaced once, as the
    /// host does it, or the same string when there is none.
    /// </summary>
    internal static string Expand(CommandDispatcher dispatcher, string line)
    {
        if (
            dispatcher == null
            || Source == null
            || Target == null
            || string.IsNullOrEmpty(line)
            || !CommandPermissions.IsCommandPrefix(line[0])
            || !(Aliases.GetValue(dispatcher) is object[] aliases)
            || aliases.Length == 0
        )
            return line;

        List<string> words = CommandPermissions.TokenizeLikeHost(line.Substring(1));
        // The host keeps the longest alias first
        foreach (object alias in aliases)
        {
            string[] source = (string[])Source.GetValue(alias);
            if (words.Take(source.Length).SequenceEqual(source, StringComparer.OrdinalIgnoreCase))
                return "!"
                    + string.Join(
                        " ",
                        ((string[])Target.GetValue(alias))
                            .Concat(words.Skip(source.Length))
                            .Select(Quote)
                            .ToArray()
                    );
        }

        return line;
    }

    /// <summary>The running server's dispatcher, or null when it cannot be found.</summary>
    internal static CommandDispatcher HostDispatcher()
    {
        ICommandRegistrar host = ServerCommands.Registrar;
        return host?.GetType()
                .GetFields(Members)
                .FirstOrDefault(field => field.FieldType == typeof(CommandDispatcher))
                ?.GetValue(host) as CommandDispatcher;
    }

    private static FieldInfo AliasField(string name)
    {
        FieldInfo field = Aliases?.FieldType.GetElementType()?.GetField(name, Members);
        return field?.FieldType == typeof(string[]) ? field : null;
    }

    private static string Quote(string word) =>
        "\"" + word.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
