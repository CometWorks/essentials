using System.Collections.Generic;
using ServerPlugin;
using Shared.Config;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Which chat words are info commands and which one a chat line or a typed name selects: case and
/// surrounding spaces do not matter, the first word names the command, and the names the plugin's
/// own commands use are reserved.
/// </summary>
public sealed class InfoCommandRulesTests
{
    private static InfoCommand Info(string command, string chat = "text") =>
        new InfoCommand { Command = command, ChatResponse = chat };

    // configured names

    [Theory]
    [InlineData("!rules", "rules")]
    [InlineData("rules", "rules")]
    [InlineData("  !Rules  ", "Rules")]
    [InlineData("!discord-link", "discord-link")]
    [InlineData("!my_site2", "my_site2")]
    public void A_configured_name_loses_the_exclamation_mark_and_surrounding_spaces(
        string configured,
        string expected
    )
    {
        Assert.Equal(expected, InfoCommandRules.ConfiguredName(configured));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!")]
    [InlineData("!!")]
    [InlineData("!two words")]
    [InlineData("!a.b")]
    [InlineData("!a/b")]
    [InlineData("!ra$h")]
    public void A_configured_text_that_cannot_be_a_chat_word_has_no_name(string? configured)
    {
        Assert.Null(InfoCommandRules.ConfiguredName(configured!));
    }

    [Theory]
    [InlineData("ess")]
    [InlineData("ESS")]
    [InlineData("!Stone")]
    [InlineData("fixship")]
    [InlineData("fixshipmod")]
    [InlineData("fixshipmodid")]
    [InlineData("reload")]
    [InlineData("!help")]
    public void The_names_the_plugin_uses_itself_are_reserved(string configured)
    {
        Assert.Null(InfoCommandRules.ConfiguredName(configured));
    }

    [Theory]
    [InlineData("!rules")]
    [InlineData("  Rules ")]
    [InlineData("!my_site2")]
    public void A_name_that_can_answer_has_no_problem(string configured)
    {
        Assert.Null(InfoCommandRules.NameProblem(configured));
    }

    [Theory]
    [InlineData(null, "no name")]
    [InlineData("!", "no name")]
    [InlineData("!help", "'help' is a command of Essentials itself")]
    [InlineData("!two words", "spaces")]
    [InlineData("!a.b", "letters, digits")]
    public void A_name_that_cannot_answer_says_why(string? configured, string reason)
    {
        string? problem = InfoCommandRules.NameProblem(configured!);

        Assert.NotNull(problem);
        Assert.Contains(reason, problem, System.StringComparison.Ordinal);
        Assert.Null(InfoCommandRules.ConfiguredName(configured!));
    }

    [Fact]
    public void A_name_that_only_starts_like_a_reserved_name_is_not_reserved()
    {
        Assert.Equal("essence", InfoCommandRules.ConfiguredName("!essence"));
        Assert.Equal("helpme", InfoCommandRules.ConfiguredName("!helpme"));
        Assert.Equal("stones", InfoCommandRules.ConfiguredName("!stones"));
    }

    // the chat line

    [Theory]
    [InlineData("!rules", "rules")]
    [InlineData("!Rules", "Rules")]
    [InlineData("  !rules  ", "rules")]
    [InlineData("!rules please", "rules")]
    [InlineData("!rules\tplease", "rules")]
    [InlineData("!rules   a   b", "rules")]
    public void A_chat_line_asks_for_the_first_word_after_the_exclamation_mark(
        string line,
        string expected
    )
    {
        Assert.Equal(expected, InfoCommandRules.RequestedName(line));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("rules")]
    [InlineData("hello !rules")]
    [InlineData("!")]
    [InlineData("!   ")]
    [InlineData("! rules")]
    public void A_line_that_is_not_a_command_line_asks_for_nothing(string? line)
    {
        Assert.Null(InfoCommandRules.RequestedName(line!));
    }

    [Theory]
    [InlineData("rules", "rules")]
    [InlineData("!rules", "rules")]
    [InlineData("  !rules ", "rules")]
    [InlineData("!!rules", "rules")]
    [InlineData("! rules", "rules")]
    public void A_typed_name_may_have_the_exclamation_mark_and_spaces(string typed, string expected)
    {
        Assert.Equal(expected, InfoCommandRules.TypedName(typed));
    }

    [Fact]
    public void Nothing_typed_is_no_name()
    {
        Assert.Null(InfoCommandRules.TypedName(null!));
        Assert.Equal(string.Empty, InfoCommandRules.TypedName("   "));
    }

    // finding the command

    [Fact]
    public void A_command_is_found_by_its_name_in_any_case()
    {
        List<InfoCommand> commands = new List<InfoCommand> { Info("!Rules"), Info("discord") };

        Assert.True(InfoCommandRules.TryFind(commands, "rules", out InfoCommand found));
        Assert.Equal("!Rules", found.Command);
        Assert.True(InfoCommandRules.TryFind(commands, "DISCORD", out found));
        Assert.Equal("discord", found.Command);
        Assert.False(InfoCommandRules.TryFind(commands, "other", out _));
    }

    [Fact]
    public void A_command_with_nothing_to_answer_is_never_found()
    {
        List<InfoCommand> commands = new List<InfoCommand>
        {
            new InfoCommand { Command = "!empty" },
            new InfoCommand { Command = "!blank", ChatResponse = "  ", DialogResponse = "" },
        };

        Assert.False(InfoCommandRules.TryFind(commands, "empty", out _));
        Assert.False(InfoCommandRules.TryFind(commands, "blank", out _));
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("notification")]
    [InlineData("dialog")]
    [InlineData("url")]
    public void Any_one_kind_of_answer_is_enough(string kind)
    {
        InfoCommand command = new InfoCommand
        {
            Command = "!x",
            ChatResponse = kind == "chat" ? "a" : null!,
            NotificationResponse = kind == "notification" ? "a" : null!,
            DialogResponse = kind == "dialog" ? "a" : null!,
            URL = kind == "url" ? "https://example.com" : null!,
        };

        Assert.True(InfoCommandRules.HasResponse(command));
        Assert.True(InfoCommandRules.TryFind(new[] { command }, "x", out _));
    }

    [Fact]
    public void A_reserved_or_unusable_name_is_never_found_even_when_it_is_configured()
    {
        List<InfoCommand> commands = new List<InfoCommand> { Info("!ess"), Info("!two words"), Info("!reload") };

        Assert.False(InfoCommandRules.TryFind(commands, "ess", out _));
        Assert.False(InfoCommandRules.TryFind(commands, "two", out _));
        Assert.False(InfoCommandRules.TryFind(commands, "reload", out _));
    }

    [Fact]
    public void Nothing_configured_and_nothing_asked_find_nothing()
    {
        Assert.False(InfoCommandRules.TryFind(null!, "rules", out _));
        Assert.False(InfoCommandRules.TryFind(new List<InfoCommand>(), "rules", out _));
        Assert.False(InfoCommandRules.TryFind(new List<InfoCommand> { Info("!rules") }, "", out _));
        Assert.False(InfoCommandRules.TryFind(new List<InfoCommand> { Info("!rules") }, null!, out _));
    }

    [Fact]
    public void The_first_command_with_the_name_answers()
    {
        List<InfoCommand> commands = new List<InfoCommand>
        {
            Info("!rules", "first"),
            Info("!RULES", "second"),
        };

        Assert.True(InfoCommandRules.TryFind(commands, "rules", out InfoCommand found));
        Assert.Equal("first", found.ChatResponse);
    }
}
