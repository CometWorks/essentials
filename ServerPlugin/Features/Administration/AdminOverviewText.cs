using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using PluginSdk.Commands;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// The text of !ess admin: the admin commands the caller may run, read from the command
/// attributes themselves so the list cannot name a command that does not exist or miss a new one.
/// </summary>
internal static class AdminOverviewText
{
    private const int LineWidth = 100;
    private static readonly char[] Space = { ' ' };
    private static List<(string Word, MyPromoteLevel Level)> cached;

    /// <summary>Each word after admin with the lowest level that runs any command starting with it.</summary>
    public static List<(string Word, MyPromoteLevel Level)> Entries(Assembly assembly)
    {
        Dictionary<string, MyPromoteLevel> words = new Dictionary<string, MyPromoteLevel>(
            StringComparer.OrdinalIgnoreCase
        );

        foreach (Type type in assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(CommandModule).IsAssignableFrom(type))
                continue;

            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                CommandAttribute command = method.GetCustomAttribute<CommandAttribute>(false);
                if (command == null)
                    continue;

                string[] path = command.Command.Split(Space, StringSplitOptions.RemoveEmptyEntries);
                if (path.Length < 2 || !string.Equals(path[0], "admin", StringComparison.OrdinalIgnoreCase))
                    continue;

                // A command without a Permission attribute needs Admin.
                MyPromoteLevel level =
                    method.GetCustomAttribute<PermissionAttribute>(false)?.Level ?? MyPromoteLevel.Admin;
                string word = path[1];
                if (!words.TryGetValue(word, out MyPromoteLevel known) || level < known)
                    words[word] = level;
            }
        }

        return words.Select(pair => (pair.Key, pair.Value)).ToList();
    }

    /// <summary>The overview for the plugin's own commands.</summary>
    public static List<string> Describe(MyPromoteLevel caller)
    {
        cached ??= Entries(typeof(AdminOverviewText).Assembly);
        return Describe(cached, caller);
    }

    public static List<string> Describe(
        IEnumerable<(string Word, MyPromoteLevel Level)> entries,
        MyPromoteLevel caller
    )
    {
        List<string> lines = new List<string> { "Admin commands (use !ess admin <command>):" };

        foreach (
            IGrouping<MyPromoteLevel, (string Word, MyPromoteLevel Level)> group in entries
                .Where(entry => caller >= entry.Level)
                .GroupBy(entry => entry.Level)
                .OrderBy(group => group.Key)
        )
        {
            lines.Add($"{group.Key} and above:");
            StringBuilder line = new StringBuilder("  ");
            List<string> sorted = group.Select(entry => entry.Word).ToList();
            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string word in sorted)
            {
                if (line.Length > 2 && line.Length + word.Length + 2 > LineWidth)
                {
                    lines.Add(line.ToString().TrimEnd(',', ' '));
                    line.Clear().Append("  ");
                }

                line.Append(word).Append(", ");
            }

            if (line.Length > 2)
                lines.Add(line.ToString().TrimEnd(',', ' '));
        }

        lines.Add("Commands above your rank are refused. Use !ess help <command> for the usage of one.");
        return lines;
    }
}
