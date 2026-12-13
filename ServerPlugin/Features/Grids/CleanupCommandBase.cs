using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.World;
using ServerPlugin.Features.Support;
using VRage;
using VRage.Groups;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The cleanup engine the cleanup and block commands share: the condition table, scanning grids and
/// matching them against a list of conditions.
/// <para>
/// A condition judges a whole mechanical group: a grid together with everything attached to it by
/// rotors, hinges and pistons, which moves and is owned as one ship. Name and grid type are read
/// from the main grid (the one with the most blocks), block and PCU counts are totals, a
/// condition on one grid (has power, has a block type, is near a player) matches when any grid of
/// the group matches, and its no... form matches only when no grid of the group does. Grids that
/// only share a conveyor or connector link are separate groups here; the rank protection of the
/// commands still looks at those links.
/// </para>
/// </summary>
public abstract class CleanupCommandBase : EssentialsCommandModule
{
    protected bool TryScanCleanupGrids(
        IReadOnlyList<string> args,
        out List<MyCubeGrid> grids,
        out string error
    )
    {
        grids = new List<MyCubeGrid>();
        if (
            !TryBuildCleanupPredicates(
                args,
                out List<CleanupPredicate> predicates,
                out List<string> warnings,
                out error
            )
        )
            return false;

        foreach (string warning in warnings)
        {
            Context.Respond("Warning: " + warning);
            PluginLog.Warning("{0}", warning);
        }

        try
        {
            foreach (
                MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group in MyCubeGridGroups
                    .Static
                    .Mechanical
                    .Groups
            )
            {
                if (MatchesCleanupGroup(group, predicates, out List<MyCubeGrid> groupGrids))
                    grids.AddRange(groupGrids);
            }
        }
        catch (Exception ex)
        {
            PluginLog.Error(ex, "Evaluating the cleanup conditions failed");
            grids = new List<MyCubeGrid>();
            error = CleanupConditionRules.DescribeEvaluationFailure(ex);
            return false;
        }

        grids = grids.GroupBy(grid => grid.EntityId).Select(group => group.First()).ToList();
        return true;
    }

    /// <summary>
    /// The grids of the list that the caller may act on. A grid is left out, and counted in
    /// <paramref name="skipped"/>, when an owner or an occupant of it, or of a grid linked to it,
    /// is a player whose rank is the same as or higher than the caller's: deleting or cutting
    /// blocks from one part of a linked group harms whoever owns the rest. The console is never
    /// held back, and neither is a caller acting on their own grids.
    /// </summary>
    /// <param name="grids">The grids the command would act on.</param>
    /// <param name="skipped">How many of them were left out.</param>
    protected List<MyCubeGrid> WithoutProtectedGrids(IEnumerable<MyCubeGrid> grids, out int skipped) =>
        RankProtectionTargets.WithoutProtectedGrids(Context.Caller, grids, out skipped);

    protected static bool TryBuildCleanupPredicates(
        IReadOnlyList<string> args,
        out List<CleanupPredicate> predicates,
        out List<string> warnings,
        out string error
    )
    {
        predicates = new List<CleanupPredicate>();
        warnings = new List<string>();
        error = null;
        bool explicitPilotCondition = false;

        bool skipNext = false;
        for (int i = 0; i < args.Count; i++)
        {
            if (skipNext)
            {
                skipNext = false;
                continue;
            }

            string token = args[i];
            CleanupCondition condition = FindCleanupCondition(token, out bool invert);
            if (condition == null)
            {
                error = $"Unknown cleanup condition '{token}'. Use !ess admin cleanup help.";
                return false;
            }

            if (
                string.Equals(
                    condition.Command,
                    "haspilot",
                    StringComparison.OrdinalIgnoreCase
                )
            )
                explicitPilotCondition = true;

            string value = null;
            if (condition.RequiresArgument)
            {
                if (i + 1 >= args.Count || IsCleanupConditionToken(args[i + 1]))
                {
                    error = $"Cleanup condition '{token}' requires an argument.";
                    return false;
                }

                value = args[i + 1];
                skipNext = true;
            }
            else if (i + 1 < args.Count && !IsCleanupConditionToken(args[i + 1]))
            {
                error = $"Cleanup condition '{token}' does not accept an argument.";
                return false;
            }

            (bool ok, string buildError, CleanupPredicate predicate) = condition.Build(value);
            if (!ok)
            {
                error = buildError;
                return false;
            }

            if (
                ConditionNotes.IsOwnedByNobody(condition.Command, value)
                && !warnings.Contains(ConditionNotes.OwnedByNobody)
            )
                warnings.Add(ConditionNotes.OwnedByNobody);

            if (invert)
                predicates.Add(group => !predicate(group));
            else
                predicates.Add(predicate);
        }

        if (!explicitPilotCondition)
            predicates.Add(group => !AnyGrid(group, HasPilot));

        return true;
    }

