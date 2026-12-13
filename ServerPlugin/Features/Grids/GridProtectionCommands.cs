using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Groups;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class GridProtectionCommands : EssentialsCommandModule
{
    [Command(
        "admin protect",
        "Protect a named or looked-at mechanical grid group from damage and/or editing."
    )]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void ProtectGrid(params string[] arguments)
    {
        if (
            !TryParseProtectionArguments(
                arguments,
                out string gridName,
                out bool allowDamage,
                out bool allowEdit
            )
        )
            return;

        if (
            !TryResolveProtectionGroup(
                "protect",
                gridName,
                out MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group
            )
        )
            return;

        List<MyCubeGrid> grids = group
            .Nodes.Select(node => node.NodeData)
            .Where(IsUsableGrid)
            .ToList();
        if (grids.Count == 0)
        {
            Context.Respond("Could not find a usable grid in that mechanical group.");
            return;
        }

        // Blocking damage and editing makes a grid safer. Allowing damage on a grid that blocks it
        // takes that shelter away, which the owners of the grid and whoever sits in it must not suffer
        if (allowDamage && DamageRefusal(grids, "allow damage to a grid") is string refusal)
        {
            Context.Respond(refusal);
            return;
        }

        foreach (MyCubeGrid grid in grids)
        {
            grid.DestructibleBlocks = allowDamage;
            grid.Editable = allowEdit;
        }

        Context.Respond(
            $"Protected {grids.Count} grid(s): damage {(allowDamage ? "allowed" : "blocked")}, "
                + $"editing {(allowEdit ? "allowed" : "blocked")}."
        );
    }

    [Command(
        "admin unprotect",
        "Remove damage and edit protection from a named or looked-at mechanical grid group."
    )]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void UnprotectGrid(params string[] gridNameWords)
    {
        string gridName = JoinWith(' ', gridNameWords ?? Array.Empty<string>()).Trim();
        if (
            !TryResolveProtectionGroup(
                "unprotect",
                gridName,
                out MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group
            )
        )
            return;

        List<MyCubeGrid> grids = group
            .Nodes.Select(node => node.NodeData)
            .Where(IsUsableGrid)
            .ToList();
        if (grids.Count == 0)
        {
            Context.Respond("Could not find a usable grid in that mechanical group.");
            return;
        }

        if (DamageRefusal(grids, "unprotect a grid") is string refusal)
        {
            Context.Respond(refusal);
            return;
        }

        foreach (MyCubeGrid grid in grids)
        {
            grid.DestructibleBlocks = true;
            grid.Editable = true;
        }

        Context.Respond($"Unprotected {grids.Count} grid(s): damage and editing allowed.");
    }

    // The refusal for making the grids damageable, or null when the caller may go ahead. Only the grids
    // that block damage now are looked at: a grid that already takes damage loses nothing.
    private string DamageRefusal(IEnumerable<MyCubeGrid> grids, string action)
    {
        List<MyCubeGrid> sheltered = grids.Where(grid => !grid.DestructibleBlocks).ToList();
        return RankProtection.IdentitiesRefusal(
                Context.Caller,
                RankProtectionTargets.OwnersOf(sheltered),
                action + " owned by"
            )
            ?? RankProtection.IdentitiesRefusal(
                Context.Caller,
                RankProtectionTargets.PeopleAboard(sheltered),
                action + " occupied by"
            );
    }

    private bool TryParseProtectionArguments(
        string[] arguments,
        out string gridName,
        out bool allowDamage,
        out bool allowEdit
    )
    {
        allowDamage = false;
        allowEdit = false;
        List<string> gridNameWords = new List<string>();

        foreach (string argument in arguments ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(argument))
                continue;

            if (string.Equals(argument, "-allowDamage", StringComparison.OrdinalIgnoreCase))
            {
                allowDamage = true;
                continue;
            }

            if (string.Equals(argument, "-allowEdit", StringComparison.OrdinalIgnoreCase))
            {
                allowEdit = true;
                continue;
            }

            if (argument.Length > 0 && argument[0] == '-')
            {
                gridName = null;
                Context.Respond(
                    $"Unknown option '{argument}'. Usage: !ess admin protect [gridName] [-allowDamage] [-allowEdit]"
                );
                return false;
            }

            gridNameWords.Add(argument);
        }

        gridName = JoinWith(' ', gridNameWords).Trim();
        return true;
    }

    private bool TryResolveProtectionGroup(
        string command,
        string gridName,
        out MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group
    )
    {
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group> groups;
        if (string.IsNullOrWhiteSpace(gridName))
        {
            MyCharacter character = GetCallerCharacter(
                $"Console has no Character so cannot use this command. Use !ess admin {command} <gridName> instead!"
            );
            if (character == null)
            {
                group = null;
                return false;
            }

            groups = GridGroupFinder.FindLookAtMechanicalGridGroup(character);
        }
        else
        {
            groups = GridGroupFinder.FindMechanicalGridGroup(gridName);
        }

        if (TryGetSingleMechanicalGroup(groups, out group, out string error))
            return true;

        Context.Respond(error);
        return false;
    }
}
