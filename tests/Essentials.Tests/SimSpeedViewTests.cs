using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using EssentialsQuasar.Browser;
using EssentialsQuasar.Ui;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The logic of the Sim Speed tab of the Essentials page: which auto commands it shows, how a new
/// event looks, how the Duration and the Cooldown are read and written, and the messages. The
/// logic is plain code on JSON nodes, so it runs here without a browser.
/// </summary>
public sealed class SimSpeedViewTests
{
    [Theory]
    [InlineData("""{"Trigger":"SimSpeed"}""", true)]
    [InlineData("""{"Trigger":"simspeed"}""", true)]
    [InlineData("""{"Trigger":" SimSpeed "}""", true)]
    [InlineData("""{"Trigger":7}""", true)]
    [InlineData("""{"Trigger":"Timed"}""", false)]
    [InlineData("""{"Trigger":"Disabled"}""", false)]
    [InlineData("""{"Trigger":2}""", false)]
    [InlineData("""{"Trigger":null}""", false)]
    [InlineData("""{"Name":"No trigger"}""", false)]
    [InlineData("""{"Trigger":true}""", false)]
    [InlineData("""["SimSpeed"]""", false)]
    [InlineData("\"SimSpeed\"", false)]
    public void OnlyAnObjectWithTheSimSpeedTriggerIsASimSpeedEvent(string json, bool expected)
    {
        Assert.Equal(expected, SimSpeedView.IsSimSpeed(JsonNode.Parse(json)));
    }

    [Fact]
    public void ANodeThatIsNotThereIsNotASimSpeedEvent()
    {
        Assert.False(SimSpeedView.IsSimSpeed(null));
    }

