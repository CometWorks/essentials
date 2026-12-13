using System.Collections.Generic;
using ServerPlugin.Features.Grids;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// How block type and subtype names are matched against the definitions of the world: with or
/// without the MyObjectBuilder_ prefix, in any case, as comma lists, and with every unknown or
/// armor name stopping the command instead of matching nothing or everything. The game side that
/// supplies the definitions (BlockDefinitionIndex) needs a running game and is not covered here.
/// </summary>
public sealed class BlockNameRulesTests
{
    private static readonly string[] KnownTypes =
    {
        "MyObjectBuilder_Reactor",
        "MyObjectBuilder_BatteryBlock",
        "MyObjectBuilder_Beacon",
        "MyObjectBuilder_CubeBlock",
    };

    private static readonly List<(string TypeId, string Subtype)> Definitions = new List<(string TypeId, string Subtype)>
    {
        ("MyObjectBuilder_Reactor", "LargeBlockLargeGenerator"),
        ("MyObjectBuilder_Reactor", "SmallBlockSmallGenerator"),
        ("MyObjectBuilder_BatteryBlock", "LargeBlockBatteryBlock"),
        ("MyObjectBuilder_Beacon", "LargeBlockBeacon"),
        ("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock"),
        // A subtype name that an armor block and a functional block both use.
        ("MyObjectBuilder_CubeBlock", "Shared"),
        ("MyObjectBuilder_Beacon", "Shared"),
    };

    [Theory]
    [InlineData("MyObjectBuilder_Reactor", "Reactor")]
    [InlineData("myobjectbuilder_reactor", "reactor")]
    [InlineData("  Reactor  ", "Reactor")]
    [InlineData("Reactor", "Reactor")]
    [InlineData("", "")]
    public void NormalizeTypeName_DropsThePrefixAndTheSpaces(string typed, string expected) =>
        Assert.Equal(expected, BlockNameRules.NormalizeTypeName(typed));

    [Fact]
    public void NormalizeTypeName_NullIsEmpty() => Assert.Equal("", BlockNameRules.NormalizeTypeName(null));

    [Fact]
    public void SplitNames_TrimsAndDropsEmptyEntries() =>
        Assert.Equal(new[] { "A", "B", "C" }, BlockNameRules.SplitNames(" A, B ,,C ,"));

    [Theory]
    [InlineData("Reactor")]
    [InlineData("MyObjectBuilder_Reactor")]
    [InlineData("reactor")]
    [InlineData("MYOBJECTBUILDER_REACTOR")]
    public void FindType_WithOrWithoutThePrefixInAnyCase(string typed) =>
        Assert.Equal("MyObjectBuilder_Reactor", BlockNameRules.FindType(typed, KnownTypes));

    [Theory]
    [InlineData("Reactr")]
    [InlineData("")]
    [InlineData("MyObjectBuilder_")]
    public void FindType_UnknownIsNull(string typed) => Assert.Null(BlockNameRules.FindType(typed, KnownTypes));

    [Fact]
    public void Types_AListWithAndWithoutThePrefixResolvesEveryName()
    {
        Assert.True(
            BlockNameRules.TryResolveTypes(
                "Reactor, MyObjectBuilder_beacon,BatteryBlock",
                KnownTypes,
                false,
                out List<string> typeIds,
                out string? error
            )
        );
        Assert.Null(error);
        Assert.Equal(
            new[] { "MyObjectBuilder_Reactor", "MyObjectBuilder_Beacon", "MyObjectBuilder_BatteryBlock" },
            typeIds
        );
    }

    [Fact]
    public void Types_RepeatedNamesAreListedOnce()
    {
        Assert.True(BlockNameRules.TryResolveTypes("Reactor,MyObjectBuilder_Reactor", KnownTypes, false, out List<string> typeIds, out _));
        Assert.Single(typeIds);
    }

