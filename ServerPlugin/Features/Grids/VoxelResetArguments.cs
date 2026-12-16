using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// Reads the words typed after "admin voxels reset gps": a position, then a radius. The
/// position may be three numbers separated by spaces, colons or commas, or a GPS string pasted
/// from the game (GPS:Name:x:y:z:#color:). Plain text in and numbers out, so the rules run
/// in the unit tests without a game.
/// </summary>
internal static class VoxelResetArguments
{
    /// <summary>The usage line shown when the words cannot be read.</summary>
    internal const string Usage =
        "Usage: !ess admin voxels reset gps <x y z | x:y:z | GPS:Name:x:y:z:> <radius>";

    /// <summary>
    /// The largest area that is reverted in one step. The game reverts the whole sphere at once,
    /// so a sphere the size of a moon would freeze the game thread.
    /// </summary>
    internal const double MaxResetRadius = 1000;

    private const string GpsPrefix = "GPS:";

    /// <summary>
    /// The reply that refuses a radius, or null when the radius may be used: above 0, finite and
    /// at most <see cref="MaxResetRadius"/>.
    /// </summary>
    /// <param name="radius">The radius in metres.</param>
    internal static string RadiusError(double radius)
    {
        if (!(radius > 0) || double.IsInfinity(radius))
            return "Radius must be greater than 0.";

        if (radius > MaxResetRadius)
            return Inv($"The radius can be at most {MaxResetRadius:0} m. To reset a whole planet use !ess admin voxels reset planet <name>.");

        return null;
    }

    /// <summary>
    /// The reply that refuses a cleanup distance, or null when it may be used: above 0 and finite.
    /// Zero would leave almost no asteroid protected.
    /// </summary>
    /// <param name="distance">The distance in metres.</param>
    internal static string DistanceError(double distance) =>
        !(distance > 0) || double.IsInfinity(distance)
            ? "Invalid distance! Give a distance in metres above 0."
            : null;

    /// <summary>
    /// Reads the position and the radius from the words typed. The last word is the radius and
    /// everything before it is the position, so a GPS name with spaces in it still reads.
    /// </summary>
    /// <param name="args">The words the command received.</param>
    /// <param name="x">The X coordinate when the words read.</param>
    /// <param name="y">The Y coordinate when the words read.</param>
    /// <param name="z">The Z coordinate when the words read.</param>
    /// <param name="radius">The radius when the words read; greater than 0 and at most <see cref="MaxResetRadius"/>.</param>
    /// <param name="error">The reply for the caller when the words do not read; otherwise null.</param>
    internal static bool TryParse(
        IReadOnlyList<string> args,
        out double x,
        out double y,
        out double z,
        out double radius,
        out string error
    )
    {
        x = 0;
        y = 0;
        z = 0;
        radius = 0;
        if (args == null || args.Count < 2)
        {
            error = Usage;
            return false;
        }

        if (!TryParseNumber(args[args.Count - 1], out radius))
            radius = 0;

        error = RadiusError(radius);
        if (error != null)
        {
            radius = 0;
            return false;
        }

        string position = string.Join(" ", args.Take(args.Count - 1));
        if (!TryParsePosition(position, out x, out y, out z))
        {
            error = "Invalid coordinates! " + Usage;
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Reads a position from "x y z", "x:y:z", "x,y,z" or a pasted GPS string.
    /// Numbers use the invariant culture, so a decimal point is always a point.
    /// </summary>
    /// <param name="text">The position as typed.</param>
    /// <param name="x">The X coordinate when the text reads.</param>
    /// <param name="y">The Y coordinate when the text reads.</param>
    /// <param name="z">The Z coordinate when the text reads.</param>
    internal static bool TryParsePosition(string text, out double x, out double y, out double z)
    {
        x = 0;
        y = 0;
        z = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        text = text.Trim();
        string[] parts;
        if (text.StartsWith(GpsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // GPS:Name:X:Y:Z:#Color:
            string[] gps = text.Split(':');
            if (gps.Length < 5)
                return false;

            parts = new[] { gps[2], gps[3], gps[4] };
        }
        else
        {
            parts = text.Split(new[] { ':', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        if (parts.Length != 3)
            return false;

        if (
            !TryParseNumber(parts[0], out double px)
            || !TryParseNumber(parts[1], out double py)
            || !TryParseNumber(parts[2], out double pz)
        )
            return false;

        x = px;
        y = py;
        z = pz;
        return true;
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && !double.IsNaN(value)
        && !double.IsInfinity(value);
}
