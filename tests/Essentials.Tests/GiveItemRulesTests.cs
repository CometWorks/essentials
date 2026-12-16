using System;
using System.Collections.Generic;
using ServerPlugin.Features.Administration;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What the admin give command accepts as an item and says about who got it, with the game's item
/// definitions replaced by a set of known items.
/// </summary>
public sealed class GiveItemRulesTests
{
    private static readonly HashSet<string> KnownItems = new HashSet<string>(StringComparer.Ordinal)
    {
        "MyObjectBuilder_Ore/Iron",
        "MyObjectBuilder_Ingot/Iron",
        "MyObjectBuilder_Component/SteelPlate",
    };

    private static bool Exists(string fullType, string subtype) =>
        KnownItems.Contains(fullType + "/" + subtype);

    [Theory]
    [InlineData("Ore", "Ore")]
    [InlineData("MyObjectBuilder_Ore", "Ore")]
    [InlineData("myobjectbuilder_ore", "ore")]
    [InlineData("MYOBJECTBUILDER_Ore", "Ore")]
    [InlineData("  Ore  ", "Ore")]
    [InlineData("MyObjectBuilder_", "")]
    [InlineData("", "")]
    public void The_prefix_is_optional_and_ignored_in_any_case(string typed, string expected)
    {
        Assert.Equal(expected, GiveItemRules.NormalizeTypeName(typed));
    }

    [Fact]
    public void Nothing_typed_normalizes_to_nothing()
    {
        Assert.Equal(string.Empty, GiveItemRules.NormalizeTypeName(null!));
    }

    [Theory]
    [InlineData("Ore", "MyObjectBuilder_Ore")]
    [InlineData("MyObjectBuilder_Ore", "MyObjectBuilder_Ore")]
    [InlineData("myobjectbuilder_Ingot", "MyObjectBuilder_Ingot")]
    public void The_full_type_name_always_has_the_prefix_once(string typed, string expected)
    {
        Assert.True(GiveItemRules.TryGetFullTypeName(typed, out string? full));
        Assert.Equal(expected, full);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("MyObjectBuilder_")]
    public void A_type_that_is_only_blank_or_the_prefix_has_no_full_name(string typed)
    {
        Assert.False(GiveItemRules.TryGetFullTypeName(typed, out string? full));
        Assert.Null(full);
    }

    [Theory]
    [InlineData("Ore", "Iron")]
    [InlineData("MyObjectBuilder_Ore", "Iron")]
    [InlineData("Ingot", "Iron")]
    [InlineData("Component", "SteelPlate")]
    [InlineData("MyObjectBuilder_Component", " SteelPlate ")]
    public void An_item_that_exists_is_found_with_or_without_the_prefix(string type, string subtype)
    {
        bool found = GiveItemRules.TryResolve(type, subtype, Exists, out string? full);

        Assert.True(found);
        Assert.StartsWith("MyObjectBuilder_", full);
    }

    [Theory]
    [InlineData("Ore", "Gold")]
    [InlineData("Ingot", "Ice")]
    [InlineData("Nothing", "Iron")]
    [InlineData("Ore", "")]
    [InlineData("Ore", "   ")]
    [InlineData("", "Iron")]
    [InlineData("MyObjectBuilder_", "Iron")]
    public void An_item_that_does_not_exist_or_is_not_named_is_refused(string type, string subtype)
    {
        bool found = GiveItemRules.TryResolve(type, subtype, Exists, out string? full);

        Assert.False(found);
        Assert.Null(full);
    }

    [Fact]
    public void The_game_is_asked_about_the_full_type_name_and_never_about_a_blank_item()
    {
        List<string> asked = new List<string>();

        GiveItemRules.TryResolve(
            "Ore",
            "Iron",
            (fullType, subtype) =>
            {
                asked.Add(fullType + "/" + subtype);
                return true;
            },
            out _
        );
        GiveItemRules.TryResolve(
            "",
            "Iron",
            (fullType, subtype) =>
            {
                asked.Add("blank");
                return true;
            },
            out _
        );

        Assert.Equal(new[] { "MyObjectBuilder_Ore/Iron" }, asked);
    }

    [Fact]
    public void Giving_to_everyone_says_how_many_got_it_and_how_many_have_no_character()
    {
        Assert.Equal("Item(s) given to 4 online player(s).", GiveItemRules.EveryoneReply(4, 0));
        Assert.Equal(
            "Item(s) given to 3 online player(s); skipped 2 with no character.",
            GiveItemRules.EveryoneReply(3, 2)
        );
        Assert.Equal(
            "Item(s) given to 0 online player(s); skipped 1 with no character.",
            GiveItemRules.EveryoneReply(0, 1)
        );
    }

    [Fact]
    public void A_player_with_no_character_is_named_in_the_reply()
    {
        Assert.Equal("Bob has no character to give items to.", GiveItemRules.NoCharacterReply("Bob"));
    }
}
