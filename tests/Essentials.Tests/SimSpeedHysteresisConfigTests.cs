using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

/// <summary>Sim speed hysteresis in the config: validation and the saved XML.</summary>
public class SimSpeedHysteresisConfigTests
{
    // ----- Validation -------------------------------------------------------

    private static AutoCommand SimCommand(float recovery, AutoTrigger trigger = AutoTrigger.SimSpeed) =>
        new AutoCommand
        {
            Name = "Lag",
            Trigger = trigger,
            Compare = TriggerCompare.LessThan,
            TriggerRatio = 0.4f,
            HysteresisEnabled = true,
            HysteresisRatio = recovery,
            Steps = [new CommandStep { Action = StepAction.None }],
        };

    private static List<string> HysteresisProblems(AutoCommand command) =>
        ConfigValidator
            .Validate(new PluginConfig { AutoCommands = [command] })
            .Where(problem => SharedText.ContainsOrdinal(problem, "hysteresis"))
            .ToList();

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-0.1f)]
    [InlineData(1.01f)]
    [InlineData(5f)]
    public void A_hysteresis_ratio_outside_zero_to_one_is_reported(float recovery)
    {
        List<string> problems = HysteresisProblems(SimCommand(recovery));

        string problem = Assert.Single(problems);
        Assert.Contains("'Lag'", problem, StringComparison.Ordinal);
        Assert.Contains("0 to 1", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.7f)]
    [InlineData(1f)]
    public void A_hysteresis_ratio_from_zero_to_one_is_accepted(float recovery)
    {
        Assert.Empty(HysteresisProblems(SimCommand(recovery)));
    }

    [Fact]
    public void A_hysteresis_ratio_is_only_checked_for_the_sim_speed_trigger()
    {
        Assert.Empty(HysteresisProblems(SimCommand(5f, AutoTrigger.Disabled)));
    }

    // ----- Saved config -----------------------------------------------------

    [Fact]
    public void The_hysteresis_fields_survive_saving_and_loading_the_config()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands =
            [
                new AutoCommand
                {
                    Id = "lag",
                    Name = "Lag",
                    Trigger = AutoTrigger.SimSpeed,
                    Compare = TriggerCompare.GreaterThan,
                    TriggerRatio = 0.9f,
                    TriggerCount = 12,
                    Interval = "00:10:00",
                    HysteresisEnabled = true,
                    HysteresisRatio = 0.55f,
                    Steps = [new CommandStep { Action = StepAction.Command, Command = "!save" }],
                },
            ],
        };

        PluginConfig loaded = RoundTrip(config, out string xml);

        Assert.Contains("<HysteresisEnabled>true</HysteresisEnabled>", xml, StringComparison.Ordinal);
        Assert.Contains("<HysteresisRatio>0.55</HysteresisRatio>", xml, StringComparison.Ordinal);
        AutoCommand command = Assert.Single(loaded.AutoCommands);
        Assert.True(command.HysteresisEnabled);
        Assert.Equal(0.55f, command.HysteresisRatio);
        Assert.Equal(12d, command.TriggerCount);
        Assert.Equal("00:10:00", command.Interval);
        Assert.Equal(0.9f, command.TriggerRatio);
    }

    [Fact]
    public void A_saved_config_without_the_hysteresis_fields_loads_with_it_off_and_the_default_ratio()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands =
            [
                new AutoCommand
                {
                    Id = "lag",
                    Name = "Lag",
                    Trigger = AutoTrigger.SimSpeed,
                    Steps = [new CommandStep { Action = StepAction.None }],
                },
            ],
        };
        string xml = Serialize(config)
            .Replace("<HysteresisEnabled>false</HysteresisEnabled>", "")
            .Replace("<HysteresisRatio>0.7</HysteresisRatio>", "");
        Assert.DoesNotContain("Hysteresis", xml, StringComparison.Ordinal);

        PluginConfig loaded = Deserialize(xml);

        AutoCommand command = Assert.Single(loaded.AutoCommands);
        Assert.False(command.HysteresisEnabled);
        Assert.Equal(0.7f, TriggerMath.RecoveryRatio(command.HysteresisRatio));
    }

    private static PluginConfig RoundTrip(PluginConfig config, out string xml)
    {
        xml = Serialize(config);
        return Deserialize(xml);
    }

    private static string Serialize(PluginConfig config)
    {
        using (StringWriter writer = new StringWriter(CultureInfo.InvariantCulture))
        {
            new XmlSerializer(typeof(PluginConfig)).Serialize(writer, config);
            return writer.ToString();
        }
    }

    private static PluginConfig Deserialize(string xml)
    {
        XmlReaderSettings settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using (StringReader text = new StringReader(xml))
        using (XmlReader reader = XmlReader.Create(text, settings))
            return (PluginConfig?)new XmlSerializer(typeof(PluginConfig)).Deserialize(reader)
                ?? throw new InvalidOperationException("The XML holds no configuration.");
    }
}