    /// <summary>A condition judged over a whole mechanical group of grids.</summary>
    protected delegate bool CleanupPredicate(IReadOnlyList<MyCubeGrid> group);

    protected static bool MatchesCleanupGroup(
        MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group,
        IReadOnlyList<CleanupPredicate> predicates,
        out List<MyCubeGrid> grids
    )
    {
        grids = group.Nodes.Select(node => node.NodeData).Where(IsCleanupCandidate).ToList();
        if (grids.Count == 0)
            return false;

        foreach (CleanupPredicate predicate in predicates)
        {
            if (!predicate(grids))
                return false;
        }

        return true;
    }

    protected static CleanupCondition FindCleanupCondition(string token, out bool invert)
    {
        foreach (CleanupCondition condition in CleanupConditions)
        {
            if (
                string.Equals(token, condition.Command, StringComparison.OrdinalIgnoreCase)
            )
            {
                invert = false;
                return condition;
            }

            if (
                !string.IsNullOrEmpty(condition.InvertCommand)
                && string.Equals(
                    token,
                    condition.InvertCommand,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                invert = true;
                return condition;
            }
        }

        invert = false;
        return null;
    }

    protected sealed class CleanupCondition
    {
        public CleanupCondition(
            string command,
            string invertCommand,
            string helpText,
            bool requiresArgument,
            bool acceptsArgument,
            Func<string, (bool Ok, string Error, CleanupPredicate Predicate)> build
        )
        {
            Command = command;
            InvertCommand = invertCommand;
            HelpText = helpText;
            RequiresArgument = requiresArgument;
            AcceptsArgument = acceptsArgument;
            Build = build;
        }

        public string Command { get; }
        public string InvertCommand { get; }
        public string HelpText { get; }
        public bool RequiresArgument { get; }
        public bool AcceptsArgument { get; }
        public Func<string, (bool Ok, string Error, CleanupPredicate Predicate)> Build { get; }
    }

    protected static bool IsCleanupConditionToken(string token) =>
        FindCleanupCondition(token, out _) != null;

    protected static bool HasPilot(MyCubeGrid grid) =>
        grid.GetFatBlocks().OfType<MyShipController>().Any(block => block.Pilot != null);

    protected static bool IsCleanupCandidate(MyCubeGrid grid) =>
        grid != null
        && grid.Projector == null
        && grid.Physics != null
        && !grid.MarkedForClose
        && !grid.MarkedAsTrash
        && grid.InScene;

    protected static readonly IReadOnlyList<CleanupCondition> CleanupConditions =
        new List<CleanupCondition>
        {
            Arg(
                "name",
                null,
                "Finds grids whose main grid name matches. Accepts regex format; a pattern that runs longer than a second stops the command.",
                pattern =>
                {
                    if (
                        !CleanupConditionRules.TryCreateNameRegex(
                            pattern,
                            CleanupConditionRules.NameMatchTimeout,
                            out Regex regex,
                            out string error
                        )
                    )
                        return Error(error);

                    return Ok(group =>
                        CleanupConditionRules.NameMatches(regex, MainGrid(group).DisplayName)
                    );
                }
            ),
            Arg(
                "blockslessthan",
                null,
                "Finds grids with less than the given number of blocks (whole group).",
                value =>
                    ParseCount(
                        "blockslessthan",
                        value,
                        count => group => TotalBlocks(group) < count
                    )
            ),
            Arg(
                "blocksgreaterthan",
                null,
                "Finds grids with more than the given number of blocks (whole group).",
                value =>
                    ParseCount(
                        "blocksgreaterthan",
                        value,
                        count => group => TotalBlocks(group) > count
                    )
            ),
            Arg(
                "pcugreaterthan",
                null,
                "Finds grids with more than the given number of PCU (whole group).",
                value =>
                    ParseCount("pcugreaterthan", value, pcu => group => TotalPcu(group) > pcu)
            ),
            Arg(
                "pculessthan",
                null,
                "Finds grids with less than the given number of PCU (whole group).",
                value => ParseCount("pculessthan", value, pcu => group => TotalPcu(group) < pcu)
            ),
            Arg(
                "hasgridtype",
                null,
                "Finds grids whose main grid is the specified type (large | small | ship | static).",
                value =>
                {
                    if (!CleanupConditionRules.TryParseGridType(value, out string gridType, out string error))
                        return Error(error);

                    return Ok(group => IsGridType(MainGrid(group), gridType));
                }
            ),
            Arg(
                "hasownertype",
                null,
                "Finds grids whose MAJORITY owner (the identity with the most functional blocks) is the given type (npc | nobody | player | pirates). nobody also covers owners whose identity was deleted.",
                value =>
                {
                    if (!OwnerRules.TryParseOwnerType(value, out string keyword, out string error))
                        return Error(error);

                    return Ok(group => GridOwnership.MajorityOwnerIs(group, keyword));
                }
            ),
            NoArg(
                "haspower",
                "nopower",
                "Finds grids with, or without power.",
                grid => HasPower(grid)
            ),
            NoArg(
                "insideplanet",
                null,
                "Finds grids that are trapped inside planets.",
                InsidePlanet
            ),
            Arg(
                "playerdistancelessthan",
                "playerdistancegreaterthan",
                "Finds grids that are nearer/farther than the given distance from players who are alive in the world.",
                value =>
                    ParseDistance(
                        "playerdistancelessthan",
                        value,
                        distance =>
                        {
                            double distanceSquared = distance * distance;
                            List<Vector3D> players = null;
                            return group =>
                            {
                                players ??= LivePlayerPositions();
                                return AnyGrid(
                                    group,
                                    grid => IsWithin(players, grid, distanceSquared)
                                );
                            };
                        }
                    )
            ),
            Arg(
                "poweredgriddistancegreaterthan",
                null,
                "Finds grids that are farther than the given distance from other grids that are powered. The grids of the same group are ignored.",
                value =>
                    ParseDistance(
                        "poweredgriddistancegreaterthan",
                        value,
                        distance =>
                        {
                            double distanceSquared = distance * distance;
                            List<(long Id, Vector3D Position)> powered = null;
                            return group =>
                            {
                                powered ??= PoweredGridPositions();
                                return NoPoweredGridWithin(group, powered, distanceSquared);
                            };
                        }
                    )
            ),
            Arg(
                "centerdistancelessthan",
                "centerdistancegreaterthan",
                "Finds grids that are nearer/farther than the given distance from world center.",
                value =>
                    ParseDistance(
                        "centerdistancelessthan",
                        value,
                        distance =>
                            group =>
                                AnyGrid(group, grid => CenterDistanceLessThan(grid, distance))
                    )
            ),
            Arg(
                "ownedby",
                null,
                "Finds grids where ANY block is owned by the given player name, identity id, Steam id or type (npc | player | pirates). nobody is the exception: it means no block has an owner at all.",
                value =>
                {
                    if (
                        !OwnerRules.TryParseOwnedBy(
                            value,
                            FindIdentityId,
                            out OwnerFilter filter,
                            out string error
                        )
                    )
                        return Error(error);

                    return Ok(group => GridOwnership.AnyBlockOwnedBy(group, filter));
                }
            ),
            Arg(
                "hastype",
                "notype",
                "Finds grids containing blocks of the given types, separated by commas, with or without MyObjectBuilder_. The name must be a block in this world.",
                BuildBlockTypes
            ),
            Arg(
                "hastype-fast",
                "notype-fast",
                "The same as hastype.",
                BuildBlockTypes
            ),
            Arg(
                "hassubtype",
                "nosubtype",
                "Finds grids containing blocks of the given subtypes, separated by commas. The name must be a block in this world.",
                BuildBlockSubtypes
            ),
            Arg(
                "hassubtype-fast",
                "nosubtype-fast",
                "The same as hassubtype.",
                BuildBlockSubtypes
            ),
            NoArg(
                "haspilot",
                null,
                "Finds grids with pilots. Without this condition cleanup commands skip piloted grids by default.",
                HasPilot
            ),
        };

    protected static CleanupCondition Arg(
        string command,
        string invertCommand,
        string helpText,
        Func<string, (bool Ok, string Error, CleanupPredicate Predicate)> build
    ) =>
        new CleanupCondition(
            command,
            invertCommand,
            helpText,
            requiresArgument: true,
            acceptsArgument: true,
            build
        );

    /// <summary>A condition without a value, judged on single grids: it matches when any grid of the group does.</summary>
    protected static CleanupCondition NoArg(
        string command,
        string invertCommand,
        string helpText,
        Func<MyCubeGrid, bool> test
    ) =>
        new CleanupCondition(
            command,
            invertCommand,
            helpText,
            requiresArgument: false,
            acceptsArgument: false,
            _ => Ok(group => AnyGrid(group, test))
        );

    private static bool AnyGrid(IReadOnlyList<MyCubeGrid> group, Func<MyCubeGrid, bool> test)
    {
        for (int i = 0; i < group.Count; i++)
        {
            if (test(group[i]))
                return true;
        }

        return false;
    }

    /// <summary>The grid with the most blocks; the first of them when several tie.</summary>
    private static MyCubeGrid MainGrid(IReadOnlyList<MyCubeGrid> group)
    {
        MyCubeGrid main = group[0];
        for (int i = 1; i < group.Count; i++)
        {
            if (group[i].BlocksCount > main.BlocksCount)
                main = group[i];
        }

        return main;
    }

    private static long TotalBlocks(IReadOnlyList<MyCubeGrid> group)
    {
        long total = 0;
        for (int i = 0; i < group.Count; i++)
            total += group[i].BlocksCount;

        return total;
    }

    private static long TotalPcu(IReadOnlyList<MyCubeGrid> group)
    {
        long total = 0;
        for (int i = 0; i < group.Count; i++)
            total += group[i].BlocksPCU;

        return total;
    }

    private static bool IsGridType(MyCubeGrid grid, string gridType)
    {
        switch (gridType)
        {
            case "static":
                return grid.IsStatic;
            case "ship":
                return !grid.IsStatic;
            case "large":
                return grid.GridSizeEnum == VRage.Game.MyCubeSize.Large;
            case "small":
                return grid.GridSizeEnum == VRage.Game.MyCubeSize.Small;
            default:
                return false;
        }
    }

    private static long? FindIdentityId(string text) =>
        ServerPlugin.Utilities.GetIdentityByNameOrIds(text)?.IdentityId;

    protected static bool HasPower(MyCubeGrid grid)
    {
        foreach (MyCubeBlock block in grid.GetFatBlocks())
        {
            MyResourceSourceComponent source = block.Components?.Get<MyResourceSourceComponent>();
            if (
                source == null
                || !source.ResourceTypes.Contains(MyResourceDistributorComponent.ElectricityId)
            )
                continue;

            if (
                source.HasCapacityRemainingByType(MyResourceDistributorComponent.ElectricityId)
                && source.ProductionEnabledByType(MyResourceDistributorComponent.ElectricityId)
            )
                return true;
        }

        return false;
    }

    protected static bool InsidePlanet(MyCubeGrid grid)
    {
        BoundingSphereD sphere = grid.PositionComp.WorldVolume;
        List<MyVoxelBase> voxels = new List<MyVoxelBase>();
        MyGamePruningStructure.GetAllVoxelMapsInSphere(ref sphere, voxels);

        foreach (MyPlanet planet in voxels.OfType<MyPlanet>())
        {
            double distanceSquared = Vector3D.DistanceSquared(
                sphere.Center,
                planet.PositionComp.WorldVolume.Center
            );
            if (distanceSquared <= planet.MaximumRadius * planet.MaximumRadius / 2)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The position of a player who is alive in the world. A player who is dead or on the respawn
    /// screen has none (the game reports them at 0,0,0), so they are never near a grid.
    /// </summary>
    private static bool TryGetLivePosition(MyPlayer player, out Vector3D position)
    {
        position = default;

        MyCharacter character = player.Character;
        var entity = player.Controller?.ControlledEntity?.Entity;
        if (character == null || character.IsDead || character.MarkedForClose || entity == null)
            return false;

        position = entity.PositionComp.GetPosition();
        return true;
    }

    private static List<Vector3D> LivePlayerPositions()
    {
        List<Vector3D> positions = new List<Vector3D>();
        foreach (MyPlayer player in MySession.Static.Players.GetOnlinePlayers())
        {
            if (TryGetLivePosition(player, out Vector3D position))
                positions.Add(position);
        }

        return positions;
    }

    private static bool IsWithin(List<Vector3D> positions, MyCubeGrid grid, double distanceSquared)
    {
        Vector3D gridPosition = grid.PositionComp.GetPosition();
        foreach (Vector3D position in positions)
        {
            if (Vector3D.DistanceSquared(position, gridPosition) < distanceSquared)
                return true;
        }

        return false;
    }

    /// <summary>The grids that have working power, found once for a scan instead of for every group.</summary>
    private static List<(long Id, Vector3D Position)> PoweredGridPositions()
    {
        List<(long Id, Vector3D Position)> powered = new List<(long Id, Vector3D Position)>();
        foreach (MyCubeGrid grid in MyEntities.GetEntities().OfType<MyCubeGrid>())
        {
            if (grid.Projector == null && !grid.MarkedForClose && IsPowered(grid))
                powered.Add((grid.EntityId, grid.PositionComp.GetPosition()));
        }

        return powered;
    }

    // Power state lives on the grid's resource distributor, which is null for grids with no power
    // systems. A grid whose power switch is on but has no working power does not count.
    private static bool IsPowered(MyCubeGrid grid)
    {
        MyResourceDistributorComponent distributor = grid.GridSystems?.ResourceDistributor;
        if (distributor == null)
            return false;

        MyResourceStateEnum state = distributor.ResourceStateByType(
            MyResourceDistributorComponent.ElectricityId
        );
        return state != MyResourceStateEnum.NoPower && state != MyResourceStateEnum.Disconnected;
    }

    /// <summary>True when no powered grid outside the group is within the distance of any grid of the group.</summary>
    private static bool NoPoweredGridWithin(
        IReadOnlyList<MyCubeGrid> group,
        List<(long Id, Vector3D Position)> powered,
        double distanceSquared
    )
    {
        foreach (var other in powered)
        {
            bool inGroup = false;
            for (int i = 0; i < group.Count && !inGroup; i++)
                inGroup = group[i].EntityId == other.Id;

            if (inGroup)
                continue;

            for (int i = 0; i < group.Count; i++)
            {
                if (
                    Vector3D.DistanceSquared(other.Position, group[i].PositionComp.GetPosition())
                    < distanceSquared
                )
                    return false;
            }
        }

        return true;
    }

    protected static bool CenterDistanceLessThan(MyCubeGrid grid, double distance)
    {
        double distanceSquared = distance * distance;
        return Vector3D.DistanceSquared(Vector3D.Zero, grid.PositionComp.GetPosition())
            < distanceSquared;
    }

    private static (bool Ok, string Error, CleanupPredicate Predicate) BuildBlockTypes(string value)
    {
        if (
            !BlockDefinitionIndex
                .Current()
                .TryResolveTypes(
                    value,
                    allowArmor: false,
                    out HashSet<MyObjectBuilderType> types,
                    out string error
                )
        )
            return Error(error);

        return Ok(group => AnyGrid(group, grid => HasBlockOfType(grid, types)));
    }

    private static (bool Ok, string Error, CleanupPredicate Predicate) BuildBlockSubtypes(
        string value
    )
    {
        if (
            !BlockDefinitionIndex
                .Current()
                .TryResolveSubtypes(
                    value,
                    allowArmor: false,
                    out HashSet<MyStringHash> subtypes,
                    out string error
                )
        )
            return Error(error);

        return Ok(group => AnyGrid(group, grid => HasBlockOfSubtype(grid, subtypes)));
    }

    private static bool HasBlockOfType(MyCubeGrid grid, HashSet<MyObjectBuilderType> types)
    {
        foreach (MyCubeBlock block in grid.GetFatBlocks())
        {
            if (types.Contains(block.BlockDefinition.Id.TypeId))
                return true;
        }

        return false;
    }

    private static bool HasBlockOfSubtype(MyCubeGrid grid, HashSet<MyStringHash> subtypes)
    {
        foreach (MyCubeBlock block in grid.GetFatBlocks())
        {
            if (subtypes.Contains(block.BlockDefinition.Id.SubtypeId))
                return true;
        }

        return false;
    }

    protected static (bool Ok, string Error, CleanupPredicate Predicate) Ok(
        CleanupPredicate predicate
    ) => (true, null, predicate);

    protected static (bool Ok, string Error, CleanupPredicate Predicate) Error(string error) =>
        (false, error, null);

    private static (bool Ok, string Error, CleanupPredicate Predicate) ParseCount(
        string condition,
        string value,
        Func<int, CleanupPredicate> build
    ) =>
        CleanupConditionRules.TryParseCount(condition, value, out int count, out string error)
            ? Ok(build(count))
            : Error(error);

    private static (bool Ok, string Error, CleanupPredicate Predicate) ParseDistance(
        string condition,
        string value,
        Func<double, CleanupPredicate> build
    ) =>
        CleanupConditionRules.TryParseDistance(condition, value, out double distance, out string error)
            ? Ok(build(distance))
            : Error(error);

    /// <summary>Splits a rule into words; a word in double quotes may contain spaces.</summary>
    private static string[] TokenizeCleanupRule(string text)
    {
        List<string> tokens = new List<string>();
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            int end = text[i] == '"' ? text.IndexOf('"', i + 1) : -1;
            if (end >= 0)
            {
                end++;
            }
            else
            {
                end = i;
                while (end < text.Length && !char.IsWhiteSpace(text[end]))
                    end++;
            }

            tokens.Add(text.Substring(i, end - i).Trim('"'));
            i = end;
        }

        return tokens.ToArray();
    }

    internal static bool MatchesCleanupRule(MyCubeGrid grid, string conditions, out string error)
    {
        string[] args = TokenizeCleanupRule(conditions);
        if (!TryBuildCleanupPredicates(args, out List<CleanupPredicate> predicates, out _, out error))
            return false;

        MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group =
            MyCubeGridGroups.Static.Mechanical.GetGroup(grid);
        if (group == null || !IsCleanupCandidate(grid))
            return false;

        try
        {
            return MatchesCleanupGroup(group, predicates, out _);
        }
        catch (Exception ex)
        {
            PluginLog.Debug(ex, "Evaluating a cleanup rule failed");
            error = CleanupConditionRules.DescribeEvaluationFailure(ex);
            return false;
        }
    }
}
