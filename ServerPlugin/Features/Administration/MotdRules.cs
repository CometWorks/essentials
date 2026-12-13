using System;

namespace ServerPlugin.Features.Administration;

/// <summary>What the message of the day shows to one player.</summary>
internal enum MotdKind
{
    /// <summary>There is nothing to show.</summary>
    Nothing,

    /// <summary>A URL, opened in the Steam overlay.</summary>
    Url,

    /// <summary>A text, shown in a mission screen or in chat.</summary>
    Text,
}

/// <summary>The message of the day chosen for one player.</summary>
internal sealed class MotdChoice
{
    internal MotdChoice(MotdKind kind, string title, string text)
    {
        Kind = kind;
        Title = title;
        Text = text;
    }

    /// <summary>What to show.</summary>
    internal MotdKind Kind { get; }

    /// <summary>The mission screen title; empty when there is nothing to show.</summary>
    internal string Title { get; }

    /// <summary>The text for <see cref="MotdKind.Text"/>, the URL for <see cref="MotdKind.Url"/>.</summary>
    internal string Text { get; }
}

/// <summary>
/// Which message of the day a player gets and how its URL is written. The spawn message and the
/// motd command both ask this, so they cannot disagree; the parts that need the game (the Steam
/// overlay, the game's default message, the URL whitelist) are passed in or live in
/// <see cref="MotdFeature"/>.
/// </summary>
internal static class MotdRules
{
    internal const string Title = "Message Of The Day";
    internal const string NewUserTitle = "New User Message Of The Day";

    /// <summary>The word that stands for the player's name in a message.</summary>
    internal const string PlayerVariable = "%player%";

    private const string SteamLinkFilter = "https://steamcommunity.com/linkfilter/?url=";

    /// <summary>
    /// What a player is shown: a URL replaces the text, for everyone or only for new users; a new
    /// user gets the new user text when there is one; everyone else the text; and when none is set
    /// the game's own message of the day, which is not offered right after a session change
    /// because the game already shows it then.
    /// </summary>
    /// <param name="motd">The message for everyone.</param>
    /// <param name="newUserMotd">The message for a player never seen before.</param>
    /// <param name="motdUrl">The URL to open instead of showing a message.</param>
    /// <param name="newUserMotdUrl">When true the URL is for new users only.</param>
    /// <param name="isNewUser">True when the player has not been seen before.</param>
    /// <param name="playerName">The player's name for %player%; "player" when null.</param>
    /// <param name="onSessionChanged">True when the player has just joined.</param>
    /// <param name="defaultText">The game's own message of the day, asked only when nothing else is set.</param>
    internal static MotdChoice Choose(
        string motd,
        string newUserMotd,
        string motdUrl,
        bool newUserMotdUrl,
        bool isNewUser,
        string playerName,
        bool onSessionChanged,
        Func<string> defaultText
    )
    {
        bool hasUrl = !string.IsNullOrWhiteSpace(motdUrl);
        if (hasUrl && (!newUserMotdUrl || isNewUser))
            return new MotdChoice(MotdKind.Url, string.Empty, motdUrl.Trim());

        string name = playerName ?? "player";
        if (isNewUser && !string.IsNullOrWhiteSpace(newUserMotd))
            return new MotdChoice(MotdKind.Text, NewUserTitle, WithPlayer(newUserMotd, name));

        if (!string.IsNullOrWhiteSpace(motd))
            return new MotdChoice(MotdKind.Text, Title, WithPlayer(motd, name));

        // Right after joining the game shows its own message, so showing it again would double it
        if (onSessionChanged)
            return new MotdChoice(MotdKind.Nothing, string.Empty, string.Empty);

        string fallback = defaultText?.Invoke();
        return string.IsNullOrWhiteSpace(fallback)
            ? new MotdChoice(MotdKind.Nothing, string.Empty, string.Empty)
            : new MotdChoice(MotdKind.Text, Title, fallback);
    }

    /// <summary>The message with every %player% replaced by the player's name.</summary>
    internal static string WithPlayer(string message, string playerName) =>
        InvariantText.ReplaceOrdinal(message, PlayerVariable, playerName);

    /// <summary>
    /// The URL a player's Steam overlay is sent to: a whitelisted URL as it is, anything else
    /// through Steam's link filter, which shows a warning page first.
    /// </summary>
    /// <param name="url">The URL to open.</param>
    /// <param name="isWhitelisted">Whether the game opens this URL without a warning.</param>
    internal static string MakeUrl(string url, Func<string, bool> isWhitelisted) =>
        isWhitelisted(url) ? url : SteamLinkFilter + Uri.EscapeDataString(url);

    /// <summary>
    /// What a caller with no screen, the console, is told for a choice: the text, the URL, or
    /// that no message of the day is configured.
    /// </summary>
    /// <param name="choice">The choice made for the console.</param>
    internal static string ConsoleReply(MotdChoice choice) =>
        choice.Kind == MotdKind.Nothing ? "MOTD is not configured." : choice.Text;
}
