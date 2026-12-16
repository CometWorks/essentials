using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;
using ServerPlugin.Features.Administration;
using Shared.Config;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The legacy importer only reads the config written by this repo's main branch: an
/// Essentials.cfg whose root is &lt;PluginConfig&gt;. Anything else is reported as an error.
/// </summary>
public sealed class ConfigImportDetectionTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ess-detect-" + Guid.NewGuid().ToString("N"));

    public ConfigImportDetectionTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary folder does not fail the test.
        }
    }

    private string Write(string name, string xml)
    {
        string path = Path.Combine(folder, name);
        TestFiles.WriteAllTextAtomically(path, xml);
        return path;
    }

    private static PluginConfig MainBranchSettings() =>
        new PluginConfig
        {
            Motd = "Welcome back",
            NewUserMotd = "Welcome",
            MaxHomesPerPlayer = 7,
            StoneCooldownInSeconds = 45,
            OnRestartSequence = "Nightly",
            InfoCommands = [new InfoCommand { Command = "rules", ChatResponse = "Be nice" }],
            AutoCommands =
            [
                new AutoCommand
                {
                    Name = "Nightly",
                    Trigger = AutoTrigger.Scheduled,
                    Interval = "04:00:00",
                    Steps =
                    [
                        new CommandStep
                        {
                            Delay = "00:01:00",
                            Action = StepAction.Announce,
                            Command = "Restart in 1 minute",
                        },
                        new CommandStep { Action = StepAction.Restart },
                    ],
                },
            ],
        };

    // As the main branch saves it: XmlSerializer into a string, so the header says utf-16.
    private static string MainBranchConfig()
    {
        using (StringWriter writer = new StringWriter(CultureInfo.InvariantCulture))
        {
            new XmlSerializer(typeof(PluginConfig)).Serialize(writer, MainBranchSettings());
            return writer.ToString();
        }
    }

    private static void AssertMainBranchValues(PluginConfig config)
    {
        Assert.Equal("Welcome back", config.Motd);
        Assert.Equal("Welcome", config.NewUserMotd);
        Assert.Equal(7, config.MaxHomesPerPlayer);
        Assert.Equal(45, config.StoneCooldownInSeconds);
        Assert.Equal("Nightly", config.OnRestartSequence);
        AutoCommand nightly = config.AutoCommands.Single(command => command.Name == "Nightly");
        Assert.Equal(AutoTrigger.Scheduled, nightly.Trigger);
        Assert.Equal(2, nightly.Steps.Count);
        Assert.Equal(StepAction.Announce, nightly.Steps[0].Action);
        Assert.Equal(StepAction.Restart, nightly.Steps[1].Action);
        InfoCommand rules = Assert.Single(config.InfoCommands, info => info.Command == "rules");
        Assert.Equal("Be nice", rules.ChatResponse);
    }

    [Fact]
    public void The_serialized_test_config_has_the_main_branch_root_and_a_utf16_header()
    {
        string xml = MainBranchConfig();

        Assert.Contains("encoding=\"utf-16\"", xml, StringComparison.Ordinal);
        Assert.Contains("<PluginConfig", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void A_main_branch_essentials_config_is_checked_without_errors()
    {
        string path = Write("Essentials.cfg", MainBranchConfig());

        ConfigImporter.ImportReport report = ConfigImporter.Check(path, new TestLogger());

        Assert.False(report.HasErrors, report.ToText());
        Assert.NotEmpty(report.Imported);
    }

    [Fact]
    public void A_main_branch_essentials_config_is_imported_with_its_values()
    {
        // Saved as UTF-8 although the header says utf-16, as the main branch writes it.
        string path = Write("Essentials.cfg", MainBranchConfig());

        PluginConfig config = new PluginConfig();
        ConfigImporter.ImportReport report = ConfigImporter.ImportInto(path, config, new TestLogger());

        Assert.False(report.HasErrors, report.ToText());
        AssertMainBranchValues(config);
    }

    [Fact]
    public void The_file_name_does_not_matter_only_the_root()
    {
        string path = Write("SomethingElse.cfg", MainBranchConfig());

        PluginConfig config = new PluginConfig();
        ConfigImporter.ImportReport report = ConfigImporter.ImportInto(path, config, new TestLogger());

        Assert.False(report.HasErrors, report.ToText());
        Assert.Equal("Welcome back", config.Motd);
    }

    [Fact]
    public void An_uploaded_config_is_checked_in_memory()
    {
        // As the page sends it: the raw bytes of a UTF-8 file whose header says utf-16.
        byte[] content = Encoding.UTF8.GetBytes(MainBranchConfig());

        ConfigImporter.ImportReport report = ConfigImporter.Check("Essentials.cfg", content, new TestLogger());

        Assert.False(report.HasErrors, report.ToText());
        Assert.Equal("Essentials.cfg", report.Source);
        Assert.NotEmpty(report.Imported);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public void An_uploaded_config_with_a_byte_order_mark_is_read()
    {
        string xml = MainBranchConfig().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
        byte[] content = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(xml)).ToArray();

        ConfigImporter.ImportReport report = ConfigImporter.Check("Essentials.cfg", content, new TestLogger());

        Assert.False(report.HasErrors, report.ToText());
    }

    [Theory]
    [InlineData("EssentialsConfig")]
    [InlineData("MagnetarConfig")]
    [InlineData("S_Config")]
    public void A_config_of_another_plugin_is_not_an_essentials_config(string root)
    {
        string xml = "<" + root + "><Motd>Hello</Motd></" + root + ">";
        string path = Write("Essentials.cfg", xml);

        ConfigImporter.ImportReport fromFile = ConfigImporter.Check(path, new TestLogger());
        ConfigImporter.ImportReport fromUpload = ConfigImporter.Check(
            "Essentials.cfg",
            Encoding.UTF8.GetBytes(xml),
            new TestLogger()
        );

        foreach (ConfigImporter.ImportReport report in new[] { fromFile, fromUpload })
        {
            Assert.True(report.HasErrors);
            string error = Assert.Single(report.Errors);
            Assert.Contains("not an Essentials config", error, StringComparison.Ordinal);
            Assert.Contains(root, error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_config_of_another_plugin_changes_nothing()
    {
        string path = Write("SensEssentials.cfg", "<EssentialsConfig><Motd>Sens welcome</Motd></EssentialsConfig>");
        PluginConfig config = new PluginConfig { Motd = "Current" };

        ConfigImporter.ImportReport report = ConfigImporter.ImportInto(path, config, new TestLogger());

        Assert.True(report.HasErrors);
        Assert.Equal("Current", config.Motd);
    }

    [Fact]
    public void An_empty_or_broken_upload_is_an_error()
    {
        ConfigImporter.ImportReport empty = ConfigImporter.Check("Essentials.cfg", [], new TestLogger());
        ConfigImporter.ImportReport broken = ConfigImporter.Check(
            "Essentials.cfg",
            Encoding.UTF8.GetBytes("<PluginConfig><Motd>"),
            new TestLogger()
        );
        ConfigImporter.ImportReport unnamed = ConfigImporter.Check("", [], new TestLogger());

        Assert.Equal(["The file is empty."], empty.Errors);
        Assert.Single(broken.Errors);
        Assert.StartsWith("Could not read the XML", broken.Errors[0], StringComparison.Ordinal);
        Assert.Equal("uploaded file", unnamed.Source);
    }

    [Fact]
    public void An_empty_or_broken_file_is_an_error()
    {
        string empty = Write("Empty.cfg", "");
        string broken = Write("Broken.cfg", "<PluginConfig><Motd>");

        ConfigImporter.ImportReport emptyReport = ConfigImporter.Check(empty, new TestLogger());
        ConfigImporter.ImportReport brokenReport = ConfigImporter.Check(broken, new TestLogger());

        Assert.Equal(["The file is empty."], emptyReport.Errors);
        string error = Assert.Single(brokenReport.Errors);
        Assert.StartsWith("Could not read the XML", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_path_the_game_server_cannot_see_says_so()
    {
        string missing = Path.Combine(folder, "nowhere", "Essentials.cfg");

        ConfigImporter.ImportReport report = ConfigImporter.Check(missing, new TestLogger());

        string error = Assert.Single(report.Errors);
        Assert.StartsWith("File not found on the game server: " + missing, error, StringComparison.Ordinal);
    }
}
