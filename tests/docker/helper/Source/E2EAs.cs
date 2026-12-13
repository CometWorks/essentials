using System;
using System.Collections.Generic;
using System.Text;
using PluginSdk.Commands;
using VRage.Game.ModAPI;

namespace E2EHelper;

/// <summary>
/// Runs a command line as a made-up caller. There is no character and no connection: the caller
/// is plain data that the command dispatcher reads, and the replies are collected in a list.
/// </summary>
internal static class E2EAs
{
    private const ulong SteamIdBase = 76561198000000000UL;

    private const long SteamIdSpan = 1000000L;

    private const string OwnPrefix = "!e2e";

    private static readonly char[] QuoteTriggers = { ' ', '\t', '"', '\\' };

    private static bool running;

    public static JsonObject Run(long identityId, string levelName, string[] lineWords)
    {
        E2EWorld.RequireSession();
        MyPromoteLevel level = ParseLevel(levelName);
        if (lineWords.Length == 0)
            throw new E2EFailure("the command line is missing");
        if (running || string.Equals(lineWords[0], OwnPrefix, StringComparison.OrdinalIgnoreCase))
            throw new E2EFailure("!e2e commands cannot be run through !e2e as");

        string line = JoinWords(lineWords);
        CommandCaller caller = new CommandCaller(
            SteamIdFor(identityId),
            identityId,
            "E2E-" + ArgParse.Inv(identityId),
            level,
            isConsole: false
        );
        CollectingResponder responder = new CollectingResponder();
        bool handled;
        running = true;
        try
        {
            handled = ServerCommands.Execute(line, caller, responder);
        }
        finally
        {
            running = false;
        }

        return JsonObject.Ok().Bool("handled", handled).Strs("replies", responder.Replies);
    }

    private static MyPromoteLevel ParseLevel(string name)
    {
        // Enum.TryParse also accepts numbers, so the first character must be a letter, and the
        // parsed value must be a named level.
        if (
            string.IsNullOrEmpty(name)
            || !char.IsLetter(name[0])
            || !Enum.TryParse(name, true, out MyPromoteLevel level)
            || !Enum.IsDefined(typeof(MyPromoteLevel), level)
        )
            throw new E2EFailure("the level must be None, Scripter, Moderator, SpaceMaster, Admin or Owner");
        return level;
    }

    // 76561198000000000 + identityId modulo 1000000, kept positive for a negative id.
    private static ulong SteamIdFor(long identityId)
    {
        long offset = ((identityId % SteamIdSpan) + SteamIdSpan) % SteamIdSpan;
        return SteamIdBase + (ulong)offset;
    }

    // The command parser took the quotes and escapes off the words, so words that hold spaces
    // or quote characters are quoted and escaped again to give the target command the same words.
    private static string JoinWords(IEnumerable<string> words)
    {
        StringBuilder line = new StringBuilder();
        foreach (string word in words)
        {
            if (line.Length > 0)
                line.Append(' ');
            AppendWord(line, word);
        }

        return line.ToString();
    }

    private static void AppendWord(StringBuilder line, string word)
    {
        if (word.Length > 0 && word.IndexOfAny(QuoteTriggers) < 0)
        {
            line.Append(word);
            return;
        }

        line.Append('"');
        foreach (char c in word)
        {
            if (c == '"' || c == '\\')
                line.Append('\\');
            line.Append(c);
        }

        line.Append('"');
    }

    private sealed class CollectingResponder : ICommandResponder
    {
        public List<string> Replies { get; } = new List<string>();

        public void Send(in CommandReply reply, in CommandCaller caller)
        {
            if (reply.HasContent)
                Replies.Add(reply.Text);
        }
    }
}
