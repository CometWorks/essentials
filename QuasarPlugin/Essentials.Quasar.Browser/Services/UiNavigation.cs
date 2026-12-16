#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using EssentialsQuasar.Ui;

namespace EssentialsQuasar.Browser;

/// <summary>A place on the page: a top tab, its sub tab, and (for Settings) the group of the rail.</summary>
public sealed record UiDestination(string Tab, string Sub, string ConfigGroup, string Label, string Icon);

/// <summary>One group of the Settings rail: a heading and the schema tabs under it.</summary>
public sealed record RailGroup(string Name, List<TabDto> Tabs);

/// <summary>A shortcut on the Overview tab.</summary>
public sealed record QuickTask(string Title, string Hint, string Icon, string Tab, string Sub, string ConfigGroup);

/// <summary>
/// One result of the search box at the top of the page. <see cref="OptionName"/> is set for a setting,
/// <see cref="ConfigGroup"/> for anything in Settings, and <see cref="Tab"/>/<see cref="Sub"/> for a tool.
/// </summary>
public sealed record SearchHit(
    string Title,
    string Path,
    string Icon,
    string Tab,
    string Sub,
    string ConfigGroup,
    string OptionName,
    int Score
);

/// <summary>
/// The layout of the Essentials page: its tabs, sub tabs, the groups of the Settings rail, and the
/// search that finds a setting or tool by name. Plain data, so it is tested without a browser.
/// </summary>
public static class UiNavigation
{
    public const string ProfilesGroup = "profiles";
    public const string OtherGroup = "Other";
    public const int SearchLimit = 12;

    public const string AutoCommandsTab = "Auto Commands";
    public const string InfoCommandsTab = "Info Commands";
    public const string PresetsTab = "Presets";

    // The lists an admin edits most have a tab of their own, as in Sens Essentials; the rest of the
    // settings share the Settings tab.
    public static readonly (string Name, string Icon)[] Tabs =
    [
        ("Overview", "activity"),
        (AutoCommandsTab, "play"),
        (InfoCommandsTab, "spark"),
        (PresetsTab, "server"),
        ("Settings", "sliders"),
        ("Homes", "home"),
        ("Discord", "list"),
        ("Tools", "terminal"),
        ("Help", "info"),
    ];

    private static readonly Dictionary<string, (string Name, string Icon)[]> SubTabs = new(StringComparer.Ordinal)
    {
        [AutoCommandsTab] = [("Commands", "play"), ("Countdowns", "clock"), ("Sim speed", "activity"), ("Live status", "refresh")],
        [PresetsTab] = [("Cleanup", "trash"), ("Blocks", "server")],
        ["Homes"] = [("Players", "home"), ("Backup", "backup"), ("Sync", "database")],
        ["Discord"] = [("Handlers", "upload"), ("Log buffer", "list")],
        ["Tools"] = [("Console", "terminal"), ("Legacy import", "upload")],
    };

    /// <summary>A config section shown as a view of its own: the tab and sub tab, its title and its hint.</summary>
    public sealed record SectionView(string SectionId, string Tab, string Sub, string Title, string Hint);

    public static readonly IReadOnlyList<SectionView> SectionViews =
    [
        new("autocmd-list", AutoCommandsTab, "Commands", "Auto commands", "Timed, scheduled and triggered command sequences. Pick one on the left to edit it."),
        new("autocmd-lifecycle", AutoCommandsTab, "Countdowns", "Restart and stop countdowns", "The steps that run before a restart or a shutdown."),
        new("info-list", InfoCommandsTab, "", "Info commands", "Commands that answer players with a message, dialog or link."),
        new("presets-cleanup", PresetsTab, "Cleanup", "Cleanup presets", "Named filters for !ess admin cleanup."),
        new("presets-blocks", PresetsTab, "Blocks", "Block presets", "Named block lists for the block on/off commands."),
    ];

    /// <summary>The section a tab and sub tab show, or null when the view is not a config section.</summary>
    public static SectionView? ViewOf(string tab, string sub) =>
        SectionViews.FirstOrDefault(view => view.Tab == tab && view.Sub == sub);

