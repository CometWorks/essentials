using ServerPlugin.Features.Administration;
using Shared.Config;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

public class ConfigValidationTests
{
    [Fact]
    public void Duplicate_auto_command_names_are_reported()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands =
            [
                Command("Morning"),
                Command("morning"),
            ],
        };

        Assert.Contains(
            ConfigValidator.Validate(config),
            problem => SharedText.ContainsOrdinal(problem, "used more than once")
        );
    }

    [Fact]
    public void Auto_command_without_steps_is_reported()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands = [new AutoCommand { Name = "Empty", Steps = [] }],
        };

        Assert.Contains(ConfigValidator.Validate(config), problem => SharedText.ContainsOrdinal(problem, "no steps"));
    }

    [Fact]
    public void RunAuto_target_must_exist()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands =
            [
                new AutoCommand
                {
                    Name = "First",
                    Steps =
                    [
                        new CommandStep { Action = StepAction.RunAuto, Command = "Missing" },
                    ],
                },
            ],
        };

        Assert.Contains(ConfigValidator.Validate(config), problem => SharedText.ContainsOrdinal(problem, "Missing"));
    }

    [Fact]
    public void Enabled_discord_handler_needs_a_channel()
    {
        PluginConfig config = new PluginConfig
        {
            DiscordLogHandlers =
            [
                new DiscordLogHandlerConfig
                {
                    Name = "Logs",
                    Enabled = true,
                    MinLevel = DiscordLogLevel.Warning,
                    MaxLevel = DiscordLogLevel.Fatal,
                },
            ],
        };

        Assert.Contains(
            ConfigValidator.Validate(config),
            problem => SharedText.ContainsOrdinal(problem, "channel ID is required")
        );
    }

    [Fact]
    public void Duplicate_auto_command_ids_are_reported()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands =
            [
                new AutoCommand { Id = "same", Name = "One", Steps = [new CommandStep()] },
                new AutoCommand { Id = "same", Name = "Two", Steps = [new CommandStep()] },
            ],
        };

        Assert.Contains(
            ConfigValidator.Validate(config),
            problem => SharedText.ContainsOrdinal(problem, "id is used more than once")
        );
    }

    [Fact]
    public void Negative_home_cooldown_is_reported()
    {
        PluginConfig config = new PluginConfig { HomeCooldownSeconds = -1 };
        Assert.Contains(
            ConfigValidator.Validate(config),
            problem => SharedText.ContainsOrdinal(problem, "cooldown cannot be negative")
        );
    }

    private static AutoCommand Command(string name) =>
        new AutoCommand
        {
            Name = name,
            Steps = [new CommandStep { Action = StepAction.None }],
        };
}