    [Fact]
    public void Types_ATypoStopsTheCommandSoNoTypeConditionCanMatchEveryGrid()
    {
        Assert.False(BlockNameRules.TryResolveTypes("Reactor,Beaconn", KnownTypes, false, out List<string> typeIds, out string? error));
        Assert.Equal("Unknown block type 'Beaconn'.", error);
        Assert.Single(typeIds);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" , ,")]
    public void Types_NoNameAtAllStopsTheCommand(string typed)
    {
        Assert.False(BlockNameRules.TryResolveTypes(typed, KnownTypes, false, out _, out string? error));
        Assert.Equal("No block type was given.", error);
    }

    [Fact]
    public void Types_ArmorIsRefusedForConditionsButAllowedWhenAsked()
    {
        Assert.False(BlockNameRules.TryResolveTypes("CubeBlock", KnownTypes, false, out _, out string? error));
        Assert.Equal("'CubeBlock' is armor, which conditions cannot check.", error);

        Assert.True(BlockNameRules.TryResolveTypes("CubeBlock", KnownTypes, true, out List<string> typeIds, out _));
        Assert.Equal(new[] { "MyObjectBuilder_CubeBlock" }, typeIds);
    }

    [Fact]
    public void Subtypes_AreMatchedInAnyCaseAndKeepTheDefinitionsSpelling()
    {
        Assert.True(
            BlockNameRules.TryResolveSubtypes(
                "largeblockbeacon, LARGEBLOCKBATTERYBLOCK",
                Definitions,
                false,
                out List<string> subtypes,
                out string? error
            )
        );
        Assert.Null(error);
        Assert.Equal(new[] { "LargeBlockBeacon", "LargeBlockBatteryBlock" }, subtypes);
    }

    [Fact]
    public void Subtypes_AnUnknownNameStopsTheCommandInsteadOfMatchingEveryBlockWithoutASubtype()
    {
        Assert.False(BlockNameRules.TryResolveSubtypes("Nope", Definitions, false, out _, out string? error));
        Assert.Equal("Unknown block subtype 'Nope'.", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",")]
    public void Subtypes_NoNameAtAllStopsTheCommand(string typed)
    {
        Assert.False(BlockNameRules.TryResolveSubtypes(typed, Definitions, false, out _, out string? error));
        Assert.Equal("No block subtype was given.", error);
    }

    [Fact]
    public void Subtypes_ASubtypeOnlyArmorHasIsRefusedForConditions()
    {
        Assert.False(BlockNameRules.TryResolveSubtypes("LargeBlockArmorBlock", Definitions, false, out _, out string? error));
        Assert.Equal("'LargeBlockArmorBlock' is armor, which conditions cannot check.", error);
    }

    [Fact]
    public void Subtypes_ASubtypeOnlyArmorHasIsAllowedForTheBlocksCommands()
    {
        Assert.True(BlockNameRules.TryResolveSubtypes("LargeBlockArmorBlock", Definitions, true, out List<string> subtypes, out _));
        Assert.Equal(new[] { "LargeBlockArmorBlock" }, subtypes);
    }

    [Fact]
    public void Subtypes_ASubtypeAFunctionalBlockAlsoUsesIsNotArmorOnly()
    {
        Assert.True(BlockNameRules.TryResolveSubtypes("Shared", Definitions, false, out List<string> subtypes, out _));
        Assert.Equal(new[] { "Shared" }, subtypes);
    }

    [Fact]
    public void FindSubtypes_ReturnsEveryDefinitionWithThatSubtype()
    {
        List<(string TypeId, string Subtype)> matches = BlockNameRules.FindSubtypes("shared", Definitions);

        Assert.Equal(2, matches.Count);
        Assert.Contains(("MyObjectBuilder_CubeBlock", "Shared"), matches);
        Assert.Contains(("MyObjectBuilder_Beacon", "Shared"), matches);
    }

    [Fact]
    public void FindSubtypes_AnEmptyNameFindsNothing() =>
        Assert.Empty(BlockNameRules.FindSubtypes("  ", Definitions));

    [Theory]
    [InlineData("MyObjectBuilder_CubeBlock", true)]
    [InlineData("cubeblock", true)]
    [InlineData("MyObjectBuilder_Reactor", false)]
    public void IsArmor_IsTheCubeBlockType(string typeId, bool expected) =>
        Assert.Equal(expected, BlockNameRules.IsArmor(typeId));
}
