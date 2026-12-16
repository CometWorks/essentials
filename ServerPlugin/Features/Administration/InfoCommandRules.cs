using System;
using System.Collections.Generic;
using Shared.Config;

namespace ServerPlugin;

/// <summary>
/// Which chat words are info commands and which configured info command a chat line or a typed
/// name selects. Matching ignores case and surrounding spaces; the first word of a chat line
/// names the command and the rest is ignored. The names the plugin's own commands use are
/// reserved, so an info command can never take one over. None of this needs the game.
/// </summary>
internal static class InfoCommandRules
{
    // Roots the plugin or Magnetar answers itself; an info command with one of these names is ignored
    private static readonly string[] ReservedNames =
    {
        "ess",
        "stone",
        "fixship",
        "fixshipmod",
        "fixshipmodid",
        "reload",
        "help",
    };

    /// <summary>
    /// The name an info command is answered to, without the leading !, or null when the
    /// configured text cannot be a chat word: it is empty, reserved, or holds anything but
    /// letters, digits, - and _.
    /// </summary>
    /// <param name="configured">The Command text of the info command as configured.</param>
    internal static string ConfiguredName(string configured) =>
        NameProblem(configured) == null ? configured.Trim().TrimStart('!') : null;

    /// <summary>
    /// Why the configured text can never be answered, or null when it can. The words are the reason
    /// finished into a sentence, for example for an import report.
    /// </summary>
    /// <param name="configured">The Command text of the info command as configured.</param>
    internal static string NameProblem(string configured)
    {
        string name = configured?.Trim().TrimStart('!');
        if (string.IsNullOrEmpty(name))
            return "it has no name";

        if (IsReserved(name))
            return "'" + name + "' is a command of Essentials itself";

        foreach (char c in name)
        {
            if (char.IsWhiteSpace(c))
                return "Essentials answers the first word of a chat line, so a name with spaces never matches";

            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
                return "a name holds only letters, digits, - and _";
        }

        return null;
    }

    /// <summary>True when the name belongs to a command of the plugin itself.</summary>
    /// <param name="name">The name without the leading !.</param>
    internal static bool IsReserved(string name)
    {
        foreach (string reserved in ReservedNames)
        {
            if (string.Equals(name, reserved, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The word a chat line asks for: the text after the leading ! up to the first space, once
    /// surrounding spaces are cut. Null when the line is not a ! line or names nothing.
    /// </summary>
    /// <param name="text">The chat line.</param>
    internal static string RequestedName(string text)
    {
        string line = text?.Trim();
        if (string.IsNullOrEmpty(line) || line[0] != '!')
            return null;

        int end = 1;
        while (end < line.Length && !char.IsWhiteSpace(line[end]))
            end++;

        return end == 1 ? null : line.Substring(1, end - 1);
    }

    /// <summary>
    /// The name a typed text stands for when it is given to the info command itself: surrounding
    /// spaces and a leading ! are optional, as in the configuration.
    /// </summary>
    /// <param name="typed">The text the player typed after the command.</param>
    internal static string TypedName(string typed) => typed?.Trim().TrimStart('!').Trim();

    /// <summary>True when the info command has something to answer with.</summary>
    /// <param name="command">The configured info command.</param>
    internal static bool HasResponse(InfoCommand command) =>
        !string.IsNullOrWhiteSpace(command.ChatResponse)
        || !string.IsNullOrWhiteSpace(command.NotificationResponse)
        || !string.IsNullOrWhiteSpace(command.DialogResponse)
        || !string.IsNullOrWhiteSpace(command.URL);

    /// <summary>
    /// The configured info command that answers to the name, ignoring case, or null. Commands
    /// with nothing to answer and unusable names are never found.
    /// </summary>
    /// <param name="commands">The configured info commands, or null.</param>
    /// <param name="name">The name without the leading !.</param>
    /// <param name="found">The matching command.</param>
    internal static bool TryFind(IEnumerable<InfoCommand> commands, string name, out InfoCommand found)
    {
        found = default;
        if (commands == null || string.IsNullOrEmpty(name))
            return false;

        foreach (InfoCommand command in commands)
        {
            if (
                HasResponse(command)
                && string.Equals(ConfiguredName(command.Command), name, StringComparison.OrdinalIgnoreCase)
            )
            {
                found = command;
                return true;
            }
        }

        return false;
    }
}
