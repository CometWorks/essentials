using System;
using System.Collections.Generic;
using ServerPlugin.Features.Administration;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Which message of the day a player gets (new user text, %player%, the URL, the game's own
/// message when none is set) and how a URL is written for the Steam overlay. The spawn message and
/// the motd command both use these rules; the parts that need the game are replaced here.
/// </summary>
public sealed class MotdRulesTests
{
    private const string GameDefault = "Welcome to the game's own message";

    private static MotdChoice Choose(
        string motd = "",
        string newUserMotd = "",
        string motdUrl = "",
        bool newUserMotdUrl = false,
        bool isNewUser = false,
        string? playerName = "Alex",
        bool onSessionChanged = false,
        string? defaultText = GameDefault
    ) =>
        MotdRules.Choose(
            motd,
            newUserMotd,
            motdUrl,
            newUserMotdUrl,
            isNewUser,
            playerName!,
            onSessionChanged,
            () => defaultText!
        );

    private static void AssertText(MotdChoice choice, string title, string text)
    {
        Assert.Equal(MotdKind.Text, choice.Kind);
        Assert.Equal(title, choice.Title);
        Assert.Equal(text, choice.Text);
    }

    private static void AssertNothing(MotdChoice choice) =>
        Assert.Equal(MotdKind.Nothing, choice.Kind);

    // text

    [Fact]
    public void Everyone_gets_the_message_and_the_player_name_replaces_the_variable()
    {
        MotdChoice choice = Choose(motd: "Hello %player%, welcome. Bye %player%!");

        AssertText(choice, "Message Of The Day", "Hello Alex, welcome. Bye Alex!");
    }

    [Fact]
    public void A_new_user_gets_the_new_user_message_when_there_is_one()
    {
        MotdChoice choice = Choose(motd: "Hello", newUserMotd: "First time, %player%?", isNewUser: true);

        AssertText(choice, "New User Message Of The Day", "First time, Alex?");
    }

    [Fact]
    public void A_new_user_gets_the_message_for_everyone_when_there_is_no_new_user_message()
    {
        MotdChoice choice = Choose(motd: "Hello %player%", newUserMotd: "   ", isNewUser: true);

        AssertText(choice, "Message Of The Day", "Hello Alex");
    }

    [Fact]
    public void A_player_who_is_not_new_never_gets_the_new_user_message()
    {
        MotdChoice choice = Choose(motd: "Hello", newUserMotd: "First time", isNewUser: false);

        AssertText(choice, "Message Of The Day", "Hello");
    }

    [Fact]
    public void Without_a_name_the_variable_becomes_player()
    {
        MotdChoice choice = Choose(motd: "Hi %player%", playerName: null);

        AssertText(choice, "Message Of The Day", "Hi player");
    }

    [Fact]
    public void The_variable_is_replaced_in_the_exact_spelling_only()
    {
        MotdChoice choice = Choose(motd: "%PLAYER% %player%");

        AssertText(choice, "Message Of The Day", "%PLAYER% Alex");
    }

    // the game's own message

    [Fact]
    public void The_game_message_is_shown_when_none_is_set_and_the_player_did_not_just_join()
    {
        AssertText(Choose(), "Message Of The Day", GameDefault);
        AssertText(Choose(motd: "  ", newUserMotd: "  "), "Message Of The Day", GameDefault);
    }

    [Fact]
    public void The_game_message_is_not_doubled_right_after_joining()
    {
        AssertNothing(Choose(onSessionChanged: true));
    }

    [Fact]
    public void The_game_is_only_asked_for_its_message_when_nothing_else_is_set()
    {
        int asked = 0;
        Func<string> counting = () =>
        {
            asked++;
            return GameDefault;
        };

        MotdRules.Choose("Hello", "", "", false, false, "Alex", false, counting);
        MotdRules.Choose("", "New", "", false, true, "Alex", false, counting);
        MotdRules.Choose("", "", "https://example.com", false, false, "Alex", false, counting);
        MotdRules.Choose("", "", "", false, false, "Alex", true, counting);

        Assert.Equal(0, asked);

        MotdRules.Choose("", "", "", false, false, "Alex", false, counting);

        Assert.Equal(1, asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_game_message_shows_nothing(string defaultText)
    {
        AssertNothing(Choose(defaultText: defaultText));
    }

    [Fact]
    public void A_missing_way_to_read_the_game_message_shows_nothing()
    {
        MotdChoice choice = MotdRules.Choose("", "", "", false, false, "Alex", false, null!);

        AssertNothing(choice);
    }

    // the URL

    [Fact]
    public void A_url_replaces_the_text_for_everyone()
    {
        MotdChoice choice = Choose(
            motd: "Hello",
            newUserMotd: "First time",
            motdUrl: "  https://example.com/rules  ",
            isNewUser: true
        );

        Assert.Equal(MotdKind.Url, choice.Kind);
        Assert.Equal("https://example.com/rules", choice.Text);
    }

    [Fact]
    public void A_url_for_new_users_only_is_opened_for_a_new_user()
    {
        MotdChoice choice = Choose(
            motd: "Hello",
            motdUrl: "https://example.com",
            newUserMotdUrl: true,
            isNewUser: true
        );

        Assert.Equal(MotdKind.Url, choice.Kind);
    }

    [Fact]
    public void A_url_for_new_users_only_leaves_everyone_else_the_text()
    {
        MotdChoice choice = Choose(
            motd: "Hello %player%",
            motdUrl: "https://example.com",
            newUserMotdUrl: true,
            isNewUser: false
        );

        AssertText(choice, "Message Of The Day", "Hello Alex");
    }

    [Fact]
    public void A_url_for_new_users_only_leaves_everyone_else_the_game_message_when_no_text_is_set()
    {
        MotdChoice choice = Choose(motdUrl: "https://example.com", newUserMotdUrl: true, isNewUser: false);

        AssertText(choice, "Message Of The Day", GameDefault);
    }

    [Fact]
    public void A_blank_url_is_no_url()
    {
        MotdChoice choice = Choose(motd: "Hello", motdUrl: "   ");

        AssertText(choice, "Message Of The Day", "Hello");
    }

    [Fact]
    public void The_url_wins_even_right_after_joining()
    {
        MotdChoice choice = Choose(motdUrl: "https://example.com", onSessionChanged: true);

        Assert.Equal(MotdKind.Url, choice.Kind);
    }

    // writing the URL for the overlay

    [Fact]
    public void A_whitelisted_url_is_opened_as_it_is()
    {
        Assert.Equal(
            "https://steamcommunity.com/groups/example",
            MotdRules.MakeUrl("https://steamcommunity.com/groups/example", url => true)
        );
    }

    [Fact]
    public void Any_other_url_goes_through_steams_link_filter_with_the_address_escaped()
    {
        Assert.Equal(
            "https://steamcommunity.com/linkfilter/?url=https%3A%2F%2Fexample.com%2Fa%20b%3Fx%3D1%26y%3D2",
            MotdRules.MakeUrl("https://example.com/a b?x=1&y=2", url => false)
        );
    }

    [Fact]
    public void The_whitelist_is_asked_about_the_url_that_will_be_opened()
    {
        List<string> asked = new List<string>();

        MotdRules.MakeUrl(
            "https://example.com",
            url =>
            {
                asked.Add(url);
                return true;
            }
        );

        Assert.Equal(new[] { "https://example.com" }, asked);
    }

    // the console

    [Fact]
    public void The_console_is_told_the_text_the_url_or_that_nothing_is_set()
    {
        Assert.Equal("Hello player", MotdRules.ConsoleReply(Choose(motd: "Hello %player%", playerName: null)));
        Assert.Equal(
            "https://example.com",
            MotdRules.ConsoleReply(Choose(motdUrl: "https://example.com"))
        );
        Assert.Equal(GameDefault, MotdRules.ConsoleReply(Choose()));
        Assert.Equal("MOTD is not configured.", MotdRules.ConsoleReply(Choose(defaultText: "")));
    }
}
