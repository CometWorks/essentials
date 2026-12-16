using PluginSdk.Commands;
using ServerPlugin.Features.Support;
using ServerPlugin.Features.World;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.World;

// The short player form kept for the Torch-era !stone command. The full form remains
// available as !ess stone; both run the same code.
[CommandRoot("stone", "Stone Cleanup", "Remove Stone ore from an owned grid")]
public sealed class ShortStoneCommand : EssentialsCommandModule
{
    [Command("", "Remove Stone ore from the controlled or looked-at grid group.")]
    [Permission(MyPromoteLevel.None)]
    public void DeleteStone(bool outputCount = false) =>
        StoneCommand.Execute(Context, outputCount);
}
