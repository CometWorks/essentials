using System.Collections.Generic;
using System.Linq;
using EssentialsQuasar.Browser;
using EssentialsQuasar.Ui;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The layout of the Essentials page: the lists an admin edits most (auto commands, info commands,
/// presets) have tabs of their own, as in Sens Essentials, and leave the Settings rail; the search
/// opens them there.
/// </summary>
public sealed class UiNavigationTests
{
    private static ConfigSchemaDto Schema() =>
        new()
        {
            Tabs =
            [
                new TabDto { Id = "general", Label = "General" },
                new TabDto { Id = "autocmd", Label = "Auto Commands" },
                new TabDto { Id = "presets", Label = "Presets" },
                new TabDto { Id = "info", Label = "Info Commands" },
                new TabDto { Id = "homes", Label = "Homes" },
            ],
            Sections =
            [
                new SectionDto { Id = "core", Tab = "general", Label = "Core" },
                new SectionDto { Id = "autocmd-list", Tab = "autocmd", Label = "Auto Commands" },
                new SectionDto { Id = "autocmd-lifecycle", Tab = "autocmd", Label = "Restart / Shutdown Sequences" },
                new SectionDto { Id = "presets-blocks", Tab = "presets", Label = "Block Presets" },
                new SectionDto { Id = "presets-cleanup", Tab = "presets", Label = "Cleanup Presets" },
                new SectionDto { Id = "info-list", Tab = "info", Label = "Info Commands" },
                new SectionDto { Id = "homes-core", Tab = "homes", Label = "Homes" },
            ],
            Options =
            [
                new OptionDto { Name = "Enabled", Label = "Enabled", Section = "core", Kind = "bool" },
                new OptionDto
                {
                    Name = "AutoCommands",
                    Label = "Auto Commands",
                    Section = "autocmd-list",
                    Kind = "list",
                    ItemFields = [new OptionFieldDto { Name = "Trigger", Label = "Trigger", Kind = "enum" }],
                },
                new OptionDto { Name = "OnRestartSequence", Label = "On Restart Sequence", Section = "autocmd-lifecycle" },
                new OptionDto { Name = "BlockPresets", Label = "Block Presets", Section = "presets-blocks", Kind = "list" },
                new OptionDto { Name = "CleanupPresets", Label = "Cleanup Presets", Section = "presets-cleanup", Kind = "list" },
                new OptionDto { Name = "InfoCommands", Label = "Info Commands", Section = "info-list", Kind = "list" },
                new OptionDto { Name = "MaxHomesPerPlayer", Label = "Max Homes Per Player", Section = "homes-core", Kind = "int" },
            ],
        };

    [Fact]
    public void TheListsHaveTabsOfTheirOwnBeforeSettings()
    {
        List<string> names = UiNavigation.Tabs.Select(tab => tab.Name).ToList();

        Assert.Equal(
            ["Overview", "Auto Commands", "Info Commands", "Presets", "Settings", "Homes", "Discord", "Tools", "Help"],
            names
        );
        Assert.Equal(
            ["Commands", "Countdowns", "Sim speed", "Live status"],
            UiNavigation.SubTabsOf(UiNavigation.AutoCommandsTab).Select(sub => sub.Name)
        );
        Assert.Equal(["Cleanup", "Blocks"], UiNavigation.SubTabsOf(UiNavigation.PresetsTab).Select(sub => sub.Name));
        Assert.Empty(UiNavigation.SubTabsOf(UiNavigation.InfoCommandsTab));
    }

    [Theory]
    [InlineData("Auto Commands", "Commands", "autocmd-list")]
    [InlineData("Auto Commands", "Countdowns", "autocmd-lifecycle")]
    [InlineData("Info Commands", "", "info-list")]
    [InlineData("Presets", "Cleanup", "presets-cleanup")]
    [InlineData("Presets", "Blocks", "presets-blocks")]
    public void EachListViewShowsOneSection(string tab, string sub, string section)
    {
        UiNavigation.SectionView? view = UiNavigation.ViewOf(tab, sub);

        Assert.NotNull(view);
        Assert.Equal(section, view.SectionId);
        Assert.Same(view, UiNavigation.ViewOfSection(section));
    }

    [Theory]
    [InlineData("Auto Commands", "Sim speed")]
    [InlineData("Auto Commands", "Live status")]
    [InlineData("Settings", "")]
    [InlineData("Homes", "Players")]
    public void ViewsThatAreNotASectionHaveNone(string tab, string sub)
    {
        Assert.Null(UiNavigation.ViewOf(tab, sub));
    }

    [Fact]
    public void TheSettingsRailLeavesOutTheTabsThatMovedOut()
    {
        List<RailGroup> groups = UiNavigation.RailGroups(Schema());
        List<string> ids = groups.SelectMany(group => group.Tabs).Select(tab => tab.Id).ToList();

        Assert.Equal(["general", "homes"], ids);
        Assert.DoesNotContain(groups, group => group.Name == UiNavigation.OtherGroup);
    }

    [Fact]
    public void ASettingOfAListViewOpensThatView()
    {
        SearchHit hit = UiNavigation.Search(Schema(), "restart sequence").First(candidate => candidate.OptionName == "OnRestartSequence");

        Assert.Equal(UiNavigation.AutoCommandsTab, hit.Tab);
        Assert.Equal("Countdowns", hit.Sub);
        Assert.Equal("", hit.ConfigGroup);
        Assert.Equal("Auto Commands › Countdowns", hit.Path);
    }

    [Fact]
    public void AFieldOfAListOpensItsView()
    {
        SearchHit hit = UiNavigation.Search(Schema(), "trigger").First(candidate => candidate.Title == "Trigger");

        Assert.Equal(UiNavigation.AutoCommandsTab, hit.Tab);
        Assert.Equal("Commands", hit.Sub);
        Assert.Equal("AutoCommands", hit.OptionName);
    }

    [Fact]
    public void AListViewIsFoundByItsTitle()
    {
        SearchHit hit = UiNavigation.Search(Schema(), "cleanup presets")[0];

        Assert.Equal(UiNavigation.PresetsTab, hit.Tab);
        Assert.Equal("Cleanup", hit.Sub);
    }

    [Fact]
    public void ASettingThatStayedInSettingsStillOpensSettings()
    {
        SearchHit hit = UiNavigation.Search(Schema(), "max homes").First(candidate => candidate.OptionName == "MaxHomesPerPlayer");

        Assert.Equal("Settings", hit.Tab);
        Assert.Equal("homes", hit.ConfigGroup);
        Assert.StartsWith("Settings › Players › Homes", hit.Path);
    }

    [Fact]
    public void TheQuickTasksOpenTheNewTabs()
    {
        QuickTask autoCommands = UiNavigation.QuickTasks.Single(task => task.Title == "Edit auto commands");

        Assert.Equal(UiNavigation.AutoCommandsTab, autoCommands.Tab);
        Assert.Equal("Commands", autoCommands.Sub);
        Assert.Equal("", autoCommands.ConfigGroup);
        Assert.All(
            UiNavigation.QuickTasks.Where(task => task.ConfigGroup.Length == 0),
            task => Assert.Contains(UiNavigation.Tabs, tab => tab.Name == task.Tab)
        );
    }
}
