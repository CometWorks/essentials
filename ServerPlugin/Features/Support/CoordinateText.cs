using System;
using System.Globalization;
using VRageMath;

namespace ServerPlugin.Features.Support;

/// <summary>
/// Coordinates as text for players. A world position is a double that carries the noise of the float
/// maths it came from (19999.999999973177, 1.5E-05), so it is shown cut to four decimals, never rounded up
/// to them, never in scientific notation, and the same in every culture.
/// </summary>
internal static class CoordinateText
{
    private const int Decimals = 4;

    /// <summary>One coordinate: noise below half a millionth is absorbed first, then the text is cut after four decimals.</summary>
    public static string Trim(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(CultureInfo.InvariantCulture);

        string text = value.ToString("F6", CultureInfo.InvariantCulture);
        int dot = text.IndexOf('.');
        text = text.Substring(0, dot + 1 + Decimals).TrimEnd('0').TrimEnd('.');
        return text == "-0" || text.Length == 0 ? "0" : text;
    }

    /// <summary>A position in the layout of the game's own text: X:1 Y:2 Z:3.</summary>
    public static string Vector(Vector3D position) => Vector(position.X, position.Y, position.Z);

    public static string Vector(double x, double y, double z) =>
        "X:" + Trim(x) + " Y:" + Trim(y) + " Z:" + Trim(z);

    /// <summary>A GPS entry the game accepts when pasted: GPS:name:x:y:z:.</summary>
    public static string Gps(string name, Vector3D position) =>
        "GPS:" + name + ":" + Trim(position.X) + ":" + Trim(position.Y) + ":" + Trim(position.Z) + ":";
}
