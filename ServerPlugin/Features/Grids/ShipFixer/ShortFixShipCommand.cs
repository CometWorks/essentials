using PluginSdk.Commands;
using ServerPlugin.Features.Grids;
using ServerPlugin.Features.Support;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Grids.ShipFixer;

// The short player form kept for the Torch-era !fixship command. The full form remains
// available as !ess fixship; both run the same code.
[CommandRoot("fixship", "Essentials", "Fix the ship you look at, or one by name")]
public sealed class ShortFixShipCommand : EssentialsCommandModule
{
    [Command("", "Cuts and pastes a ship you are looking at or with the given name.")]
    [Permission(MyPromoteLevel.None)]
    public void FixShip(string gridName = null) =>
        ShipFixerCommands.FixShipPlayer(Context, gridName);
}
