using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EssentialsQuasar.Discord;
using Quasar.Plugin.Abstractions.Discord;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// How a drained log entry becomes Discord messages: the server name as the sender, the ping line,
/// the cutting limits, the follow-up messages that carry a cut entry whole, the grouping of handlers
/// and the posting order. All of it is plain text and static helpers, so no bot is needed.
/// </summary>
public sealed class EssentialsLogFormatTests
{
    private static LogEntryView View(
        string message = "something happened",
        string kind = "entry",
        string level = "Error",
        string logger = "Essentials",
        string? title = null,
        string exceptionType = "",
        string exceptionMessage = "",
        string innerType = "",
        string innerMessage = "",
        string stackTrace = "",
        string exceptionFull = "",
        string server = "Test Server",
        int stackInlineLimit = EssentialsLogFormat.DefaultStackInlineLimit
    ) =>
        new LogEntryView(
            kind,
            server,
            level,
            logger,
            title,
            message,
            exceptionType,
            exceptionMessage,
            innerType,
            innerMessage,
            stackTrace,
            exceptionFull,
            stackInlineLimit
        );

    private static void AssertFits(IEnumerable<string> messages)
    {
        foreach (string message in messages)
        {
            Assert.True(message.Length <= EssentialsLogFormat.MessageLength, "A message has " + message.Length + " characters.");
            Assert.False(string.IsNullOrWhiteSpace(message));
            Assert.Equal(0, FenceCount(message) % 2);
        }
    }

    private static int FenceCount(string text)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf("```", index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += 3;
        }

