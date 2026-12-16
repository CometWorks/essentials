using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ServerPlugin.Features.Grids;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// How the cleanup conditions read their arguments: numbers must be positive and finite, grid and
/// owner types must be known, a name pattern must be valid, and cleanup delete needs a condition.
/// A value that is not valid stops the command with a message.
/// </summary>
public sealed class CleanupConditionRulesTests
{
    [Theory]
    [InlineData("0", 0)]
    [InlineData("250", 250)]
    [InlineData(" 12 ", 12)]
    public void Count_ReadsAWholeNumber(string typed, int expected)
    {
        Assert.True(CleanupConditionRules.TryParseCount("blockslessthan", typed, out int count, out string? error));
        Assert.Equal(expected, count);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("-1")]
    public void Count_ANegativeNumberIsRefused(string typed)
    {
        Assert.False(CleanupConditionRules.TryParseCount("blocksgreaterthan", typed, out _, out string? error));
        Assert.Equal($"Condition 'blocksgreaterthan' needs a positive number, not '{typed}'.", error);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("")]
    [InlineData("99999999999")]
    public void Count_ANonNumberIsRefused(string typed)
    {
        Assert.False(CleanupConditionRules.TryParseCount("pculessthan", typed, out _, out string? error));
        Assert.Equal($"Condition 'pculessthan' could not read '{typed}' as a whole number.", error);
    }

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("5000", 5000.0)]
    [InlineData(" 12.5 ", 12.5)]
    [InlineData("1e3", 1000.0)]
    public void Distance_ReadsAPositiveNumberWithAnInvariantPoint(string typed, double expected)
    {
        Assert.True(
            CleanupConditionRules.TryParseDistance("playerdistancelessthan", typed, out double distance, out string? error)
        );
        Assert.Equal(expected, distance);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("-0.5")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public void Distance_NegativeNaNAndInfiniteValuesAreRefused(string typed)
    {
        Assert.False(
            CleanupConditionRules.TryParseDistance("centerdistancelessthan", typed, out _, out string? error)
        );
        Assert.Equal($"Condition 'centerdistancelessthan' needs a positive number, not '{typed}'.", error);
    }

    [Theory]
    [InlineData("far")]
    [InlineData("1,5")]
    [InlineData("")]
    public void Distance_ANonNumberIsRefused(string typed)
    {
        Assert.False(
            CleanupConditionRules.TryParseDistance("poweredgriddistancegreaterthan", typed, out _, out string? error)
        );
        Assert.Equal($"Condition 'poweredgriddistancegreaterthan' could not read '{typed}' as a number.", error);
    }

    [Fact]
    public void Distance_AnOverflowingNumberIsNeverAccepted()
    {
        // 1e400 is infinity on .NET Core and unreadable on .NET Framework; both are refused.
        Assert.False(CleanupConditionRules.TryParseDistance("centerdistancelessthan", "1e400", out _, out string? error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("large", "large")]
    [InlineData("SMALL", "small")]
    [InlineData(" Ship ", "ship")]
    [InlineData("Static", "static")]
    public void GridType_KnownTypesAreAcceptedInAnyCase(string typed, string expected)
    {
        Assert.True(CleanupConditionRules.TryParseGridType(typed, out string? gridType, out string? error));
        Assert.Equal(expected, gridType);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("station")]
    [InlineData("")]
    [InlineData("larg")]
    public void GridType_UnknownTypeStopsTheCommand(string typed)
    {
        Assert.False(CleanupConditionRules.TryParseGridType(typed, out string? gridType, out string? error));
        Assert.Null(gridType);
        Assert.Equal($"Unknown grid type '{typed}'. Use large, small, ship or static.", error);
    }

    [Fact]
    public void Name_IsARegexWithTheGivenTimeout()
    {
        TimeSpan timeout = TimeSpan.FromMilliseconds(250);

        Assert.True(CleanupConditionRules.TryCreateNameRegex("^Wreck \\d+$", timeout, out Regex? regex, out string? error));
        Assert.Null(error);
        Assert.NotNull(regex);
        Assert.Equal(timeout, regex.MatchTimeout);
        Assert.True(CleanupConditionRules.NameMatches(regex, "Wreck 42"));
        Assert.False(CleanupConditionRules.NameMatches(regex, "Wreck x"));
    }

    [Fact]
    public void Name_TheScanTimeoutIsOneSecond() =>
        Assert.Equal(TimeSpan.FromSeconds(1), CleanupConditionRules.NameMatchTimeout);

    [Theory]
    [InlineData("(")]
    [InlineData("[a-")]
    [InlineData("*abc")]
    public void Name_ABadPatternStopsTheCommand(string pattern)
    {
        Assert.False(
            CleanupConditionRules.TryCreateNameRegex(pattern, CleanupConditionRules.NameMatchTimeout, out Regex? regex, out string? error)
        );
        Assert.Null(regex);
        Assert.NotNull(error);
        Assert.StartsWith("Invalid regex: ", error);
    }

    [Fact]
    public void Name_AnEmptyNameNeverMatches()
    {
        Regex regex = new Regex(".*");

        Assert.False(CleanupConditionRules.NameMatches(regex, ""));
        Assert.False(CleanupConditionRules.NameMatches(regex, null));
    }

    [Fact]
    public void Name_APatternThatRunsTooLongSaysSoInsteadOfMatchingNothingQuietly()
    {
        RegexMatchTimeoutException timeout = new RegexMatchTimeoutException(
            "aaaa",
            "(a+)+$",
            TimeSpan.FromSeconds(1)
        );

        Assert.Equal(
            "Condition check failed: the name pattern ran longer than 1 s on one grid name and was stopped. Nothing was matched.",
            CleanupConditionRules.DescribeEvaluationFailure(timeout)
        );
    }

    [Fact]
    public void EvaluationFailure_NamesTheRootCause()
    {
        Exception failure = new InvalidOperationException(
            "outer",
            new ArgumentException("the real reason.")
        );

        Assert.Equal(
            "Condition check failed: the real reason. Nothing was matched.",
            CleanupConditionRules.DescribeEvaluationFailure(failure)
        );
    }

    [Fact]
    public void Delete_WithNoConditionIsRefused()
    {
        Assert.False(CleanupConditionRules.TryResolveDeleteConditions(new string[0], out IReadOnlyList<string> conditions, out string? refusal));
        Assert.Empty(conditions);
        Assert.Equal(CleanupConditionRules.DeleteNeedsCondition, refusal);
        Assert.StartsWith("Nothing was deleted.", refusal);
        Assert.Contains("cleanup delete all", refusal);
    }

    [Fact]
    public void Delete_ANullArgumentListIsRefusedToo()
    {
        Assert.False(CleanupConditionRules.TryResolveDeleteConditions(null, out _, out string? refusal));
        Assert.Equal(CleanupConditionRules.DeleteNeedsCondition, refusal);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ALL")]
    [InlineData("All")]
    public void Delete_AllMeansNoConditionAtAll(string typed)
    {
        Assert.True(CleanupConditionRules.TryResolveDeleteConditions(new[] { typed }, out IReadOnlyList<string> conditions, out string? refusal));
        Assert.Empty(conditions);
        Assert.Null(refusal);
    }

    [Fact]
    public void Delete_AllNextToAnotherWordIsNotTheAllKeyword()
    {
        string[] args = { "all", "name", "Wreck" };

        Assert.True(CleanupConditionRules.TryResolveDeleteConditions(args, out IReadOnlyList<string> conditions, out string? refusal));
        Assert.Equal(args, conditions);
        Assert.Null(refusal);
    }

    [Fact]
    public void Delete_OrdinaryConditionsPassThrough()
    {
        string[] args = { "blockslessthan", "10", "nopower" };

        Assert.True(CleanupConditionRules.TryResolveDeleteConditions(args, out IReadOnlyList<string> conditions, out string? refusal));
        Assert.Equal(args, conditions);
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData("ownedby", "nobody", true)]
    [InlineData("OwnedBy", "Nobody", true)]
    [InlineData(" ownedby ", " nobody ", true)]
    [InlineData("ownedby", "npc", false)]
    [InlineData("hasownertype", "nobody", false)]
    public void Notes_OnlyOwnedByNobodyIsWarnedAbout(string condition, string value, bool warned) =>
        Assert.Equal(warned, ConditionNotes.IsOwnedByNobody(condition, value));

    [Fact]
    public void Notes_AWholeRuleIsCheckedWordByWord()
    {
        Assert.Equal(
            ConditionNotes.OwnedByNobody,
            ConditionNotes.For(new[] { "notype", "Beacon", "ownedby", "nobody" })
        );
        Assert.Null(ConditionNotes.For(new[] { "hasownertype", "nobody", "ownedby", "npc" }));
        Assert.Null(ConditionNotes.For(null));
    }

    [Fact]
    public void Notes_TheWarningExplainsTheDifferenceToHasOwnerType()
    {
        Assert.Contains("no block has an owner", ConditionNotes.OwnedByNobody);
        Assert.Contains("HasOwnerType nobody", ConditionNotes.OwnedByNobody);
    }
}
