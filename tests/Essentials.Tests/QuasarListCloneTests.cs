using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using EssentialsQuasar.Browser;
using EssentialsQuasar.Ui;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The Clone button of the Essentials page's list editors: where the copy goes, how names and ids
/// stay unique, which members the copy resets, and that it never shares a node with the original.
/// The logic is a plain helper, so it runs here without a browser.
/// </summary>
public sealed class QuasarListCloneTests
{
    private static readonly string[] TriggerValues =
    [
        "Disabled",
        "OnStart",
        "Timed",
        "SimSpeed",
    ];

    [Fact]
    public void AFreeNameGetsTheCopySuffix()
    {
        Assert.Equal("Night restart copy", ListEntryCloner.UniqueName([], "Night restart"));
        Assert.Equal(
            "Night restart copy",
            ListEntryCloner.UniqueName(["Night restart"], "Night restart")
        );
    }

    [Fact]
    public void ATakenNameCountsUpFromTwo()
    {
        Assert.Equal(
            "A copy 2",
            ListEntryCloner.UniqueName(["A", "A copy"], "A")
        );
        Assert.Equal(
            "A copy 3",
            ListEntryCloner.UniqueName(["A", "A copy", "A copy 2"], "A")
        );
        Assert.Equal(
            "A copy 4",
            ListEntryCloner.UniqueName(["A copy 3", "A copy", "A copy 2", "A"], "A")
        );
    }

    [Fact]
    public void ANameIsComparedWithoutRegardToCase()
    {
        Assert.Equal("Foo copy 2", ListEntryCloner.UniqueName(["FOO COPY"], "Foo"));
    }

    [Fact]
    public void AnEmptyNameBecomesCopy()
    {
        Assert.Equal("copy", ListEntryCloner.UniqueName([], ""));
        Assert.Equal("copy", ListEntryCloner.UniqueName([""], "   "));
        Assert.Equal("copy 2", ListEntryCloner.UniqueName(["copy"], ""));
    }

    [Fact]
    public void SurroundingSpacesAreNotCopied()
    {
        Assert.Equal("Foo copy", ListEntryCloner.UniqueName([], "  Foo  "));
    }

    [Fact]
    public void ACloneIsInsertedDirectlyAfterTheOriginal()
    {
        JsonArray items = Parse(
            """[{"Name":"A","Action":"On"},{"Name":"B","Action":"Off"},{"Name":"C","Action":"On"}]"""
        );

        int position = ListEntryCloner.Clone(items, 1, PresetFields());

        Assert.Equal(2, position);
        Assert.Equal(4, items.Count);
        Assert.Equal("A|B|B copy|C", Names(items));
        Assert.Equal("Off", Text(At(items, 2), "Action"));
    }

    [Fact]
    public void TheCloneNameIsUniqueInTheWholeList()
    {
        JsonArray items = Parse("""[{"Name":"A"},{"Name":"A copy"}]""");

        Assert.Equal(1, ListEntryCloner.Clone(items, 0, PresetFields()));
        Assert.Equal("A|A copy 2|A copy", Names(items));

        Assert.Equal(1, ListEntryCloner.Clone(items, 0, PresetFields()));
        Assert.Equal("A|A copy 3|A copy 2|A copy", Names(items));

        Assert.Equal(4, ListEntryCloner.Clone(items, 3, PresetFields()));
        Assert.Equal("A copy copy", Text(At(items, 4), "Name"));
    }

    [Fact]
    public void TheCloneIsADeepCopyThatSharesNothingWithTheOriginal()
    {
        JsonArray items = Parse(
            """[{"Name":"A","Action":"On","Items":[{"Value":"x","Delay":"00:00:01"}]}]"""
        );

        ListEntryCloner.Clone(items, 0, PresetFields());

        JsonObject original = At(items, 0);
        JsonObject copy = At(items, 1);
        Assert.NotSame(original, copy);
        Assert.NotSame(original["Items"], copy["Items"]);
        Assert.NotSame(((JsonArray)original["Items"]!)[0], ((JsonArray)copy["Items"]!)[0]);

        At((JsonArray)copy["Items"]!, 0)["Value"] = "y";
        ((JsonArray)copy["Items"]!).Add(new JsonObject { ["Value"] = "z" });
        copy["Action"] = "Off";

        Assert.Equal("x", Text(At((JsonArray)original["Items"]!, 0), "Value"));
        Assert.Single((JsonArray)original["Items"]!);
        Assert.Equal("On", Text(original, "Action"));
    }

    [Fact]
    public void TheIdOfAnAutoCommandIsClearedSoTheServerMakesANewOne()
    {
        JsonArray items = Parse("""[{"Id":"abc123","Name":"Restart","Trigger":"Timed"}]""");

        ListEntryCloner.Clone(items, 0, AutoCommandFields());

        Assert.Equal("abc123", Text(At(items, 0), "Id"));
        Assert.Equal("", Text(At(items, 1), "Id"));
        Assert.Equal("Restart copy", Text(At(items, 1), "Name"));
    }

