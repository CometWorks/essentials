using VRage.Game.ObjectBuilders.Components;

namespace ServerPlugin.Features.World;

/// <summary>
/// Flag tests without Enum.HasFlag, which allocates on the .NET Framework build and these
/// run for every bullet and every safe zone query.
/// </summary>
internal static class RegionFlags
{
    public static bool Includes(this MySafeZoneAction value, MySafeZoneAction flag) =>
        ((int)value & (int)flag) != 0;

    public static bool Includes(this RegionRules value, RegionRules flag) =>
        ((int)value & (int)flag) != 0;
}
