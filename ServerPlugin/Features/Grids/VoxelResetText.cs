using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The wording of the voxel reset commands. Magnetar has no client mod that reloads a voxel map,
/// so a storage reset made on the server reaches a connected player only when they reconnect, and
/// every reply of such a reset says so. Plain numbers in and text out, so the unit tests cover it.
/// </summary>
internal static class VoxelResetText
{
    /// <summary>The sentence added to a reply that reset voxels.</summary>
    internal const string ReconnectNote = " Players see the reset after they reconnect.";

    /// <summary>
    /// The prompt of a reset that waits for a second run to confirm.
    /// </summary>
    /// <param name="total">How many voxel maps the command would touch.</param>
    /// <param name="deleteCount">How many of them would be deleted instead of reset.</param>
    /// <param name="noun">What the maps are called when they are only reset.</param>
    internal static string ConfirmPrompt(int total, int deleteCount, string noun)
    {
        const string confirm = " Run the same command again within 30 seconds to confirm.";
        if (deleteCount <= 0)
            return Inv($"This will reset {total:#,##0} {noun}.") + confirm;

        int rest = total - deleteCount;
        return rest <= 0
            ? Inv($"This will delete {deleteCount:#,##0} asteroid(s).") + confirm
            : Inv($"This will delete {deleteCount:#,##0} asteroid(s) and reset {rest:#,##0} other voxel map(s).")
                + confirm;
    }

    /// <summary>
    /// The reply of a reset by storage: how many maps were reset and how many asteroids were
    /// deleted. The reconnect note follows only when a map was reset; a deleted asteroid is
    /// removed from connected players at once.
    /// </summary>
    /// <param name="reset">How many voxel maps were reset.</param>
    /// <param name="deleted">How many asteroids were deleted.</param>
    internal static string StorageReply(int reset, int deleted)
    {
        string text;
        if (deleted <= 0)
            text = Inv($"Reset {reset:#,##0} voxel map(s).");
        else if (reset <= 0)
            text = Inv($"Deleted {deleted:#,##0} asteroid(s).");
        else
            text = Inv($"Reset {reset:#,##0} voxel map(s) and deleted {deleted:#,##0} asteroid(s).");

        return reset > 0 ? text + ReconnectNote : text;
    }

    /// <summary>
    /// The reply of a reset in an area: how many voxel maps were reverted. The event that reverts
    /// them reaches connected players, so there is no reconnect note here (Sens has none either).
    /// </summary>
    /// <param name="count">How many voxel maps were reverted.</param>
    internal static string AreaReply(int count) => Inv($"Reset voxel damage on {count:#,##0} voxel map(s).");
}
