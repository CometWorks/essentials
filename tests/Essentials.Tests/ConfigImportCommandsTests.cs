using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Tools;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The legacy config import commands (importconfig, importconfig check, importconfig apply) and the
/// configuration check (configcheck), run through the host dispatcher. The list of legacy files
/// comes from a provider, so no test looks at the real server folders; the files the tests read are
/// temporary files they create. Applying a valid import saves into the plugin's data folder, which
/// needs the game's file system, so only the applies that stop before saving are run here.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class ConfigImportCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string NotLoaded = "Configuration is not loaded.";
    private const string NoSources = "No legacy config was found. Pass a full path to the file.";
    private const string MainConfig = "<PluginConfig><Motd>Hello</Motd></PluginConfig>";

    private readonly CommandHarness harness = new CommandHarness(typeof(ConfigImportCommands));
    private readonly CapturingLogger log = new CapturingLogger();
    private readonly List<string> sources = new List<string>();
    private readonly List<string> tempFiles = new List<string>();
    private int sourceLookups;

    public ConfigImportCommandsTests()
    {
        EssentialsPorts.Log = () => log;
        EssentialsPorts.LegacyConfigSources = () =>
        {
            sourceLookups++;
            return sources.ToArray();
        };
    }

    public void Dispose()
    {
        foreach (string path in tempFiles)
        {
            if (File.Exists(path))
                File.Delete(path);
        }

        harness.Dispose();
    }

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private string?[] Lines(CommandCaller caller, string line) =>
        harness.Run(caller, line).Select(reply => reply.Text).ToArray();

    /// <summary>
    /// A temporary legacy file. Its path uses forward slashes, because a backslash in a command
    /// line escapes the next character; Windows opens such a path just the same.
    /// </summary>
    private string TempFile(string content)
    {
        string path = Path
            .Combine(Path.GetTempPath(), "essentials-importcmd-" + Guid.NewGuid().ToString("N") + ".cfg")
            .Replace('\\', '/');
        TestFiles.WriteAllTextAtomically(path, content);
        tempFiles.Add(path);
        return path;
    }

    private static string Quoted(string path) => "\"" + path + "\"";

    private static void AssertCleanReport(string path, string? text)
    {
        Assert.NotNull(text);
        Assert.StartsWith(
            "Import report for " + path + Environment.NewLine + "Imported: ",
            text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Errors:", text, StringComparison.Ordinal);
    }

    // permission levels

    [Fact]
    public void Every_command_of_the_class_needs_Admin()
    {
        List<string> seen = new List<string>();
        foreach (
            MethodInfo method in typeof(ConfigImportCommands).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )
        )
        {
            CommandAttribute? command = method.GetCustomAttribute<CommandAttribute>();
            if (command == null)
                continue;

            PermissionAttribute? permission = method.GetCustomAttribute<PermissionAttribute>();
            Assert.NotNull(permission);
            Assert.Equal(MyPromoteLevel.Admin, permission.Level);
            seen.Add(command.Command);
        }

        Assert.Equal(
            new[]
            {
                "admin configcheck",
                "admin importconfig",
                "admin importconfig apply",
                "admin importconfig check",
            },
            seen.OrderBy(name => name, StringComparer.Ordinal).ToArray()
        );
    }

    [Theory]
    [InlineData(MyPromoteLevel.None)]
    [InlineData(MyPromoteLevel.Scripter)]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Below_Admin_every_command_is_refused_and_touches_nothing(MyPromoteLevel level)
    {
        string file = TempFile(MainConfig);
        sources.Add(file);

        foreach (
            string line in new[]
            {
                "!ess admin importconfig",
                "!ess admin importconfig check",
                "!ess admin importconfig check " + Quoted(file),
                "!ess admin importconfig apply",
                "!ess admin importconfig apply " + Quoted(file),
                "!ess admin configcheck",
            }
        )
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
            Assert.Equal("Essentials", reply.Author);
        }

        Assert.Equal(0, sourceLookups);
        Assert.True(File.Exists(file));
        Assert.Equal(MainConfig, File.ReadAllText(file));
        Assert.Empty(log.Entries);
    }

    // importconfig (list)

    [Fact]
    public void Importconfig_without_legacy_files_says_none_were_found()
    {
        Assert.Equal("No legacy Essentials configs were found.", Reply(Callers.Admin, "!ess admin importconfig"));
        Assert.Equal(1, sourceLookups);
    }

    [Fact]
    public void Importconfig_lists_each_legacy_file_on_its_own_line()
    {
        sources.Add("C:/UserData/Essentials.cfg");
        sources.Add("D:/Backup/Essentials.cfg");

        Assert.Equal(
            "Legacy configs:\nC:/UserData/Essentials.cfg\nD:/Backup/Essentials.cfg",
            Reply(Callers.Admin, "!ess admin importconfig")
        );
    }

    [Fact]
    public void Importconfig_works_for_an_Owner_and_for_the_console()
    {
        sources.Add("C:/UserData/Essentials.cfg");

        Assert.Equal("Legacy configs:\nC:/UserData/Essentials.cfg", Reply(Callers.Owner, "!ess admin importconfig"));
        Assert.Equal("Legacy configs:\nC:/UserData/Essentials.cfg", Reply(Callers.Console, "!ess admin importconfig"));
    }

    // importconfig check

    [Theory]
    [InlineData("check")]
    [InlineData("apply")]
    public void Check_and_apply_without_a_path_or_a_legacy_file_say_none_was_found(string verb)
    {
        Assert.Equal(NoSources, Reply(Callers.Admin, "!ess admin importconfig " + verb));
        Assert.Empty(log.Entries);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("apply")]
    public void Check_and_apply_without_a_path_refuse_to_guess_between_several_legacy_files(string verb)
    {
        sources.Add("C:/UserData/Essentials.cfg");
        sources.Add("D:/Backup/Essentials.cfg");

        Assert.Equal(
            "Several legacy configs exist; pass the one to import:\nC:/UserData/Essentials.cfg\nD:/Backup/Essentials.cfg",
            Reply(Callers.Admin, "!ess admin importconfig " + verb)
        );
    }

    [Theory]
    [InlineData("check")]
    [InlineData("apply")]
    public void Check_and_apply_of_a_path_that_does_not_exist_say_so(string verb)
    {
        string missing = Path.Combine(Path.GetTempPath(), "essentials-missing-" + Guid.NewGuid().ToString("N") + ".cfg")
            .Replace('\\', '/');

        Assert.Equal(
            "File not found: " + missing,
            Reply(Callers.Admin, "!ess admin importconfig " + verb + " " + Quoted(missing))
        );
        Assert.Equal(0, sourceLookups);
    }

    [Fact]
    public void Check_of_a_path_reports_what_would_be_imported_and_changes_nothing()
    {
        string file = TempFile(MainConfig);

        string? text = Reply(Callers.Admin, "!ess admin importconfig check " + Quoted(file));

        AssertCleanReport(file, text);
        Assert.Equal(0, sourceLookups);
        Assert.True(File.Exists(file));
        Assert.Equal(MainConfig, File.ReadAllText(file));
    }

    [Fact]
    public void Check_without_a_path_uses_the_single_legacy_file()
    {
        string file = TempFile(MainConfig);
        sources.Add(file);

        string? text = Reply(Callers.Admin, "!ess admin importconfig check");

        AssertCleanReport(file, text);
        Assert.Equal(1, sourceLookups);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Check_of_a_config_of_another_plugin_says_it_is_not_an_essentials_config()
    {
        string file = TempFile("<EssentialsConfig><Motd>Hello</Motd></EssentialsConfig>");

        string? text = Reply(Callers.Admin, "!ess admin importconfig check " + Quoted(file));

        Assert.NotNull(text);
        Assert.Contains("Errors: 1", text, StringComparison.Ordinal);
        Assert.Contains("not an Essentials config", text, StringComparison.Ordinal);
        Assert.Contains("EssentialsConfig", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_of_a_file_that_is_not_xml_reports_the_error_and_logs_a_warning()
    {
        string file = TempFile("this is not xml");

        string? text = Reply(Callers.Admin, "!ess admin importconfig check " + Quoted(file));

        string newLine = Environment.NewLine;
        Assert.NotNull(text);
        Assert.StartsWith(
            "Import report for " + file + newLine + "Imported: 0" + newLine + "Errors: 1" + newLine + "  ! Could not read the XML: ",
            text,
            StringComparison.Ordinal
        );
        CapturingLogger.Entry warning = Assert.Single(
            log.Entries,
            entry => entry.Level == CapturingLogger.WarningLevel
        );
        Assert.Equal("Could not read the legacy config XML {0}", warning.Message);
        Assert.Equal(new object[] { file }, warning.Data);
        Assert.NotNull(warning.Exception);
    }

    [Fact]
    public void Check_of_a_file_with_no_root_element_reports_the_error()
    {
        string file = TempFile("<?xml version=\"1.0\"?>");

        string? text = Reply(Callers.Admin, "!ess admin importconfig check " + Quoted(file));

        Assert.NotNull(text);
        Assert.Contains("Errors: 1", text, StringComparison.Ordinal);
    }

    // importconfig apply

    [Fact]
    public void Apply_of_a_file_that_cannot_be_read_keeps_the_file_and_reports_the_failure()
    {
        string file = TempFile("this is not xml");

        string? text = Reply(Callers.Admin, "!ess admin importconfig apply " + Quoted(file));

        string newLine = Environment.NewLine;
        Assert.NotNull(text);
        Assert.StartsWith(
            "Import failed; the legacy file was kept.\nImport report for "
                + file
                + newLine
                + "Imported: 0"
                + newLine
                + "Errors: 1"
                + newLine
                + "  ! Could not read the XML: ",
            text,
            StringComparison.Ordinal
        );
        Assert.True(File.Exists(file));
        Assert.Equal("this is not xml", File.ReadAllText(file));
    }

    [Fact]
    public void Apply_sends_its_log_lines_to_the_plugin_log()
    {
        string file = TempFile("this is not xml");

        Reply(Callers.Admin, "!ess admin importconfig apply " + Quoted(file));

        Assert.Contains(
            log.Entries,
            entry => entry.Level == CapturingLogger.WarningLevel && SharedText.ContainsOrdinal(entry.Message, "legacy config XML")
        );
    }

    // configcheck

    [Fact]
    public void Configcheck_without_a_loaded_configuration_says_so()
    {
        harness.Config = null;

        Assert.Equal(new string?[] { NotLoaded }, Lines(Callers.Admin, "!ess admin configcheck"));
    }

    [Fact]
    public void Configcheck_of_a_default_configuration_finds_no_problem()
    {
        harness.Config = new PluginConfig();

        Assert.Equal(
            new string?[] { "No configuration problems found." },
            Lines(Callers.Admin, "!ess admin configcheck")
        );
    }

    [Fact]
    public void Configcheck_lists_every_problem_in_the_order_of_the_checks()
    {
        harness.Config = new PluginConfig
        {
            HomeCooldownSeconds = -1,
            MaxHomesPerPlayer = -1,
            DiscordLogHandlers =
            [
                new DiscordLogHandlerConfig { Name = "Errors", ChannelId = "", Enabled = true },
            ],
        };

        Assert.Equal(
            new string?[]
            {
                "Discord handler 'Errors': a channel ID is required.",
                "Homes: the cooldown cannot be negative.",
                "Homes: the home limit cannot be negative.",
            },
            Lines(Callers.Admin, "!ess admin configcheck")
        );
    }

    [Fact]
    public void Configcheck_works_for_an_Owner_and_for_the_console()
    {
        harness.Config = new PluginConfig();

        Assert.Equal("No configuration problems found.", Reply(Callers.Owner, "!ess admin configcheck"));
        Assert.Equal("No configuration problems found.", Reply(Callers.Console, "!ess admin configcheck"));
    }

    [Fact]
    public void No_command_of_the_class_raises_an_error_in_the_host()
    {
        string file = TempFile(MainConfig);
        harness.Config = new PluginConfig();

        Reply(Callers.Admin, "!ess admin importconfig");
        Reply(Callers.Admin, "!ess admin importconfig check " + Quoted(file));
        Reply(Callers.Admin, "!ess admin importconfig apply " + Quoted(file + ".missing"));
        Lines(Callers.Admin, "!ess admin configcheck");

        Assert.Empty(harness.Failures);
    }
}