    /// <summary>The view a config section has a tab of its own in, or null when it lives in Settings.</summary>
    public static SectionView? ViewOfSection(string sectionId) =>
        SectionViews.FirstOrDefault(view => string.Equals(view.SectionId, sectionId, StringComparison.OrdinalIgnoreCase));

    // The rail heading of each schema tab of PluginConfig. A schema tab missing here goes to Other,
    // so a tab added to the config later still shows. A schema tab whose every section has a tab of
    // its own (auto commands, presets, info commands) is left out of the rail.
    private static readonly (string Group, string[] Ids)[] RailLayout =
    [
        ("Server", ["general", "motd", "cleanup", "pcu", "shipfixer", "admin"]),
        ("Players", ["homes", "permissions"]),
        ("Integrations", ["discord", "migration"]),
    ];

    private static readonly Dictionary<string, string> Hints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["general"] = "Core switches, combat regions, grid tools, voxel protection and the economy.",
        ["motd"] = "What players see when they join.",
        ["cleanup"] = "Backpack limits and the notices owners get for grids that cleanup would remove.",
        ["pcu"] = "Limits checked when PCU or ownership moves between players.",
        ["shipfixer"] = "How !fixship and the admin fix behave: cooldowns, transfers and respawn.",
        ["admin"] = "Admin helpers such as the suit refill.",
        ["homes"] = "Saved home locations: limits, cooldown and the combat block.",
        ["permissions"] = "Who may run which command, by player, game role or Discord role.",
        ["discord"] = "Which log entries go to which Discord channel.",
        ["migration"] = "How a legacy config is imported.",
    };

    private static readonly Dictionary<string, UiDestination> Shortcuts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["discord"] = new UiDestination("Discord", "Handlers", "", "Test handlers", "upload"),
        ["migration"] = new UiDestination("Tools", "Legacy import", "", "Import a config", "upload"),
        ["homes"] = new UiDestination("Homes", "Players", "", "Player homes", "home"),
    };

    public static readonly IReadOnlyList<QuickTask> QuickTasks =
    [
        new("Edit auto commands", "Schedules, triggers and votes", "play", AutoCommandsTab, "Commands", ""),
        new("Sim speed events", "React when the server slows down", "activity", AutoCommandsTab, "Sim speed", ""),
        new("Info commands", "Rules, links and other answers", "spark", InfoCommandsTab, "", ""),
        new("Cleanup presets", "Named filters for cleanup", "trash", PresetsTab, "Cleanup", ""),
        new("Look up a player's homes", "See, copy or delete homes", "home", "Homes", "Players", ""),
        new("Back up homes", "One file with every player's homes", "backup", "Homes", "Backup", ""),
        new("Run a server command", "The console, with the command list", "terminal", "Tools", "Console", ""),
        new("Config profiles", "Save, load or auto-apply settings", "database", "Settings", "", ProfilesGroup),
    ];

    private sealed record Feature(string Title, string Keywords, string Icon, string Tab, string Sub, string ConfigGroup);

    // Tools and views that are not settings, so the search finds them too.
    private static readonly Feature[] Features =
    [
        new("Overview", "status health version world session config file", "activity", "Overview", "", ""),
        new("Validate saved config", "check problems errors verify", "shield", "Overview", "", ""),
        new("Config profiles", "profile save load delete rename duplicate copy assign auto apply cluster", "database", "Settings", "", ProfilesGroup),
        new("Live auto command status", "automation running runs next last blocked snapshot problem", "refresh", AutoCommandsTab, "Live status", ""),
        new("Sim speed events", "simspeed sim speed lag threshold slow performance", "activity", AutoCommandsTab, "Sim speed", ""),
        new("Player homes", "home homes player delete copy position teleport", "home", "Homes", "Players", ""),
        new("Back up and restore homes", "backup restore homes file", "backup", "Homes", "Backup", ""),
        new("Home sync", "central sync conflicts limit cluster delete markers", "database", "Homes", "Sync", ""),
        new("Discord test message", "discord handler channel test send webhook", "upload", "Discord", "Handlers", ""),
        new("Discord log buffer", "drain post logs pending entries discord", "list", "Discord", "Log buffer", ""),
        new("Server console", "command run console terminal chat registered commands permissions", "terminal", "Tools", "Console", ""),
        new("Import a legacy config", "migration migrate legacy old import essentials archive upload drop file cfg", "upload", "Tools", "Legacy import", ""),
        new("Help", "instructions documentation how guide", "info", "Help", "", ""),
    ];

    public static IReadOnlyList<(string Name, string Icon)> SubTabsOf(string tab) =>
        SubTabs.TryGetValue(tab, out (string Name, string Icon)[]? subs) ? subs : [];

    /// <summary>The sub tab a tab opens on: the one asked for when it exists, otherwise the first.</summary>
    public static string ResolveSubTab(string tab, string? wanted)
    {
        IReadOnlyList<(string Name, string Icon)> subs = SubTabsOf(tab);
        if (subs.Count == 0)
            return "";
        foreach ((string name, _) in subs)
        {
            if (string.Equals(name, wanted, StringComparison.Ordinal))
                return name;
        }
        return subs[0].Name;
    }

    public static string GroupHint(string schemaTabId) =>
        Hints.TryGetValue(schemaTabId, out string? hint) ? hint : "Changes take effect when you apply them.";

    public static UiDestination? GroupShortcut(string schemaTabId) =>
        Shortcuts.TryGetValue(schemaTabId, out UiDestination? shortcut) ? shortcut : null;

    public static string RailGroupOf(string schemaTabId)
    {
        foreach ((string group, string[] ids) in RailLayout)
        {
            if (ids.Contains(schemaTabId, StringComparer.OrdinalIgnoreCase))
                return group;
        }
        return OtherGroup;
    }

    /// <summary>The schema tabs that have at least one option, grouped under the rail headings.</summary>
    public static List<RailGroup> RailGroups(ConfigSchemaDto schema)
    {
        List<TabDto> withOptions = schema
            .Tabs.Where(tab => SectionsWithOptions(schema, tab.Id).Any(section => ViewOfSection(section.Id) is null))
            .ToList();
        List<RailGroup> groups = [];
        foreach (string name in RailLayout.Select(entry => entry.Group).Append(OtherGroup))
        {
            List<TabDto> tabs = withOptions.Where(tab => RailGroupOf(tab.Id) == name).ToList();
            if (tabs.Count > 0)
                groups.Add(new RailGroup(name, tabs));
        }
        return groups;
    }

    public static List<SectionDto> SectionsWithOptions(ConfigSchemaDto schema, string schemaTabId) =>
        schema
            .Sections.Where(section => string.Equals(section.Tab, schemaTabId, StringComparison.OrdinalIgnoreCase))
            .Where(section => schema.OptionsFor(section.Id).Any())
            .ToList();

    /// <summary>
    /// Settings, list fields, settings pages and tools whose text holds every word of the query, best first.
    /// </summary>
    public static List<SearchHit> Search(ConfigSchemaDto? schema, string query, int limit = SearchLimit)
    {
        string[] words = query
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => word.ToLowerInvariant())
            .ToArray();
        if (words.Length == 0)
            return [];

        string phrase = string.Join(' ', words);
        List<SearchHit> hits = [];

        foreach (Feature feature in Features)
        {
            if (!AllWords(words, feature.Title, feature.Keywords))
                continue;
            hits.Add(
                new SearchHit(
                    feature.Title,
                    PathOf(feature.Tab, feature.Sub),
                    feature.Icon,
                    feature.Tab,
                    feature.Sub,
                    feature.ConfigGroup,
                    "",
                    TitleScore(phrase, feature.Title, 70, 40)
                )
            );
        }

        if (schema is not null)
            AddSchemaHits(schema, words, phrase, hits);

        return hits
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.Title, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, limit))
            .ToList();
    }

    private static void AddSchemaHits(ConfigSchemaDto schema, string[] words, string phrase, List<SearchHit> hits)
    {
        foreach (TabDto tab in schema.Tabs)
        {
            List<SectionDto> sections = SectionsWithOptions(schema, tab.Id);
            if (sections.Count == 0)
                continue;

            string group = RailGroupOf(tab.Id);
            string tabPath = $"Settings › {group} › {tab.Label}";
            bool inRail = sections.Any(section => ViewOfSection(section.Id) is null);
            if (AllWords(words, tab.Label, tab.Id, GroupHint(tab.Id)))
            {
                SectionView? first = inRail ? null : ViewOfSection(sections[0].Id);
                hits.Add(
                    first is null
                        ? new SearchHit(tab.Label, $"Settings › {group}", "sliders", "Settings", "", tab.Id, "", TitleScore(phrase, tab.Label, 75, 30))
                        : new SearchHit(tab.Label, first.Tab, "sliders", first.Tab, first.Sub, "", "", TitleScore(phrase, tab.Label, 75, 30))
                );
            }

            foreach (SectionDto section in sections)
            {
                SectionView? view = ViewOfSection(section.Id);
                string sectionPath = view is not null ? PathOf(view.Tab, view.Sub)
                    : string.Equals(section.Label, tab.Label, StringComparison.OrdinalIgnoreCase) ? tabPath
                    : $"{tabPath} › {section.Label}";
                string hitTab = view?.Tab ?? "Settings";
                string hitSub = view?.Sub ?? "";
                string hitGroup = view is null ? tab.Id : "";
                if (view is not null && AllWords(words, view.Title, section.Label, view.Hint))
                    hits.Add(new SearchHit(view.Title, sectionPath, "list", hitTab, hitSub, "", "", TitleScore(phrase, view.Title, 80, 30)));

                foreach (OptionDto option in schema.OptionsFor(section.Id))
                {
                    string label = string.IsNullOrWhiteSpace(option.Label) ? option.Name : option.Label;
                    if (AllWords(words, label, option.Name, option.Description, section.Label, tab.Label))
                    {
                        int score = TitleScore(phrase, label, 90, 0);
                        if (score == 0)
                            score = Contains(option.Name, phrase) ? 50 : Contains(option.Description, phrase) ? 25 : 15;
                        hits.Add(new SearchHit(label, sectionPath, "sliders", hitTab, hitSub, hitGroup, option.Name, score));
                    }

                    foreach (OptionFieldDto field in option.ItemFields)
                    {
                        string fieldLabel = string.IsNullOrWhiteSpace(field.Label) ? field.Name : field.Label;
                        if (!AllWords(words, fieldLabel, field.Name, field.Description))
                            continue;
                        hits.Add(
                            new SearchHit(
                                fieldLabel,
                                view is not null ? sectionPath : $"{sectionPath} › {label}",
                                "list",
                                hitTab,
                                hitSub,
                                hitGroup,
                                option.Name,
                                Math.Max(10, TitleScore(phrase, fieldLabel, 45, 0))
                            )
                        );
                    }
                }
            }
        }

        // A list field such as Enabled exists in many lists; keep one hit per field and list.
        List<SearchHit> unique = hits
            .GroupBy(hit => (hit.Title, hit.Path, hit.OptionName))
            .Select(group => group.First())
            .ToList();
        hits.Clear();
        hits.AddRange(unique);
    }

    private static string PathOf(string tab, string sub) => sub.Length == 0 ? tab : $"{tab} › {sub}";

    // An exact title scores top, a title that starts with the phrase next, then a title that holds it;
    // a match found only in other text gets the fallback.
    private static int TitleScore(string phrase, string title, int top, int fallback)
    {
        string lower = title.ToLowerInvariant();
        if (lower == phrase)
            return top + 30;
        if (lower.StartsWith(phrase, StringComparison.Ordinal))
            return top + 15;
        if (lower.Contains(phrase, StringComparison.Ordinal))
            return top;
        return fallback;
    }

    private static bool AllWords(string[] words, params string?[] texts)
    {
        string haystack = string.Join(' ', texts.Where(text => !string.IsNullOrWhiteSpace(text))).ToLowerInvariant();
        return words.All(word => haystack.Contains(word, StringComparison.Ordinal));
    }

    private static bool Contains(string? text, string phrase) =>
        !string.IsNullOrWhiteSpace(text) && text.Contains(phrase, StringComparison.OrdinalIgnoreCase);
}