    [Fact]
    public void ACloneOfAnAutoCommandStartsDisabledUnlessItIsASimSpeedEvent()
    {
        JsonArray items = Parse("""[{"Id":"a","Name":"Restart","Trigger":"Timed","Interval":"01:00:00"}]""");

        ListEntryCloner.Clone(items, 0, AutoCommandFields());

        Assert.Equal("Timed", Text(At(items, 0), "Trigger"));
        Assert.Equal("Disabled", Text(At(items, 1), "Trigger"));
        Assert.Equal("01:00:00", Text(At(items, 1), "Interval"));
    }

    [Fact]
    public void ASimSpeedCloneKeepsItsTriggerAndItsSettings()
    {
        JsonArray items = Parse(
            """
            [{"Id":"s","Name":"Lag","Trigger":"SimSpeed","Compare":"LessThan",
              "TriggerRatio":0.5,"TriggerCount":30,
              "Steps":[{"Action":"Announce","Command":"Slow","Delay":"00:00:05"}]}]
            """
        );

        ListEntryCloner.Clone(items, 0, AutoCommandFields());

        JsonObject copy = At(items, 1);
        Assert.Equal("SimSpeed", Text(copy, "Trigger"));
        Assert.Equal("Lag copy", Text(copy, "Name"));
        Assert.Equal("", Text(copy, "Id"));
        Assert.Equal("LessThan", Text(copy, "Compare"));
        Assert.Equal(0.5, copy["TriggerRatio"]!.GetValue<double>());
        Assert.Equal(30.0, copy["TriggerCount"]!.GetValue<double>());
        JsonArray steps = (JsonArray)copy["Steps"]!;
        Assert.Single(steps);
        Assert.Equal("Slow", Text(At(steps, 0), "Command"));
    }

    [Fact]
    public void ASimSpeedCloneCopiesTheHysteresisSettings()
    {
        JsonArray items = Parse(
            """
            [{"Id":"s","Name":"Lag","Trigger":"SimSpeed","Compare":"GreaterThan",
              "Interval":"00:10:30","HysteresisEnabled":true,"HysteresisRatio":0.85}]
            """
        );

        ListEntryCloner.Clone(items, 0, AutoCommandFields());

        JsonObject copy = At(items, 1);
        Assert.True(copy["HysteresisEnabled"]!.GetValue<bool>());
        Assert.Equal(0.85, copy["HysteresisRatio"]!.GetValue<double>());
        Assert.Equal("GreaterThan", Text(copy, "Compare"));
        Assert.Equal("00:10:30", Text(copy, "Interval"));

        copy["HysteresisEnabled"] = false;
        copy["HysteresisRatio"] = 0.5;
        Assert.True(At(items, 0)["HysteresisEnabled"]!.GetValue<bool>());
        Assert.Equal(0.85, At(items, 0)["HysteresisRatio"]!.GetValue<double>());
    }