        return count;
    }

    private static string Zws => "​";

    private static string Dot => " · ";

    [Fact]
    public void A_plain_entry_is_the_sender_the_level_and_logger_and_the_message_in_a_code_block()
    {
        List<string> messages = EssentialsLogFormat.Format(View(), false, "", "");

        Assert.Equal(
            "**Test Server**" + Dot + "Error" + Dot + "Essentials\n```\nsomething happened\n```",
            Assert.Single(messages)
        );
    }

    [Fact]
    public void The_server_name_leads_the_post_so_servers_can_share_a_channel()
    {
        string first = Assert.Single(EssentialsLogFormat.Format(View(server: "Survival 1"), false, "", ""));
        string second = Assert.Single(EssentialsLogFormat.Format(View(server: "Creative"), false, "", ""));

        Assert.StartsWith("**Survival 1**" + Dot, first);
        Assert.StartsWith("**Creative**" + Dot, second);
    }

    [Fact]
    public void The_server_name_is_kept_to_one_short_line_with_its_formatting_escaped()
    {
        string name = "My *bold* _server_\nwith `ticks`";
        string message = Assert.Single(EssentialsLogFormat.Format(View(server: name), false, "", ""));

        Assert.StartsWith("**My \\*bold\\* \\_server\\_ with \\`ticks\\`**" + Dot, message);

        string longName = new string('x', 300);
        string cut = Assert.Single(EssentialsLogFormat.Format(View(server: longName), false, "", ""));
        Assert.StartsWith("**" + new string('x', 79) + "…**" + Dot, cut);
    }

    [Fact]
    public void The_logger_name_is_escaped_and_kept_short()
    {
        string message = Assert.Single(
            EssentialsLogFormat.Format(View(logger: "My_Plugin*" + new string('y', 300)), false, "", "")
        );

        string header = message.Split('\n')[0];
        Assert.StartsWith("**Test Server**" + Dot + "Error" + Dot + "My\\_Plugin\\*yyy", header);
        Assert.EndsWith("…", header);
        Assert.True(header.Length < 260);
    }

    [Fact]
    public void Pings_come_first_as_role_and_user_mentions_and_leave_out_ids_that_are_not_numbers()
    {
        string message = Assert.Single(EssentialsLogFormat.Format(View(), false, "5, 006 x", "7,7 8"));

        Assert.StartsWith("<@&5> <@&6> <@7> <@8>\n**Test Server**" + Dot, message);
        Assert.Equal("<@&5> <@&6> <@7> <@8>", EssentialsLogFormat.PingText("5, 006 x", "7,7 8"));
        Assert.Equal("", EssentialsLogFormat.PingText("", null));
        Assert.Equal("", EssentialsLogFormat.PingText("abc", "-1"));
    }

    [Fact]
    public void A_handler_with_no_pings_posts_no_ping_line()
    {
        string message = Assert.Single(EssentialsLogFormat.Format(View(), false, "", ""));

        Assert.StartsWith("**Test Server**", message);
    }

    [Fact]
    public void A_great_many_pings_are_cut_so_the_message_still_fits()
    {
        string roles = string.Join(",", Enumerable.Range(0, 300).Select(i => (100000000000000000L + i).ToString()));

        List<string> messages = EssentialsLogFormat.Format(View(), false, roles, "");

        AssertFits(messages);
        Assert.True(EssentialsLogFormat.PingText(roles, "").Length <= 600);
    }

    [Fact]
    public void An_empty_message_says_so_and_a_code_fence_inside_a_message_is_broken_up()
    {
        string empty = Assert.Single(EssentialsLogFormat.Format(View(message: "  "), false, "", ""));
        Assert.EndsWith("\n*No message*", empty);

        string fenced = Assert.Single(EssentialsLogFormat.Format(View(message: "a ``` b"), false, "", ""));
        Assert.Contains("a `" + Zws + "`` b", fenced);
        Assert.Equal(2, FenceCount(fenced));
    }

    [Fact]
    public void A_message_over_the_limit_is_cut_and_the_whole_entry_follows()
    {
        string text = new string('m', 3000);

        List<string> messages = EssentialsLogFormat.Format(View(message: text), false, "", "");

        Assert.Equal(3, messages.Count);
        Assert.Contains(new string('m', EssentialsLogFormat.MessageLimit - 1) + "…", messages[0]);
        Assert.DoesNotContain(new string('m', EssentialsLogFormat.MessageLimit + 1), messages[0]);
        Assert.StartsWith("Full entry:\n```\n" + new string('m', EssentialsLogFormat.FollowUpLength), messages[1]);
        Assert.Equal("```\n" + new string('m', 3000 - EssentialsLogFormat.FollowUpLength) + "\n```", messages[2]);
        AssertFits(messages);
    }

    [Fact]
    public void A_message_exactly_at_the_limit_is_not_cut()
    {
        List<string> messages = EssentialsLogFormat.Format(
            View(message: new string('m', EssentialsLogFormat.MessageLimit)),
            false,
            "",
            ""
        );

        Assert.Single(messages);
        AssertFits(messages);
    }

    [Fact]
    public void An_entry_too_long_even_for_the_follow_ups_is_cut_and_says_how_much()
    {
        string text = new string('m', 20000);

        List<string> messages = EssentialsLogFormat.Format(View(message: text), false, "", "");

        Assert.Equal(1 + EssentialsLogFormat.MaxFollowUps, messages.Count);
        int sent = EssentialsLogFormat.FollowUpLength * EssentialsLogFormat.MaxFollowUps;
        Assert.EndsWith("\n…(cut, " + (20000 - sent) + " more characters)", messages[^1]);
        AssertFits(messages);
    }

    [Fact]
    public void An_exception_shows_its_type_and_message_and_the_inner_exception_it_came_from()
    {
        List<string> messages = EssentialsLogFormat.Format(
            View(
                message: "failed",
                exceptionType: "System.InvalidOperationException",
                exceptionMessage: "outer",
                innerType: "System.ArgumentException",
                innerMessage: "inner"
            ),
            false,
            "",
            ""
        );

        string first = messages[0];
        Assert.Contains("\n**System.InvalidOperationException**\n```\nouter\n```\n", first);
        Assert.EndsWith("Caused by **System.ArgumentException**: inner", first);
        Assert.Equal(2, messages.Count);
        Assert.Equal(
            "Full entry:\n```\nfailed\n\nSystem.InvalidOperationException: outer\nCaused by System.ArgumentException: inner\n```",
            messages[1]
        );
        AssertFits(messages);
    }

    [Fact]
    public void An_exception_without_an_inner_exception_fits_in_one_message()
    {
        List<string> messages = EssentialsLogFormat.Format(
            View(message: "failed", exceptionType: "System.IO.IOException", exceptionMessage: "disk"),
            false,
            "",
            ""
        );

        string only = Assert.Single(messages);
        Assert.EndsWith("**System.IO.IOException**\n```\ndisk\n```", only);
    }

    [Fact]
    public void An_exception_message_over_the_limit_is_cut_and_the_whole_entry_follows()
    {
        List<string> messages = EssentialsLogFormat.Format(
            View(
                message: "failed",
                exceptionType: "System.IO.IOException",
                exceptionMessage: new string('e', 800)
            ),
            false,
            "",
            ""
        );

        Assert.Equal(2, messages.Count);
        Assert.Contains(new string('e', EssentialsLogFormat.ExceptionMessageLimit - 1) + "…", messages[0]);
        Assert.Contains(new string('e', 800), messages[1]);
        AssertFits(messages);
    }

    [Fact]
    public void An_inner_message_over_the_limit_is_cut_in_the_first_message()
    {
        List<string> messages = EssentialsLogFormat.Format(
            View(
                message: "failed",
                exceptionType: "A",
                exceptionMessage: "a",
                innerType: "B",
                innerMessage: new string('i', 600)
            ),
            false,
            "",
            ""
        );

        Assert.Contains("Caused by **B**: " + new string('i', EssentialsLogFormat.InnerMessageLimit - 1) + "…", messages[0]);
        Assert.Contains(new string('i', 600), messages[1]);
    }

    [Fact]
    public void A_short_stack_trace_is_shown_when_the_handler_asks_for_it_and_hidden_when_it_does_not()
    {
        LogEntryView entry = View(
            message: "failed",
            exceptionType: "E",
            exceptionMessage: "m",
            stackTrace: "   at A.B()\n   at C.D()",
            exceptionFull: "E: m\n   at A.B()\n   at C.D()"
        );

        string with = Assert.Single(EssentialsLogFormat.Format(entry, true, "", ""));
        string without = Assert.Single(EssentialsLogFormat.Format(entry, false, "", ""));

        Assert.EndsWith("```\n   at A.B()\n   at C.D()\n```", with);
        Assert.DoesNotContain("at A.B()", without);
    }

    private static string Stack(int lines) =>
        string.Join("\n", Enumerable.Range(0, lines).Select(i => "   at Namespace.Type.Method" + i + "()"));

    [Fact]
    public void A_stack_trace_within_the_entrys_limit_is_shown_in_the_first_message()
    {
        string stack = Stack(40);
        LogEntryView entry = View(
            message: "failed",
            exceptionType: "E",
            exceptionMessage: "m",
            stackTrace: stack,
            exceptionFull: "E: m\n" + stack,
            stackInlineLimit: 2000
        );

        List<string> messages = EssentialsLogFormat.Format(entry, true, "", "");

        Assert.True(stack.Length > 1000 && stack.Length <= 2000);
        Assert.Contains("Method39", messages[0]);
        Assert.DoesNotContain("Stack trace follows.", messages[0]);
        Assert.Single(messages);
        AssertFits(messages);
    }

    [Fact]
    public void A_limit_of_zero_never_shows_the_stack_trace_in_the_first_message()
    {
        string stack = Stack(3);
        LogEntryView entry = View(
            message: "failed",
            exceptionType: "E",
            exceptionMessage: "m",
            stackTrace: stack,
            exceptionFull: "E: m\n" + stack,
            stackInlineLimit: 0
        );

        List<string> messages = EssentialsLogFormat.Format(entry, true, "", "");

        Assert.Contains("Stack trace follows.", messages[0]);
        Assert.DoesNotContain("Method0", messages[0]);
        Assert.Contains("Method2", messages[1]);
    }

    [Theory]
    [InlineData("{\"message\":\"m\"}", 2000)]
    [InlineData("{\"message\":\"m\",\"stackInlineLimit\":500}", 500)]
    [InlineData("{\"message\":\"m\",\"stackInlineLimit\":0}", 0)]
    [InlineData("{\"message\":\"m\",\"stackInlineLimit\":99999}", 2500)]
    [InlineData("{\"message\":\"m\",\"stackInlineLimit\":\"x\"}", 2000)]
    public void The_entry_carries_the_stack_limit_the_server_sent_or_the_default(string json, int expected)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);

        Assert.Equal(expected, EssentialsLogFormat.ParseEntry(document.RootElement, "S").StackInlineLimit);
    }

    [Fact]
    public void A_long_stack_trace_is_left_to_the_follow_up_messages()
    {
        string stack = string.Join("\n", Enumerable.Range(0, 40).Select(i => "   at Namespace.Type.Method" + i + "()"));
        LogEntryView entry = View(
            message: "failed",
            exceptionType: "E",
            exceptionMessage: "m",
            stackTrace: stack,
            exceptionFull: "E: m\n" + stack,
            stackInlineLimit: 1000
        );

        List<string> messages = EssentialsLogFormat.Format(entry, true, "", "");

        Assert.True(stack.Length > entry.StackInlineLimit);
        Assert.Contains("Stack trace follows.", messages[0]);
        Assert.DoesNotContain("Method0", messages[0]);
        Assert.Equal(2, messages.Count);
        Assert.Contains("Method39", messages[1]);
        AssertFits(messages);
    }

    [Fact]
    public void A_long_stack_trace_is_not_mentioned_when_the_handler_does_not_want_stack_traces()
    {
        string stack = new string('s', 3000);
        LogEntryView entry = View(
            message: "failed",
            exceptionType: "E",
            exceptionMessage: "m",
            stackTrace: stack,
            exceptionFull: "E: m\n" + stack
        );

        string only = Assert.Single(EssentialsLogFormat.Format(entry, false, "", ""));

        Assert.DoesNotContain("Stack trace", only);
    }

    [Fact]
    public void A_description_over_the_message_limit_is_cut_short_with_its_code_block_closed()
    {
        LogEntryView entry = View(
            message: new string('m', 1500),
            exceptionType: "System.InvalidOperationException",
            exceptionMessage: new string('e', 500),
            innerType: "System.ArgumentException",
            innerMessage: new string('i', 300)
        );

        List<string> messages = EssentialsLogFormat.Format(entry, false, "<ignored>", "");

        Assert.True(messages.Count >= 2);
        Assert.EndsWith("\nFull entry follows.", messages[0]);
        Assert.Equal(0, FenceCount(messages[0]) % 2);
        Assert.StartsWith("Full entry:\n```\n" + new string('m', 1500), messages[1]);
        AssertFits(messages);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1499)]
    [InlineData(1500)]
    [InlineData(1501)]
    [InlineData(2500)]
    [InlineData(6000)]
    [InlineData(12000)]
    public void Every_message_of_every_size_fits_in_discord_with_balanced_code_blocks(int length)
    {
        string text = string.Concat(Enumerable.Repeat("ab``` \n", length / 7 + 1)).Substring(0, length);
        foreach (bool stack in new[] { false, true })
        {
            LogEntryView entry = View(
                message: text,
                exceptionType: "System.Exception",
                exceptionMessage: text,
                innerType: length % 2 == 0 ? "System.ArgumentException" : "",
                innerMessage: text,
                stackTrace: text,
                exceptionFull: text
            );

            AssertFits(EssentialsLogFormat.Format(entry, stack, "1,2,3", "4"));
            AssertFits(EssentialsLogFormat.Format(View(message: text), stack, "", ""));
        }
    }

    [Fact]
    public void A_notice_is_the_sender_and_the_text_without_a_level_or_code_block()
    {
        string message = Assert.Single(
            EssentialsLogFormat.Format(
                View(
                    kind: "notice",
                    level: "Warning",
                    logger: "Essentials Discord",
                    message: "Rate limit reached for handler **Errors**. Dropped 2 log entries."
                ),
                false,
                "",
                ""
            )
        );

        Assert.Equal(
            "**Test Server**\nRate limit reached for handler **Errors**. Dropped 2 log entries.",
            message
        );
    }

    [Fact]
    public void A_test_message_has_the_test_title_and_its_pings()
    {
        string message = Assert.Single(
            EssentialsLogFormat.Format(
                View(
                    kind: "test",
                    title: "Test message",
                    logger: "Essentials Discord",
                    message: "Essentials can post to this channel.\nHandler: **Errors**\nLevels: Error to Fatal"
                ),
                false,
                "5",
                ""
            )
        );

        Assert.Equal(
            "<@&5>\n**Test Server**" + Dot + "Test message\nEssentials can post to this channel.\nHandler: **Errors**\nLevels: Error to Fatal",
            message
        );
    }

    [Fact]
    public void The_server_name_comes_from_the_response_then_from_quasar_then_from_the_plugin()
    {
        using JsonDocument named = JsonDocument.Parse("""{"serverName":" My World ","entries":[]}""");
        using JsonDocument unnamed = JsonDocument.Parse("""{"serverName":"","entries":[]}""");
        using JsonDocument old = JsonDocument.Parse("""{"entries":[]}""");

        Assert.Equal("My World", EssentialsLogFormat.ServerNameOf(named.RootElement, "Survival 1"));
        Assert.Equal("Survival 1", EssentialsLogFormat.ServerNameOf(unnamed.RootElement, " Survival 1 "));
        Assert.Equal("Survival 1", EssentialsLogFormat.ServerNameOf(old.RootElement, "Survival 1"));
        Assert.Equal("Essentials", EssentialsLogFormat.ServerNameOf(old.RootElement, ""));
        Assert.Equal("Essentials", EssentialsLogFormat.ServerNameOf(old.RootElement, null));
    }

    [Fact]
    public void An_entry_from_a_server_that_sends_only_the_exception_text_still_shows_it()
    {
        using JsonDocument document = JsonDocument.Parse(
            """{"level":"Error","logger":"Essentials","message":"failed","exception":"boom","handlers":[{"channelId":"111"}]}"""
        );

        LogEntryView view = EssentialsLogFormat.ParseEntry(document.RootElement, "S");

        Assert.Equal("Exception", view.ExceptionType);
        Assert.Equal("boom", view.ExceptionMessage);
        string only = Assert.Single(EssentialsLogFormat.Build(document.RootElement, "S")).Messages[0];
        Assert.Contains("**Exception**\n```\nboom\n```", only);
    }

    [Fact]
    public void An_entry_with_nothing_but_a_message_gets_the_defaults()
    {
        using JsonDocument document = JsonDocument.Parse("""{"message":"hello"}""");

        LogEntryView view = EssentialsLogFormat.ParseEntry(document.RootElement, "S");

        Assert.Equal("entry", view.Kind);
        Assert.Equal("Info", view.Level);
        Assert.Equal("Essentials", view.Logger);
        Assert.Null(view.Title);
        Assert.Equal("", view.ExceptionType);
    }

    [Fact]
    public void Handlers_with_the_same_pings_and_stack_setting_share_one_post()
    {
        using JsonDocument document = JsonDocument.Parse(
            """
            {"level":"Error","logger":"Essentials","message":"m","handlers":[
              {"channelId":"111","rolePings":"","userPings":"","includeStackTrace":false},
              {"channelId":"222","rolePings":"","userPings":"","includeStackTrace":false},
              {"channelId":" 111 ","rolePings":"","userPings":"","includeStackTrace":false},
              {"channelId":"333","rolePings":"9","userPings":"","includeStackTrace":false},
              {"channelId":"","rolePings":"","userPings":""},
              {"channelId":"444","rolePings":"","userPings":"","includeStackTrace":true}
            ]}
            """
        );

        List<LogPost> posts = EssentialsLogFormat.Build(document.RootElement, "S");

        Assert.Equal(3, posts.Count);
        Assert.Equal(new[] { "111", "222" }, posts[0].ChannelIds);
        Assert.Equal(new[] { "333" }, posts[1].ChannelIds);
        Assert.StartsWith("<@&9>\n", posts[1].Messages[0]);
        Assert.Equal(new[] { "444" }, posts[2].ChannelIds);
        Assert.DoesNotContain("<@&", posts[0].Messages[0]);
    }

    [Fact]
    public void An_entry_without_handlers_or_channels_has_nothing_to_post()
    {
        using JsonDocument none = JsonDocument.Parse("""{"message":"m"}""");
        using JsonDocument empty = JsonDocument.Parse("""{"message":"m","handlers":[]}""");
        using JsonDocument blank = JsonDocument.Parse("""{"message":"m","handlers":[{"channelId":"  "},5]}""");

        Assert.Empty(EssentialsLogFormat.Build(none.RootElement, "S"));
        Assert.Empty(EssentialsLogFormat.Build(empty.RootElement, "S"));
        Assert.Empty(EssentialsLogFormat.Build(blank.RootElement, "S"));
    }

    [Fact]
    public void A_post_reads_as_its_messages_joined()
    {
        LogPost post = new LogPost();
        post.Messages.Add("one");
        post.Messages.Add("two");

        Assert.Equal("one\n\ntwo", post.Text);
    }

    [Fact]
    public void Follow_ups_are_empty_for_no_text()
    {
        Assert.Empty(EssentialsLogFormat.FollowUps(""));
        Assert.Empty(EssentialsLogFormat.FollowUps("  \n"));
    }

    [Fact]
    public void Shorten_cuts_with_an_ellipsis_and_never_splits_a_surrogate_pair()
    {
        Assert.Equal("abc", EssentialsLogFormat.Shorten("abc", 3));
        Assert.Equal("ab…", EssentialsLogFormat.Shorten("abcdef", 3));
        Assert.Equal("a", EssentialsLogFormat.Shorten("abc", 1));
        Assert.Equal("", EssentialsLogFormat.Shorten("abc", 0));
        string pair = "a😀b";
        Assert.Equal("a…", EssentialsLogFormat.Shorten(pair, 3));
    }

    [Fact]
    public async Task Posting_sends_the_messages_in_order_and_stops_at_the_first_refusal()
    {
        RecordingChannels channels = new RecordingChannels { RefuseText = "two" };

        bool all = await EssentialsLogFormat.PostAsync(channels, "111", ["one", "two", "three"], CancellationToken.None);
        bool ok = await EssentialsLogFormat.PostAsync(channels, "222", ["a", "b"], CancellationToken.None);

        Assert.False(all);
        Assert.True(ok);
        Assert.Equal(
            new[] { "111:one", "111:two", "222:a", "222:b" },
            channels.Posts.ToArray()
        );
    }

    private sealed class RecordingChannels : IQuasarDiscordChannels
    {
        public List<string> Posts { get; } = [];

        public string? RefuseText { get; set; }

        public Task<bool> PostAsync(string channelId, string text, CancellationToken token)
        {
            Posts.Add(channelId + ":" + text);
            return Task.FromResult(text != RefuseText);
        }
    }
}