    [Fact]
    public void TheViewKeepsTheSimSpeedEventsInListOrder()
    {
        JsonArray items = Parse(
            """
            [{"Name":"A","Trigger":"Timed"},
             {"Name":"B","Trigger":"SimSpeed"},
             {"Name":"C","Trigger":"Disabled"},
             {"Name":"D","Trigger":"SimSpeed"},
             null,
             {"Name":"E","Trigger":7}]
            """
        );

        Assert.Equal(new[] { 1, 3, 5 }, SimSpeedView.Indexes(items).ToArray());
        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, SimSpeedView.Names(items).ToArray());
    }

    [Fact]
    public void AnEmptyListHasNoSimSpeedEvents()
    {
        Assert.Empty(SimSpeedView.Indexes(new JsonArray()));
        Assert.Empty(SimSpeedView.Names(new JsonArray()));
    }

    [Fact]
    public void ChangingTheTriggerMovesAnEventIntoOrOutOfTheView()
    {
        JsonArray items = Parse("""[{"Name":"A","Trigger":"Timed"},{"Name":"B","Trigger":"SimSpeed"}]""");
        Assert.Equal(new[] { 1 }, SimSpeedView.Indexes(items).ToArray());

        ((JsonObject)items[0]!)["Trigger"] = "SimSpeed";
        ((JsonObject)items[1]!)["Trigger"] = "Disabled";

        Assert.Equal(new[] { 0 }, SimSpeedView.Indexes(items).ToArray());
    }

    [Fact]
    public void TheViewRejectsMissingArguments()
    {
        Assert.Throws<ArgumentNullException>(() => SimSpeedView.Indexes(null!));
        Assert.Throws<ArgumentNullException>(() => SimSpeedView.Names(null!));
        Assert.Throws<ArgumentNullException>(() => SimSpeedView.NewEvent(null!));
        Assert.Throws<ArgumentNullException>(() => SimSpeedView.Defaults(null!));
    }

    [Fact]
    public void ANewEventHasTheDefaults()
    {
        JsonObject item = SimSpeedView.Defaults();

        Assert.Equal("", Text(item, "Id"));
        Assert.Equal("Sim speed event", Text(item, "Name"));
        Assert.Equal("SimSpeed", Text(item, "Trigger"));
        Assert.Equal("LessThan", Text(item, "Compare"));
        Assert.Equal("00:00:30", Text(item, "Interval"));
        Assert.Equal("All", Text(item, "DayOfWeek"));
        Assert.Equal(0.7, item["TriggerRatio"]!.GetValue<double>());
        Assert.Equal(5.0, item["TriggerCount"]!.GetValue<double>());
        Assert.False(item["HysteresisEnabled"]!.GetValue<bool>());
        Assert.Equal(0.7, item["HysteresisRatio"]!.GetValue<double>());
        Assert.Empty(Assert.IsType<JsonArray>(item["Steps"]));
        Assert.True(SimSpeedView.IsSimSpeed(item));
    }

    [Fact]
    public void ANewEventSerialisesTheMembersTheServerReads()
    {
        JsonObject item = SimSpeedView.Defaults("Lag");

        Assert.Equal(
            """{"Id":"","Name":"Lag","Trigger":"SimSpeed","Compare":"LessThan","Interval":"00:00:30","DayOfWeek":"All","TriggerRatio":0.7,"TriggerCount":5,"HysteresisEnabled":false,"HysteresisRatio":0.7,"Steps":[]}""",
            item.ToJsonString()
        );
    }

    [Fact]
    public void ANewEventHasOnlyTheMissingStepsAsAProblem()
    {
        Assert.Equal(new[] { SimSpeedView.NoStepsMessage }, SimSpeedView.Problems(SimSpeedView.Defaults()).ToArray());
    }

    [Fact]
    public void ANewEventGetsAFreeNameThatCountsUp()
    {
        Assert.Equal("Sim speed event", Text(SimSpeedView.NewEvent([]), "Name"));
        Assert.Equal(
            "Sim speed event 2",
            Text(SimSpeedView.NewEvent(["Sim speed event"]), "Name")
        );
        Assert.Equal(
            "Sim speed event 3",
            Text(SimSpeedView.NewEvent(["SIM SPEED EVENT", "sim speed event 2"]), "Name")
        );
        Assert.Equal(
            "Sim speed event",
            Text(SimSpeedView.NewEvent(["Restart", "Sim speed event 2"]), "Name")
        );
    }

    [Fact]
    public void ACaptionIsTheNameOrANumberedFallback()
    {
        Assert.Equal("Lag", SimSpeedView.Caption(Parse1("""{"Name":"Lag"}"""), 1));
        Assert.Equal("Sim speed event 3", SimSpeedView.Caption(Parse1("""{"Name":"  "}"""), 3));
        Assert.Equal("Sim speed event 1", SimSpeedView.Caption(new JsonObject(), 1));
    }

    [Theory]
    [InlineData("00:00:05", 5L)]
    [InlineData("00:00:00", 0L)]
    [InlineData("01:02:03", 3723L)]
    [InlineData("1:2:3", 3723L)]
    [InlineData("00:01:00", 60L)]
    [InlineData("00:59:59", 3599L)]
    [InlineData("24:00:00", 86400L)]
    [InlineData("100:00:00", 360000L)]
    [InlineData(" 00:00:05 ", 5L)]
    public void ADurationIsReadAsWholeSeconds(string text, long seconds)
    {
        Assert.True(SimSpeedView.TryParseDuration(text, out long parsed));
        Assert.Equal(seconds, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("5")]
    [InlineData("00:05")]
    [InlineData("00:00:05:00")]
    [InlineData("-00:00:05")]
    [InlineData("00:-1:05")]
    [InlineData("+00:00:05")]
    [InlineData("00:00:60")]
    [InlineData("00:60:00")]
    [InlineData("00:00:05.5")]
    [InlineData("00:00:0x5")]
    [InlineData("ab:cd:ef")]
    [InlineData("abc")]
    [InlineData("00::05")]
    [InlineData("00:00:")]
    [InlineData("1,000:00:00")]
    [InlineData("000000:00:00")]
    public void ATextThatIsNotAPositiveHhMmSsIsRefused(string? text)
    {
        Assert.False(SimSpeedView.TryParseDuration(text, out long parsed));
        Assert.Equal(0, parsed);
    }

    [Theory]
    [InlineData(5.0, "00:00:05")]
    [InlineData(0.0, "00:00:00")]
    [InlineData(3723.0, "01:02:03")]
    [InlineData(60.0, "00:01:00")]
    [InlineData(86400.0, "24:00:00")]
    [InlineData(4.4, "00:00:04")]
    [InlineData(4.5, "00:00:05")]
    [InlineData(4.6, "00:00:05")]
    [InlineData(0.4, "00:00:00")]
    [InlineData(0.5, "00:00:01")]
    [InlineData(-1.0, "00:00:00")]
    [InlineData(-0.2, "00:00:00")]
    [InlineData(double.NaN, "00:00:00")]
    [InlineData(double.PositiveInfinity, "00:00:00")]
    [InlineData(double.NegativeInfinity, "00:00:00")]
    public void SecondsAreShownRoundedToTheNearestSecond(double seconds, string expected)
    {
        Assert.Equal(expected, SimSpeedView.FormatDuration(seconds));
    }

    [Fact]
    public void AHugeNumberOfSecondsIsCappedAndStaysReadable()
    {
        string text = SimSpeedView.FormatDuration(1e300);

        Assert.Equal("99999:59:59", text);
        Assert.True(SimSpeedView.TryParseDuration(text, out long seconds));
        Assert.Equal(359999999L, seconds);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(59L)]
    [InlineData(60L)]
    [InlineData(3599L)]
    [InlineData(3600L)]
    [InlineData(3723L)]
    [InlineData(86399L)]
    [InlineData(123456L)]
    public void ADurationSurvivesAWriteAndARead(long seconds)
    {
        Assert.True(SimSpeedView.TryParseDuration(SimSpeedView.FormatDuration(seconds), out long parsed));
        Assert.Equal(seconds, parsed);
    }

    [Fact]
    public void TheDurationFieldShowsTheStoredSecondsWhateverTheirNumberType()
    {
        JsonObject item = new();
        Assert.Equal("00:00:00", SimSpeedView.DurationText(item));

        item["TriggerCount"] = JsonValue.Create(30);
        Assert.Equal("00:00:30", SimSpeedView.DurationText(item));

        item["TriggerCount"] = JsonValue.Create(90L);
        Assert.Equal("00:01:30", SimSpeedView.DurationText(item));

        item["TriggerCount"] = JsonValue.Create(3723.4);
        Assert.Equal("01:02:03", SimSpeedView.DurationText(item));

        item["TriggerCount"] = Parse1("""{"TriggerCount":12.5}""")["TriggerCount"]!.DeepClone();
        Assert.Equal("00:00:13", SimSpeedView.DurationText(item));

        item["TriggerCount"] = JsonValue.Create("soon");
        Assert.Equal("00:00:00", SimSpeedView.DurationText(item));
    }

    [Fact]
    public void AnEditedDurationIsStoredAsSeconds()
    {
        JsonObject item = SimSpeedView.Defaults();

        Assert.Null(SimSpeedView.ApplyDuration(item, "00:01:30"));
        Assert.Equal(90.0, item["TriggerCount"]!.GetValue<double>());

        Assert.Null(SimSpeedView.ApplyDuration(item, "01:02:03"));
        Assert.Equal(3723.0, item["TriggerCount"]!.GetValue<double>());

        Assert.Null(SimSpeedView.ApplyDuration(item, "00:00:00"));
        Assert.Equal(0.0, item["TriggerCount"]!.GetValue<double>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-00:00:05")]
    [InlineData("5")]
    [InlineData("00:00:61")]
    public void ARefusedDurationKeepsTheStoredSecondsAndSaysWhy(string text)
    {
        JsonObject item = SimSpeedView.Defaults();

        Assert.Equal(SimSpeedView.DurationMessage, SimSpeedView.ApplyDuration(item, text));
        Assert.Equal(5.0, item["TriggerCount"]!.GetValue<double>());
    }

    [Theory]
    [InlineData("00:00:30", "00:00:30")]
    [InlineData("00:10:30", "00:10:30")]
    [InlineData("0:0:1", "0:0:1")]
    [InlineData("  00:10:30  ", "00:10:30")]
    [InlineData("23:59:59", "23:59:59")]
    [InlineData("1.02:03:04", "1.02:03:04")]
    [InlineData("1:02:03:04", "1.02:03:04")]
    [InlineData("0:01:02:03", "01:02:03")]
    [InlineData("7:00:00:00", "7.00:00:00")]
    public void ACooldownIsStoredAsTypedOrInTheFormEveryParserReads(string text, string stored)
    {
        Assert.True(SimSpeedView.TryNormalizeCooldown(text, out string normalized));
        Assert.Equal(stored, normalized);
        Assert.True(SimSpeedView.TryParseCooldown(normalized, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    [InlineData("00:00:00")]
    [InlineData("0:0:0")]
    [InlineData("0:00:00:00")]
    [InlineData("24:00:00")]
    [InlineData("00:60:00")]
    [InlineData("00:00:60")]
    [InlineData("1:24:00:00")]
    [InlineData("30")]
    [InlineData("00:30")]
    [InlineData("-00:00:30")]
    [InlineData("00:00:30.5")]
    [InlineData("1:2:3:4:5")]
    [InlineData("1.2.3:4:5")]
    [InlineData("x.00:00:30")]
    [InlineData("soon")]
    [InlineData("1000:00:00:00")]
    public void ACooldownThatIsNotATimeOfAtLeastOneSecondIsRefused(string? text)
    {
        Assert.False(SimSpeedView.TryNormalizeCooldown(text, out string normalized));
        Assert.Equal("", normalized);
    }

    [Fact]
    public void ACooldownIsReadAsATime()
    {
        Assert.True(SimSpeedView.TryParseCooldown("00:10:30", out TimeSpan span));
        Assert.Equal(new TimeSpan(0, 10, 30), span);

        Assert.True(SimSpeedView.TryParseCooldown("2:03:04:05", out span));
        Assert.Equal(new TimeSpan(2, 3, 4, 5), span);

        Assert.True(SimSpeedView.TryParseCooldown("00:00:00", out span));
        Assert.Equal(TimeSpan.Zero, span);
    }

    [Fact]
    public void AnEditedCooldownIsStoredInTheInterval()
    {
        JsonObject item = SimSpeedView.Defaults();

        Assert.Null(SimSpeedView.ApplyCooldown(item, "00:10:30"));
        Assert.Equal("00:10:30", Text(item, "Interval"));

        Assert.Null(SimSpeedView.ApplyCooldown(item, "1:02:03:04"));
        Assert.Equal("1.02:03:04", Text(item, "Interval"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("00:00:00")]
    [InlineData("abc")]
    [InlineData("25:00:00")]
    public void ARefusedCooldownKeepsTheStoredIntervalAndSaysWhy(string text)
    {
        JsonObject item = SimSpeedView.Defaults();

        Assert.Equal(SimSpeedView.CooldownMessage, SimSpeedView.ApplyCooldown(item, text));
        Assert.Equal("00:00:30", Text(item, "Interval"));
    }

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("1", 1.0)]
    [InlineData("0.7", 0.7)]
    [InlineData(" 0.5 ", 0.5)]
    [InlineData(".25", 0.25)]
    [InlineData("5e-1", 0.5)]
    public void ARatioFromZeroToOneIsAccepted(string text, double expected)
    {
        Assert.True(SimSpeedView.TryParseRatio(text, out double ratio));
        Assert.Equal(expected, ratio);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("1.01")]
    [InlineData("-0.1")]
    [InlineData("2")]
    [InlineData("70%")]
    [InlineData("0,7")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e400")]
    public void ARatioOutsideZeroToOneOrNotANumberIsRefused(string? text)
    {
        Assert.False(SimSpeedView.TryParseRatio(text, out double ratio));
        Assert.Equal(0.0, ratio);
    }

    [Fact]
    public void AnEditedRatioIsStoredAndARefusedOneIsNot()
    {
        JsonObject item = SimSpeedView.Defaults();

        Assert.Null(SimSpeedView.ApplyRatio(item, SimSpeedView.RatioMember, "0.45"));
        Assert.Equal(0.45, item["TriggerRatio"]!.GetValue<double>());

        Assert.Equal(
            SimSpeedView.RatioMessage,
            SimSpeedView.ApplyRatio(item, SimSpeedView.RatioMember, "1.5")
        );
        Assert.Equal(0.45, item["TriggerRatio"]!.GetValue<double>());

        Assert.Null(SimSpeedView.ApplyRatio(item, SimSpeedView.RecoveryMember, "0.9"));
        Assert.Equal(0.9, item["HysteresisRatio"]!.GetValue<double>());

        Assert.Equal(
            SimSpeedView.RecoveryMessage,
            SimSpeedView.ApplyRatio(item, SimSpeedView.RecoveryMember, "-1")
        );
        Assert.Equal(0.9, item["HysteresisRatio"]!.GetValue<double>());
    }

    [Fact]
    public void TheMessagesNameTheFieldAndTheRule()
    {
        Assert.Contains("Threshold Ratio", SimSpeedView.RatioMessage, StringComparison.Ordinal);
        Assert.Contains("0 to 1", SimSpeedView.RatioMessage, StringComparison.Ordinal);
        Assert.Contains("Recovery Ratio", SimSpeedView.RecoveryMessage, StringComparison.Ordinal);
        Assert.Contains("0 to 1", SimSpeedView.RecoveryMessage, StringComparison.Ordinal);
        Assert.Contains("HH:MM:SS", SimSpeedView.DurationMessage, StringComparison.Ordinal);
        Assert.Contains("Cooldown", SimSpeedView.CooldownMessage, StringComparison.Ordinal);
        Assert.Contains("00:00:01", SimSpeedView.CooldownMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void TurningTheHysteresisOnWritesTheRecoveryRatioTheServerWouldUse()
    {
        JsonObject item = Parse1("""{"Trigger":"SimSpeed","HysteresisEnabled":false}""");
        Assert.False(SimSpeedView.IsHysteresisOn(item));

        SimSpeedView.ApplyHysteresis(item, true);

        Assert.True(SimSpeedView.IsHysteresisOn(item));
        Assert.Equal(0.7, item["HysteresisRatio"]!.GetValue<double>());
    }

    [Fact]
    public void TurningTheHysteresisOnKeepsARecoveryRatioThatIsSet()
    {
        JsonObject item = Parse1("""{"HysteresisEnabled":false,"HysteresisRatio":0.9}""");

        SimSpeedView.ApplyHysteresis(item, true);

        Assert.Equal(0.9, item["HysteresisRatio"]!.GetValue<double>());
    }

    [Fact]
    public void TurningTheHysteresisOnReplacesARecoveryRatioOfZero()
    {
        JsonObject item = Parse1("""{"HysteresisRatio":0}""");

        SimSpeedView.ApplyHysteresis(item, true);

        Assert.Equal(0.7, item["HysteresisRatio"]!.GetValue<double>());
    }

    [Fact]
    public void TurningTheHysteresisOffKeepsTheRecoveryRatio()
    {
        JsonObject item = Parse1("""{"HysteresisEnabled":true,"HysteresisRatio":0.9}""");

        SimSpeedView.ApplyHysteresis(item, false);

        Assert.False(SimSpeedView.IsHysteresisOn(item));
        Assert.Equal(0.9, item["HysteresisRatio"]!.GetValue<double>());
    }

    [Fact]
    public void TheRecoveryFieldShowsWhatTheServerUsesWhenNoneIsSet()
    {
        Assert.Equal("0.7", SimSpeedView.RatioText(new JsonObject(), SimSpeedView.RecoveryMember));
        Assert.Equal(
            "0.7",
            SimSpeedView.RatioText(Parse1("""{"HysteresisRatio":0}"""), SimSpeedView.RecoveryMember)
        );
        Assert.Equal(
            "0.85",
            SimSpeedView.RatioText(Parse1("""{"HysteresisRatio":0.85}"""), SimSpeedView.RecoveryMember)
        );
        Assert.Equal("0", SimSpeedView.RatioText(new JsonObject(), SimSpeedView.RatioMember));
        Assert.Equal(
            "0.55",
            SimSpeedView.RatioText(Parse1("""{"TriggerRatio":0.55}"""), SimSpeedView.RatioMember)
        );
    }

    [Fact]
    public void StoredValuesInRangeHaveNoProblem()
    {
        JsonObject item = Parse1(
            """
            {"Trigger":"SimSpeed","Compare":"GreaterThan","TriggerRatio":1,"TriggerCount":0,
             "Interval":"1.00:00:00","HysteresisRatio":0,
             "Steps":[{"Action":"Command","Command":"!notify hi","Delay":"00:00:10"}]}
            """
        );

        Assert.Empty(SimSpeedView.Problems(item));
    }

    [Fact]
    public void StoredValuesOutOfRangeAreReportedInFieldOrder()
    {
        JsonObject item = Parse1(
            """
            {"Trigger":"SimSpeed","Compare":"Equal","TriggerRatio":1.5,"TriggerCount":-3,
             "Interval":"soon","HysteresisRatio":2,"Steps":[]}
            """
        );

        Assert.Equal(
            new[]
            {
                SimSpeedView.CompareMessage,
                SimSpeedView.RatioMessage,
                SimSpeedView.DurationMessage,
                SimSpeedView.CooldownMessage,
                SimSpeedView.RecoveryMessage,
                SimSpeedView.NoStepsMessage,
            },
            SimSpeedView.Problems(item).ToArray()
        );
    }

    [Fact]
    public void ANumericEqualCompareIsReportedToo()
    {
        Assert.Equal(SimSpeedView.CompareMessage, SimSpeedView.CompareProblem(Parse1("""{"Compare":2}""")));
        Assert.Null(SimSpeedView.CompareProblem(Parse1("""{"Compare":0}""")));
        Assert.Null(SimSpeedView.CompareProblem(Parse1("""{"Compare":"LessThan"}""")));
        Assert.Null(SimSpeedView.CompareProblem(new JsonObject()));
    }

    [Fact]
    public void ARatioThatIsNotANumberIsAProblem()
    {
        Assert.Equal(
            SimSpeedView.RatioMessage,
            SimSpeedView.RatioProblem(Parse1("""{"TriggerRatio":"0.5"}"""))
        );
        Assert.Null(SimSpeedView.RatioProblem(Parse1("""{"TriggerRatio":null}""")));
        Assert.Null(SimSpeedView.RatioProblem(new JsonObject()));
        Assert.Null(SimSpeedView.RecoveryProblem(Parse1("""{"HysteresisRatio":1}""")));
        Assert.Equal(
            SimSpeedView.RecoveryMessage,
            SimSpeedView.RecoveryProblem(Parse1("""{"HysteresisRatio":-0.5}"""))
        );
    }

    [Fact]
    public void ANameMustBeThereAndUniqueInTheWholeList()
    {
        JsonArray items = Parse(
            """
            [{"Name":"Lag","Trigger":"SimSpeed"},
             {"Name":"lag","Trigger":"Timed"},
             {"Name":"  ","Trigger":"SimSpeed"},
             {"Name":"Other","Trigger":"SimSpeed"},
             {"Trigger":"SimSpeed"}]
            """
        );

        Assert.Equal(SimSpeedView.NameTakenMessage, SimSpeedView.NameProblem(items, 0));
        Assert.Equal(SimSpeedView.NameTakenMessage, SimSpeedView.NameProblem(items, 1));
        Assert.Equal(SimSpeedView.NameRequiredMessage, SimSpeedView.NameProblem(items, 2));
        Assert.Null(SimSpeedView.NameProblem(items, 3));
        Assert.Equal(SimSpeedView.NameRequiredMessage, SimSpeedView.NameProblem(items, 4));
        Assert.Null(SimSpeedView.NameProblem(items, 5));
        Assert.Null(SimSpeedView.NameProblem(items, -1));
    }

    [Fact]
    public void AnEventWithStepsHasNoStepsProblem()
    {
        Assert.Null(
            SimSpeedView.StepsProblem(Parse1("""{"Steps":[{"Command":"!ess status"}]}"""))
        );
        Assert.Equal(SimSpeedView.NoStepsMessage, SimSpeedView.StepsProblem(Parse1("""{"Steps":[]}""")));
        Assert.Equal(SimSpeedView.NoStepsMessage, SimSpeedView.StepsProblem(new JsonObject()));
    }

    [Fact]
    public void NumbersAreReadWhateverTheirType()
    {
        Assert.True(SimSpeedView.TryNumber(JsonValue.Create(3), out double number));
        Assert.Equal(3.0, number);
        Assert.True(SimSpeedView.TryNumber(JsonValue.Create(4L), out number));
        Assert.Equal(4.0, number);
        Assert.True(SimSpeedView.TryNumber(JsonValue.Create(0.25), out number));
        Assert.Equal(0.25, number);
        Assert.True(SimSpeedView.TryNumber(JsonNode.Parse("7"), out number));
        Assert.Equal(7.0, number);
        Assert.False(SimSpeedView.TryNumber(JsonValue.Create("7"), out number));
        Assert.False(SimSpeedView.TryNumber(null, out number));
        Assert.False(SimSpeedView.TryNumber(new JsonObject(), out number));
        Assert.Equal(0.0, number);
    }

    [Fact]
    public void ACloneKeepsTheSimSpeedTriggerAndEveryHysteresisSetting()
    {
        JsonArray items = Parse(
            """
            [{"Id":"s","Name":"Lag","Trigger":"SimSpeed","Compare":"LessThan","Interval":"00:10:30",
              "TriggerRatio":0.6,"TriggerCount":15,"HysteresisEnabled":true,"HysteresisRatio":0.85,
              "Steps":[{"Action":"Command","Command":"!notify hi","Delay":"00:00:10"}]}]
            """
        );

        int position = ListEntryCloner.Clone(items, 0, Fields());

        Assert.Equal(1, position);
        JsonObject copy = (JsonObject)items[1]!;
        Assert.True(SimSpeedView.IsSimSpeed(copy));
        Assert.Equal("SimSpeed", Text(copy, "Trigger"));
        Assert.Equal("Lag copy", Text(copy, "Name"));
        Assert.Equal("", Text(copy, "Id"));
        Assert.True(copy["HysteresisEnabled"]!.GetValue<bool>());
        Assert.Equal(0.85, copy["HysteresisRatio"]!.GetValue<double>());
        Assert.Equal(15.0, copy["TriggerCount"]!.GetValue<double>());
        Assert.Equal("00:10:30", Text(copy, "Interval"));
        Assert.Equal(new[] { 0, 1 }, SimSpeedView.Indexes(items).ToArray());
    }

    [Fact]
    public void ACloneOfEveryOtherTriggerStillStartsDisabled()
    {
        foreach (string trigger in new[] { "Timed", "OnStart", "Vote", "Scheduled", "Disabled" })
        {
            JsonArray items = Parse($$"""[{"Name":"A","Trigger":"{{trigger}}","Interval":"01:00:00"}]""");

            ListEntryCloner.Clone(items, 0, Fields());

            Assert.Equal("Disabled", Text((JsonObject)items[1]!, "Trigger"));
            Assert.Empty(SimSpeedView.Indexes(items));
        }
    }

    private static JsonArray Parse(string json) => (JsonArray)JsonNode.Parse(json)!;

    private static JsonObject Parse1(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static string Text(JsonObject entry, string name) => entry[name]!.GetValue<string>();

    private static List<OptionFieldDto> Fields() =>
    [
        Field("Id", "string"),
        Field("Name", "string"),
        Field("Trigger", "enum", "Disabled", "OnStart", "Timed", "Scheduled", "Vote", "SimSpeed"),
        Field("Compare", "enum", "LessThan", "GreaterThan", "Equal"),
        Field("Interval", "string"),
        Field("TriggerRatio", "float"),
        Field("TriggerCount", "double"),
        Field("HysteresisEnabled", "bool"),
        Field("HysteresisRatio", "float"),
        Field("Steps", "list"),
    ];

    private static OptionFieldDto Field(string name, string kind, params string[] enumValues) =>
        new()
        {
            Name = name,
            Label = name,
            Kind = kind,
            EnumValues = enumValues.ToList(),
        };
}
