using ServerPlugin.Features.Grids;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The decisions of the commands that act on a grid together with what is attached to it, and the
/// wording of the grid and voxel replies. All of it is plain numbers, ids and text.
/// </summary>
public sealed class GridMoveRulesTests
{
    [Theory]
    [InlineData(1, 1, false, "Mechanical")]
    [InlineData(3, 3, false, "Mechanical")]
    [InlineData(1, 2, false, "RefusedDocked")]
    [InlineData(3, 7, false, "RefusedDocked")]
    [InlineData(1, 1, true, "Physical")]
    [InlineData(1, 4, true, "Physical")]
    public void Teleport_scope_refuses_a_docked_grid_unless_asked(
        int mechanical,
        int physical,
        bool includeConnectorDocked,
        string expected
    )
    {
        Assert.Equal(
            expected,
            GridMoveRules.TeleportScope(mechanical, physical, includeConnectorDocked).ToString()
        );
    }

    [Fact]
    public void Power_scope_follows_the_option()
    {
        Assert.Equal("Mechanical", GridMoveRules.PowerScope(false).ToString());
        Assert.Equal("Physical", GridMoveRules.PowerScope(true).ToString());
    }

    [Fact]
    public void Destination_inside_the_moved_set_is_found_by_id()
    {
        long[] moved = { 11, 12, 13 };
        Assert.True(GridMoveRules.DestinationIsMoved(12, moved));
        Assert.False(GridMoveRules.DestinationIsMoved(99, moved));
        Assert.False(GridMoveRules.DestinationIsMoved(12, new long[0]));
        Assert.False(GridMoveRules.DestinationIsMoved(12, null!));
    }

    [Theory]
    [InlineData(5, 5, "Converted 5 large grid(s) to stations.")]
    [InlineData(0, 0, "Converted 0 large grid(s) to stations.")]
    [InlineData(3, 5, "Converted 3 large grid(s) to stations. 2 grid(s) could not be converted.")]
    [InlineData(0, 4, "Converted 0 large grid(s) to stations. 4 grid(s) could not be converted.")]
    [InlineData(1200, 1200, "Converted 1,200 large grid(s) to stations.")]
    public void Conversion_reply_counts_only_converted_grids(int converted, int attempted, string expected)
    {
        Assert.Equal(expected, GridMoveRules.ConversionReply(converted, attempted));
    }

    [Fact]
    public void Delete_prompt_of_a_ship_with_subgrids_names_how_many_grids_go()
    {
        Assert.Equal(
            "This will delete 3 grid(s): 'Hauler' (4711) and everything attached to it by rotors, hinges and pistons. Run the same command again within 30 seconds to confirm.",
            GridMoveRules.DeletePrompt("Hauler", 4711, 3)
        );
    }

    [Fact]
    public void Delete_prompt_of_a_single_grid_says_one_grid()
    {
        Assert.Equal(
            "This will delete 1 grid(s): 'Hauler' (4711). Run the same command again within 30 seconds to confirm.",
            GridMoveRules.DeletePrompt("Hauler", 4711, 1)
        );
    }

    [Theory]
    [InlineData(1, "Entity 'Hauler' deleted (1 grid(s)).")]
    [InlineData(4, "Entity 'Hauler' deleted (4 grid(s)).")]
    public void Delete_reply_says_how_many_grids_were_deleted(int count, string expected)
    {
        Assert.Equal(expected, GridMoveRules.DeleteReply("Hauler", count));
    }

    [Theory]
    [InlineData(2, 76561198000000004L, "Transferred ownership of Hauler (2 grid(s)) to 76561198000000004")]
    [InlineData(1, 0L, "Transferred ownership of Hauler (1 grid(s)) to 0")]
    public void Set_owner_reply_says_how_many_grids_changed_hands(int count, long identity, string expected)
    {
        Assert.Equal(expected, GridMoveRules.SetOwnerReply("Hauler", count, identity));
    }

    [Fact]
    public void Marker_description_has_the_tag_the_name_the_size_and_the_block_count()
    {
        Assert.Equal(
            "[Grids List] Hauler - Large - 1,234 block(s)",
            GridListMarkers.Describe("Hauler", "Large", 1234)
        );
    }

    [Fact]
    public void A_marker_the_list_wrote_is_recognised()
    {
        string description = GridListMarkers.Describe("Hauler", "Small", 12);
        Assert.True(GridListMarkers.IsMarker("Hauler", description));
    }

    [Fact]
    public void A_marker_without_the_tag_from_an_older_version_is_recognised()
    {
        Assert.True(GridListMarkers.IsMarker("Hauler", "Hauler - Large - 1,234 block(s)"));
    }

    [Theory]
    [InlineData("Home", "Where I park")]
    [InlineData("Home", "")]
    [InlineData("Home", null)]
    [InlineData("Home", "Other - Large - 3 block(s)")]
    [InlineData("Home", "Home - Large - 3 blocks")]
    [InlineData(null, "Home - Large - 3 block(s)")]
    public void A_marker_the_player_made_is_left_alone(string? name, string? description)
    {
        Assert.False(GridListMarkers.IsMarker(name, description));
    }

    [Fact]
    public void Marker_check_is_case_sensitive()
    {
        Assert.False(GridListMarkers.IsMarker("Hauler", "[grids list] Hauler - Large - 1 block(s)"));
    }

    [Fact]
    public void Voxel_confirm_prompt_without_delete_names_the_noun()
    {
        Assert.Equal(
            "This will reset 4 planet(s). Run the same command again within 30 seconds to confirm.",
            VoxelResetText.ConfirmPrompt(4, 0, "planet(s)")
        );
    }

    [Fact]
    public void Voxel_confirm_prompt_with_delete_names_both_counts()
    {
        Assert.Equal(
            "This will delete 3 asteroid(s) and reset 2 other voxel map(s). Run the same command again within 30 seconds to confirm.",
            VoxelResetText.ConfirmPrompt(5, 3, "voxel map(s) and planet(s)")
        );
    }

    [Fact]
    public void Voxel_confirm_prompt_with_only_asteroids_says_delete_only()
    {
        Assert.Equal(
            "This will delete 7 asteroid(s). Run the same command again within 30 seconds to confirm.",
            VoxelResetText.ConfirmPrompt(7, 7, "asteroid voxel map(s)")
        );
    }

    [Theory]
    [InlineData(3, 0, "Reset 3 voxel map(s). Players see the reset after they reconnect.")]
    [InlineData(0, 0, "Reset 0 voxel map(s).")]
    [InlineData(0, 2, "Deleted 2 asteroid(s).")]
    [InlineData(1, 2, "Reset 1 voxel map(s) and deleted 2 asteroid(s). Players see the reset after they reconnect.")]
    public void Voxel_storage_reply_adds_the_reconnect_note_only_when_a_map_was_reset(
        int reset,
        int deleted,
        string expected
    )
    {
        Assert.Equal(expected, VoxelResetText.StorageReply(reset, deleted));
    }

    [Theory]
    [InlineData(2, "Reset voxel damage on 2 voxel map(s).")]
    [InlineData(0, "Reset voxel damage on 0 voxel map(s).")]
    public void Voxel_area_reply_has_no_reconnect_note(int count, string expected)
    {
        Assert.Equal(expected, VoxelResetText.AreaReply(count));
    }
}