    [Fact]
    public void ASimSpeedCloneStaysASimSpeedEventWhateverWayTheTriggerIsWritten()
    {
        JsonArray items = Parse(
            """[{"Name":"Lag","Trigger":"simspeed"},{"Name":"Numeric","Trigger":7}]"""
        );

        ListEntryCloner.Clone(items, 0, AutoCommandFields());
        ListEntryCloner.Clone(items, 2, AutoCommandFields());

        Assert.Equal("simspeed", Text(At(items, 1), "Trigger"));
        Assert.Equal(7, At(items, 3)["Trigger"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("Timed")]
    [InlineData("OnStart")]
    [InlineData("Disabled")]
    [InlineData("SimSpeedy")]
    public void ACloneOfAnyOtherTriggerStillStartsDisabled(string trigger)
    {
        JsonArray items = Parse($$"""[{"Name":"A","Trigger":"{{trigger}}","TriggerCount":30}]""");

        ListEntryCloner.Clone(items, 0, AutoCommandFields());

        Assert.Equal("Disabled", Text(At(items, 1), "Trigger"));
        Assert.Equal(30.0, At(items, 1)["TriggerCount"]!.GetValue<double>());
    }

    [Fact]
    public void OnlyAListWithADisabledTriggerStartsDisabled()
    {
        Assert.True(ListEntryCloner.CopyStartsDisabled(AutoCommandFields()));
        Assert.False(ListEntryCloner.CopyStartsDisabled(PresetFields()));
        Assert.False(ListEntryCloner.CopyStartsDisabled([]));
        Assert.False(
            ListEntryCloner.CopyStartsDisabled([Field("Trigger", "enum", "On", "Off")])
        );
        Assert.False(
            ListEntryCloner.CopyStartsDisabled([Field("Trigger", "string")])
        );

        JsonArray items = Parse("""[{"Trigger":"On"}]""");
        ListEntryCloner.Clone(items, 0, [Field("Trigger", "enum", "On", "Off")]);
        Assert.Equal("On", Text(At(items, 1), "Trigger"));
    }

    [Fact]
    public void AListWithoutNameOrIdIsCopiedAsItIs()
    {
        JsonArray items = Parse(
            """[{"Condition":"nopower","Parameter":"5","Delay":"00:00:10"},{"Condition":"x","Parameter":"","Delay":"00:00:01"}]"""
        );
        List<OptionFieldDto> fields =
        [
            Field("Condition", "string"),
            Field("Parameter", "string"),
            Field("Delay", "string"),
        ];

        int position = ListEntryCloner.Clone(items, 0, fields);

        Assert.Equal(1, position);
        Assert.Equal(3, items.Count);
        Assert.Equal(items[0]!.ToJsonString(), items[1]!.ToJsonString());
        Assert.Equal("x", Text(At(items, 2), "Condition"));
    }

    [Fact]
    public void ANameThatIsNotAStringMemberIsNotRenamed()
    {
        JsonArray items = Parse("""[{"Name":7}]""");

        ListEntryCloner.Clone(items, 0, [Field("Name", "int")]);

        Assert.Equal(7, At(items, 1)["Name"]!.GetValue<int>());
    }

    [Fact]
    public void AnEntryWithoutANameGetsTheNameCopy()
    {
        JsonArray items = Parse("""[{"Action":"On"}]""");

        ListEntryCloner.Clone(items, 0, PresetFields());

        Assert.Equal("copy", Text(At(items, 1), "Name"));
        Assert.Equal("On", Text(At(items, 1), "Action"));
    }

    [Fact]
    public void AnEntryThatIsNotAnObjectBecomesAnEmptyCopy()
    {
        JsonArray items = new() { null };

        Assert.Equal(1, ListEntryCloner.Clone(items, 0, PresetFields()));

        Assert.Equal(2, items.Count);
        Assert.Equal("copy", Text(At(items, 1), "Name"));
    }

    [Fact]
    public void AListOfPlainValuesRepeatsTheValue()
    {
        JsonArray items = Parse("""["a","b",3]""");

        Assert.Equal(2, ListEntryCloner.Clone(items, 1, []));
        Assert.Equal("""["a","b","b",3]""", items.ToJsonString());

        Assert.Equal(4, ListEntryCloner.Clone(items, 3, []));
        Assert.Equal("""["a","b","b",3,3]""", items.ToJsonString());
    }

    [Fact]
    public void AnIndexOutsideTheListChangesNothing()
    {
        JsonArray items = Parse("""[{"Name":"A"}]""");

        Assert.Equal(-1, ListEntryCloner.Clone(items, -1, PresetFields()));
        Assert.Equal(-1, ListEntryCloner.Clone(items, 1, PresetFields()));
        Assert.Equal(-1, ListEntryCloner.Clone(new JsonArray(), 0, PresetFields()));
        Assert.Single(items);
    }

    [Fact]
    public void TheHelperRejectsMissingArguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ListEntryCloner.Clone(null!, 0, PresetFields())
        );
        Assert.Throws<ArgumentNullException>(() => ListEntryCloner.Clone(new JsonArray(), 0, null!));
        Assert.Throws<ArgumentNullException>(() => ListEntryCloner.UniqueName(null!, "A"));
        Assert.Throws<ArgumentNullException>(() => ListEntryCloner.UniqueName([], null!));
    }

    private static JsonArray Parse(string json) => (JsonArray)JsonNode.Parse(json)!;

    private static JsonObject At(JsonArray items, int index) => (JsonObject)items[index]!;

    private static string Text(JsonObject entry, string name) => entry[name]!.GetValue<string>();

    private static string Names(JsonArray items) =>
        string.Join("|", items.Select(node => Text((JsonObject)node!, "Name")));

    private static OptionFieldDto Field(string name, string kind, params string[] enumValues) =>
        new()
        {
            Name = name,
            Label = name,
            Kind = kind,
            EnumValues = enumValues.ToList(),
        };

    private static List<OptionFieldDto> PresetFields() =>
    [
        Field("Name", "string"),
        Field("Action", "enum", "On", "Off", "Remove"),
        Field("Items", "list"),
    ];

    private static List<OptionFieldDto> AutoCommandFields() =>
    [
        Field("Id", "string"),
        Field("Name", "string"),
        Field("Trigger", "enum", TriggerValues),
        Field("Compare", "enum", "LessThan", "GreaterThan", "Equal"),
        Field("Interval", "string"),
        Field("TriggerRatio", "float"),
        Field("TriggerCount", "double"),
        Field("HysteresisEnabled", "bool"),
        Field("HysteresisRatio", "float"),
        Field("Steps", "list"),
    ];
}
