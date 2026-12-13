using System.Collections.Generic;
using ServerPlugin.Ports;

namespace Essentials.Tests.Fakes;

/// <summary>
/// An in-memory messenger behind the player messenger port. It sends nothing; it records every
/// chat line, notification and mission screen the commands asked for, in order, so a test can
/// assert what a command said and that a refused command said nothing.
/// </summary>
internal sealed class FakePlayerMessenger : IPlayerMessenger
{
    /// <summary>Every chat line sent, in order.</summary>
    public List<SentChat> Chats { get; } = new List<SentChat>();

    /// <summary>Every notification shown, in order.</summary>
    public List<SentNotification> Notifications { get; } = new List<SentNotification>();

    /// <summary>Every mission screen opened, in order.</summary>
    public List<SentMissionScreen> MissionScreens { get; } = new List<SentMissionScreen>();

    /// <summary>What a mission screen request answers: false makes the caller fall back to chat.</summary>
    public bool MissionScreenAvailable { get; set; } = true;

    /// <summary>How many chat lines, notifications and mission screens were sent in all.</summary>
    public int TotalCount => Chats.Count + Notifications.Count + MissionScreens.Count;

    public void SendChat(long identityId, string text, string author, string font) =>
        Chats.Add(new SentChat(identityId, text, author, font));

    public void ShowNotification(string text, int durationMs, string font, long identityId) =>
        Notifications.Add(new SentNotification(text, durationMs, font, identityId));

    public bool ShowMissionScreen(long identityId, string title, string objective, string body)
    {
        MissionScreens.Add(new SentMissionScreen(identityId, title, objective, body));
        return MissionScreenAvailable;
    }

    /// <summary>One chat line the commands sent.</summary>
    public sealed class SentChat
    {
        public SentChat(long identityId, string text, string author, string font)
        {
            IdentityId = identityId;
            Text = text;
            Author = author;
            Font = font;
        }

        public long IdentityId { get; }

        public string Text { get; }

        public string Author { get; }

        public string Font { get; }
    }

    /// <summary>One HUD notification the commands showed.</summary>
    public sealed class SentNotification
    {
        public SentNotification(string text, int durationMs, string font, long identityId)
        {
            Text = text;
            DurationMs = durationMs;
            Font = font;
            IdentityId = identityId;
        }

        public string Text { get; }

        public int DurationMs { get; }

        public string Font { get; }

        public long IdentityId { get; }
    }

    /// <summary>One mission screen the commands opened.</summary>
    public sealed class SentMissionScreen
    {
        public SentMissionScreen(long identityId, string title, string objective, string body)
        {
            IdentityId = identityId;
            Title = title;
            Objective = objective;
            Body = body;
        }

        public long IdentityId { get; }

        public string Title { get; }

        public string Objective { get; }

        public string Body { get; }
    }
}
