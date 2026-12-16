using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using PluginSdk.Commands;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using Sandbox.Game.World.Generator;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Groups;
using VRage.Network;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class CleanupCommands : CleanupCommandBase
{
    internal static (string Name, string Caption)[] ConditionOptions() =>
        CleanupConditions
            .SelectMany(condition =>
                string.IsNullOrEmpty(condition.InvertCommand)
                    ? new[] { condition.Command }
                    : new[] { condition.Command, condition.InvertCommand }
            )
            .Select(name => (name, ConditionCaption(name)))
            .ToArray();

    private static string ConditionCaption(string name) =>
        name switch
        {
            "name" => "Name",
            "blockslessthan" => "Blocks less than",
            "blocksgreaterthan" => "Blocks greater than",
            "pcugreaterthan" => "PCU greater than",
            "pculessthan" => "PCU less than",
            "hasgridtype" => "Has grid type",
            "hasownertype" => "Has owner type",
            "haspower" => "Has power",
            "nopower" => "No power",
            "insideplanet" => "Inside planet",
            "playerdistancelessthan" => "Player distance less than",
            "playerdistancegreaterthan" => "Player distance greater than",
            "poweredgriddistancegreaterthan" => "Powered grid distance greater than",
            "centerdistancelessthan" => "Center distance less than",
            "centerdistancegreaterthan" => "Center distance greater than",
            "ownedby" => "Owned by",
            "hastype" => "Has type",
            "notype" => "No type",
            "hastype-fast" => "Has type (fast)",
            "notype-fast" => "No type (fast)",
            "hassubtype" => "Has subtype",
            "nosubtype" => "No subtype",
            "hassubtype-fast" => "Has subtype (fast)",
            "nosubtype-fast" => "No subtype (fast)",
            "haspilot" => "Has pilot",
            _ => name,
        };

    [Command("admin cleanup scan", "Find grids matching cleanup conditions.")]
    [Permission(MyPromoteLevel.Admin)]
    public string CleanupScan(params string[] args)
    {
        if (!TryScanCleanupGrids(args, out List<MyCubeGrid> grids, out string error))
            return error;

        return $"Found {grids.Count} grids matching the given conditions.";
    }

    [Command("admin cleanup list", "List grids matching cleanup conditions.")]
    [Permission(MyPromoteLevel.Admin)]
    public string CleanupList(params string[] args)
    {
        if (!TryScanCleanupGrids(args, out List<MyCubeGrid> grids, out string error))
            return error;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine(Inv($"Found {grids.Count} grids matching the given conditions."));
        foreach (MyCubeGrid grid in grids.OrderBy(grid => grid.DisplayName, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine(
                Inv($"{grid.DisplayName} ({grid.BlocksCount:#,##0} block(s), {grid.BlocksPCU:#,##0} PCU, entity {grid.EntityId})")
            );

        return sb.ToString();
    }

    [Command("admin cleanup delete", "Delete grids matching cleanup conditions.")]
    [Permission(MyPromoteLevel.Admin)]
    public void CleanupDelete(params string[] args)
    {
        // A delete with no condition is refused; the single word all means every grid without a pilot
        if (
            !CleanupConditionRules.TryResolveDeleteConditions(
                args,
                out IReadOnlyList<string> conditions,
                out string refusal
            )
        )
        {
            Context.Respond(refusal);
            return;
        }

        if (!TryScanCleanupGrids(conditions, out List<MyCubeGrid> grids, out string error))
        {
            Context.Respond(error);
            return;
        }

        if (grids.Count == 0)
        {
            Context.Respond("Found 0 grids matching the given conditions.");
            return;
        }

        // Every run, the confirming one too, leaves out the grids of players the caller does not outrank
        grids = WithoutProtectedGrids(grids, out int skipped);
        string skippedText = RankProtection.SkippedText(skipped, "grid(s)");
        if (grids.Count == 0)
        {
            Context.Respond("Deleted 0 grids matching the given conditions." + skippedText);
            return;
        }

        string operation = "cleanup delete:" + JoinWith(' ', args);
        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will delete {grids.Count:#,##0} grid(s). Run the same command again within 30 seconds to confirm.")
                    + skippedText
            )
        )
            return;

        int count = 0;
        foreach (MyCubeGrid grid in grids)
        {
            if (grid.MarkedForClose)
                continue;

            Plugin.Instance?.Log.Info(
                "Cleanup deleting grid {0}: {1}",
                grid.EntityId,
                grid.DisplayName
            );
            EjectPilots(grid);
            grid.Close();
            count++;
        }

        Context.Respond(
            Inv($"Deleted {count:#,##0} grids matching the given conditions.") + skippedText
        );
        Plugin.Instance?.Log.Info(
            "Cleanup deleted {0} grids matching conditions: {1}",
            count,
            JoinWith(' ', args)
        );
    }

    [Command("admin cleanup delete floatingobjects", "Delete floating objects.")]
    [Permission(MyPromoteLevel.Admin)]
    public void CleanupDeleteFloatingObjects()
    {
        List<MyFloatingObject> objects = MyEntities
            .GetEntities()
            .OfType<MyFloatingObject>()
            .ToList();
        if (objects.Count == 0)
        {
            Context.Respond("Deleted 0 floating objects.");
            return;
        }

        if (
            !ConfirmMaintenance(
                "cleanup delete floatingobjects",
                Inv($"This will delete {objects.Count:#,##0} floating object(s). Run the same command again within 30 seconds to confirm.")
            )
        )
            return;

        int count = 0;
        foreach (MyFloatingObject floater in objects)
        {
            if (floater.MarkedForClose)
                continue;

            Plugin.Instance?.Log.Info(
                "Cleanup deleting floating object {0}: {1}",
                floater.EntityId,
                floater.DisplayName
            );
            floater.Close();
            count++;
        }

        Context.Respond(Inv($"Deleted {count:#,##0} floating objects."));
        Plugin.Instance?.Log.Info("Cleanup deleted {0} floating objects", count);
    }

    [Command("admin cleanup help", "List cleanup conditions.")]
    [Permission(MyPromoteLevel.Admin)]
    public string CleanupHelp()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Cleanup conditions:");
        foreach (CleanupCondition condition in CleanupConditions)
        {
            string aliases = string.IsNullOrEmpty(condition.InvertCommand)
                ? condition.Command
                : condition.Command + " / " + condition.InvertCommand;
            sb.AppendLine(Inv($"{aliases}: {condition.HelpText}"));
        }
        sb.AppendLine("No haspilot condition means piloted grids are skipped by default.");
        sb.AppendLine(
            "Conditions judge a ship together with everything attached by rotors, hinges and pistons."
        );
        sb.AppendLine("cleanup delete needs a condition; cleanup delete all deletes every grid without a pilot.");
        return sb.ToString();
    }
}
