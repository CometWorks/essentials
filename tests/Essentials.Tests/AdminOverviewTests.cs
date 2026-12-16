using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Support;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>The text of !ess admin: only commands that exist, only those the caller may run.</summary>
public class AdminOverviewTests
{
    private static List<(string Word, MyPromoteLevel Level)> Entries() =>
        AdminOverviewText.Entries(typeof(EssentialsCommandModule).Assembly);

    private static HashSet<string> Words(IEnumerable<string> lines) =>
        lines
            .Skip(1)
            .Where(line => line.StartsWith("  ", System.StringComparison.Ordinal))
            .SelectMany(line => line.Split(',').Select(word => word.Trim()))
            .Where(word => word.Length > 0)
            .ToHashSet(System.StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Every_listed_word_is_a_real_admin_command_and_none_is_missing()
    {
        HashSet<string> real = Entries().Select(entry => entry.Word).ToHashSet(System.StringComparer.OrdinalIgnoreCase);

        HashSet<string> listed = Words(AdminOverviewText.Describe(Entries(), MyPromoteLevel.Owner));

        Assert.Equal(
            real.OrderBy(word => word, System.StringComparer.Ordinal),
            listed.OrderBy(word => word, System.StringComparer.Ordinal)
        );
        Assert.DoesNotContain("listrunningauto", listed);
        Assert.Contains("fixship", listed);
        Assert.Contains("cleanup", listed);
        Assert.Contains("blocks", listed);
    }

    [Fact]
    public void A_caller_sees_only_the_commands_their_rank_may_run()
    {
        IReadOnlyList<(string Word, MyPromoteLevel Level)> entries = Entries();

        foreach (MyPromoteLevel level in new[] { MyPromoteLevel.Moderator, MyPromoteLevel.SpaceMaster, MyPromoteLevel.Admin })
        {
            HashSet<string> listed = Words(AdminOverviewText.Describe(entries, level));

            Assert.All(
                entries.Where(entry => listed.Contains(entry.Word)),
                entry => Assert.True(entry.Level <= level, $"{entry.Word} needs {entry.Level}, shown to {level}")
            );
            Assert.All(
                entries.Where(entry => entry.Level <= level),
                entry => Assert.Contains(entry.Word, listed)
            );
        }
    }

    [Fact]
    public void A_moderator_sees_fewer_commands_than_an_admin()
    {
        int moderator = Words(AdminOverviewText.Describe(Entries(), MyPromoteLevel.Moderator)).Count;
        int admin = Words(AdminOverviewText.Describe(Entries(), MyPromoteLevel.Admin)).Count;

        Assert.InRange(moderator, 1, admin - 1);
    }

    [Fact]
    public void A_command_without_a_permission_attribute_counts_as_admin()
    {
        var entries = new List<(string Word, MyPromoteLevel Level)>
        {
            ("kick", MyPromoteLevel.Moderator),
            ("wipe", MyPromoteLevel.Admin),
        };

        Assert.DoesNotContain("wipe", Words(AdminOverviewText.Describe(entries, MyPromoteLevel.SpaceMaster)));
        Assert.Contains("wipe", Words(AdminOverviewText.Describe(entries, MyPromoteLevel.Admin)));
    }

    [Fact]
    public void Long_lists_wrap_below_the_line_width()
    {
        var entries = Enumerable
            .Range(0, 60)
            .Select(i => ("command" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), MyPromoteLevel.Admin))
            .ToList();

        List<string> lines = AdminOverviewText.Describe(entries, MyPromoteLevel.Admin);

        Assert.All(lines, line => Assert.True(line.Length <= 110, line));
        Assert.True(lines.Count > 5);
    }
}
