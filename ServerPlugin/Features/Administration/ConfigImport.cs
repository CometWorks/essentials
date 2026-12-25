using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using PluginSdk.Commands;
using ServerPlugin.Features.Automation;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Logging;
using Shared.Tools;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Imports the config of the main branch of Essentials (UserData\Essentials.cfg, a serialized
/// <see cref="PluginConfig"/>) into the current model. Any other file is refused with an error.
/// </summary>
public static class ConfigImporter
{
    public sealed class ImportReport
    {
        public string Source { get; set; } = "";
        public List<string> Imported { get; } = new List<string>();
        public List<string> Skipped { get; } = new List<string>();

        /// <summary>Imported, but worth a look: the result may not be what the old config did.</summary>
        public List<string> Warnings { get; } = new List<string>();

        public List<string> Errors { get; } = new List<string>();

        public bool HasErrors => Errors.Count > 0;

        public string ToText()
        {
            StringBuilder text = new StringBuilder();
            text.Append("Import report for ").AppendLine(Source);
            text.Append("Imported: ").AppendLine(Count(Imported));

            foreach (string line in Imported)
                text.Append("  + ").AppendLine(line);

            if (Skipped.Count > 0)
            {
                text.Append("Skipped: ").AppendLine(Count(Skipped));
                foreach (string line in Skipped)
                    text.Append("  - ").AppendLine(line);
            }

            if (Warnings.Count > 0)
            {
                text.Append("Warnings: ").AppendLine(Count(Warnings));
                foreach (string line in Warnings)
                    text.Append("  * ").AppendLine(line);
            }

            if (Errors.Count > 0)
            {
                text.Append("Errors: ").AppendLine(Count(Errors));
                foreach (string line in Errors)
                    text.Append("  ! ").AppendLine(line);
            }

            return text.ToString();
        }

        private static string Count(List<string> lines) =>
            lines.Count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The root element of a config saved by the main branch of Essentials.</summary>
    private const string MainBranchRoot = "PluginConfig";

    /// <summary>The legacy config on this server: the main-branch Essentials.cfg, when it exists.</summary>
    public static List<string> FindLegacySources()
    {
        List<string> found = new List<string>();
        if (File.Exists(PluginPaths.LegacyQmEssentials))
            found.Add(PluginPaths.LegacyQmEssentials);
        return found;
    }

    /// <summary>
    /// First-run import. Runs only when the new config does not exist yet and the main-branch
    /// Essentials.cfg is there. A file that cannot be imported is kept and logged.
    /// </summary>
    public static bool TryAutoImport(IPluginLogger log)
    {
        if (PersistentConfig.ChangeRefusal != null || File.Exists(PluginPaths.ConfigFile))
            return false;

        bool imported = false;
        foreach (string source in FindLegacySources())
        {
            log.Info("Found legacy config {0}.", source);
            ImportReport report = Apply(source, log, archive: true);
            if (report.HasErrors)
            {
                log.Warning(
                    "Legacy config {0} was not imported because of errors. The file was kept. {1}",
                    source,
                    report.ToText()
                );
                continue;
            }

            log.Info("Imported legacy config {0}. {1}", source, report.ToText());
            imported = true;
        }

        return imported;
    }

    /// <summary>The largest legacy config that is read, from disk or from an upload.</summary>
    public const int MaximumSourceBytes = 4 * 1024 * 1024;

    /// <summary>Dry run: report what would be imported, without changing anything.</summary>
    public static ImportReport Check(string path, IPluginLogger log)
    {
        ImportReport report = Read(path, log, out XDocument document);
        return document == null ? report : Convert(document, new PluginConfig(), report, log);
    }

    /// <summary>
    /// Dry run of a config held in memory, such as one uploaded from the admin's computer on the
    /// Quasar page. <paramref name="name"/> only names it in the report.
    /// </summary>
    public static ImportReport Check(string name, byte[] content, IPluginLogger log)
    {
        ImportReport report = Read(name, content, log, out XDocument document);
        return document == null ? report : Convert(document, new PluginConfig(), report, log);
    }

    /// <summary>Converts a legacy file into the given config without saving; tests use it.</summary>
    internal static ImportReport ImportInto(string path, PluginConfig target, IPluginLogger log)
    {
        ImportReport report = Read(path, log, out XDocument document);
        return document == null ? report : Convert(document, target, report, log);
    }

    /// <summary>
    /// Imports the file, saves the result to the new config path, reloads it to verify,
    /// then archives or deletes the legacy file.
    /// </summary>
    public static ImportReport Apply(string path, IPluginLogger log, bool archive)
    {
        ImportReport report = Read(path, log, out XDocument document);
        return document == null ? report : Apply(document, report, log, archive ? path : null);
    }

    /// <summary>
    /// Imports a config held in memory, such as one uploaded from the admin's computer. The
    /// upload itself is never written to disk; only the new config and its report are saved.
    /// </summary>
    public static ImportReport Apply(string name, byte[] content, IPluginLogger log)
    {
        ImportReport report = Read(name, content, log, out XDocument document);
        return document == null ? report : Apply(document, report, log, archivePath: null);
    }

    private static ImportReport Apply(
        XDocument document,
        ImportReport report,
        IPluginLogger log,
        string archivePath
    )
    {
        if (PersistentConfig.ChangeRefusal is string refusal)
        {
            report.Errors.Add(refusal);
            return report;
        }

        PluginConfig target = new PluginConfig();
        Convert(document, target, report, log);

        if (report.HasErrors)
            return report;

        try
        {
            SaveConfig(target);
            PluginConfig reloaded = LoadConfig();
            if (reloaded == null)
                throw new InvalidOperationException("The saved config could not be read back.");

            // The running plugin holds its own copy and would overwrite the
            // imported file at its next save, so apply the imported values now.
            if (Plugin.Instance?.PluginConfig is PluginConfig live)
            {
                CopyProperties(reloaded, live);
                Plugin.Instance.SaveConfigNow();
            }
        }
        catch (Exception e)
        {
            report.Errors.Add($"Saving or verifying the imported config failed: {e.Message}");
            log.Error(e, "Failed to save or verify the imported config");
        }

        // The import is already live at this point. A file that cannot be archived is
        // kept and reported as a warning, not as a failed import: the admin would
        // otherwise retry an import that already happened.
        if (!report.HasErrors && archivePath != null)
        {
            try
            {
                Archive(archivePath, log);
            }
            catch (Exception e)
            {
                report.Warnings.Add(
                    "The imported values are live, but the legacy file could not be archived: "
                        + $"{e.Message}. It was kept at {archivePath}."
                );
                log.Warning(e, "Could not archive the imported legacy config {0}", archivePath);
            }
        }

        try
        {
            WriteTextAtomically(PluginPaths.ImportReportFile, report.ToText());
        }
        catch (Exception e)
        {
            report.Warnings.Add($"The import report could not be saved: {e.Message}");
            log.Warning(e, "Could not save the import report");
        }

        return report;
    }

    /// <summary>Whether the file's Unix mode grants read access to anyone.</summary>
    private static bool HasReadPermissionBit(string path, IPluginLogger log)
    {
        // Resolved by reflection so the net48 compile does not need the net6+ UnixFileMode
        // type. The method is present at runtime on the Linux net10 server.
        MethodInfo method = typeof(File).GetMethod(
            "GetUnixFileMode",
            new[] { typeof(string) }
        );
        if (method == null)
            return true;

        try
        {
            object mode = method.Invoke(null, new object[] { path });
            int value = System.Convert.ToInt32(mode, CultureInfo.InvariantCulture);
            return (value & 0x124) != 0; // 0444: user, group and other read
        }
        catch (Exception e)
        {
            // Windows and unusual filesystems: the open/read below reports the real error.
            log.Debug(e, "Could not read the Unix mode of the legacy config {0}", path);
            return true;
        }
    }

    /// <summary>Reads a legacy file on this server; <paramref name="document"/> is null on an error.</summary>
    private static ImportReport Read(string path, IPluginLogger log, out XDocument document)
    {
        document = null;
        if (!File.Exists(path))
        {
            ImportReport missing = new ImportReport { Source = path };
            missing.Errors.Add(
                $"File not found on the game server: {path}. The path is read on the server; "
                    + "to import a file from your own computer, drop or pick it on the Legacy import page."
            );
            return missing;
        }

        byte[] content;
        if (!HasReadPermissionBit(path, log))
        {
            log.Warning("The legacy config {0} has no read permission bits", path);
            ImportReport denied = new ImportReport { Source = path };
            denied.Errors.Add(
                "The server cannot read this file because its permission bits grant no read access. "
                    + "Check that the account running the server has read permission on the file and its folder."
            );
            return denied;
        }
        try
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                // Opening the file is the permission check; the length check follows before reading,
                // so a huge file is refused without allocating it.
                if (stream.Length > MaximumSourceBytes)
                {
                    ImportReport tooLarge = new ImportReport { Source = path };
                    tooLarge.Errors.Add(
                        Inv($"The file is larger than {MaximumSourceBytes / (1024 * 1024)} MB; it is not an Essentials config.")
                    );
                    return tooLarge;
                }

                // The length was checked above; read exactly that many bytes, so a file
                // that grows afterwards cannot allocate more than the limit.
                content = new byte[(int)stream.Length];
                int offset = 0;
                while (offset < content.Length)
                {
                    int read = stream.Read(content, offset, content.Length - offset);
                    if (read <= 0)
                        throw new IOException("The legacy config ended before its full length was read.");
                    offset += read;
                }
            }
        }
        catch (UnauthorizedAccessException e)
        {
            log.Warning(e, "No permission to read the legacy config {0}", path);
            ImportReport denied = new ImportReport { Source = path };
            denied.Errors.Add(
                "The server cannot read this file. Check that the account running the server has read permission on the file and its folder. "
                    + e.Message
            );
            return denied;
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not read the legacy config {0}", path);
            ImportReport unreadable = new ImportReport { Source = path };
            unreadable.Errors.Add($"Could not read the file: {e.Message}");
            return unreadable;
        }

        return Read(path, content, log, out document);
    }

    /// <summary>Parses a legacy config held in memory; <paramref name="document"/> is null on an error.</summary>
    private static ImportReport Read(
        string name,
        byte[] content,
        IPluginLogger log,
        out XDocument document
    )
    {
        document = null;
        ImportReport report = new ImportReport
        {
            Source = string.IsNullOrWhiteSpace(name) ? "uploaded file" : name,
        };

        if (content == null || content.Length == 0)
        {
            report.Errors.Add("The file is empty.");
            return report;
        }

        if (content.Length > MaximumSourceBytes)
        {
            report.Errors.Add(
                Inv($"The file is larger than {MaximumSourceBytes / (1024 * 1024)} MB; it is not an Essentials config.")
            );
            return report;
        }

        XDocument loaded;
        try
        {
            loaded = SafeXml.Load(content);
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not read the legacy config XML {0}", report.Source);
            report.Errors.Add($"Could not read the XML: {e.Message}");
            return report;
        }

        if (loaded.Root == null)
        {
            report.Errors.Add("The file has no root element.");
            return report;
        }

        document = loaded;
        return report;
    }

    private static ImportReport Convert(
        XDocument document,
        PluginConfig target,
        ImportReport report,
        IPluginLogger log
    )
    {
        string root = document.Root.Name.LocalName;
        if (root != MainBranchRoot)
        {
            report.Errors.Add(
                $"The file is not an Essentials config from the main branch (root element <{MainBranchRoot}>); found <{root}>."
            );
            return report;
        }

        try
        {
            XmlSerializer serializer = new XmlSerializer(typeof(PluginConfig));
            object deserialized;
            using (XmlReader reader = document.Root.CreateReader())
                deserialized = serializer.Deserialize(reader);
            if (deserialized is not PluginConfig legacy)
            {
                report.Errors.Add("The file did not contain a PluginConfig.");
                return report;
            }

            CopyProperties(legacy, target);
            report.Imported.Add("Essentials config (all properties)");
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not deserialize the Essentials config {0}", report.Source);
            report.Errors.Add($"Could not deserialize the Essentials config: {e.Message}");
        }

        return report;
    }

    private static void CopyProperties(PluginConfig source, PluginConfig target)
    {
        foreach (
            PropertyInfo property in typeof(PluginConfig).GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            )
        )
        {
            if (!property.CanRead || !property.CanWrite)
                continue;
            property.SetValue(target, property.GetValue(source));
        }
    }

    private static void SaveConfig(PluginConfig config)
    {
        string directory = Path.GetDirectoryName(PluginPaths.ConfigFile);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string temporary = PluginPaths.ConfigFile + ".tmp";
        using (FileStream stream = File.Create(temporary))
            new XmlSerializer(typeof(PluginConfig)).Serialize(stream, config);

        if (File.Exists(PluginPaths.ConfigFile))
            File.Replace(temporary, PluginPaths.ConfigFile, null);
        else
            File.Move(temporary, PluginPaths.ConfigFile);
    }

    // Written under a temporary name and renamed into place, so a crash or full disk never leaves
    // a truncated file behind.
    private static void WriteTextAtomically(string path, string text)
    {
        string directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string temporary = path + ".tmp";
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(bytes);
                writer.Flush();
            }

            stream.Flush(true);
        }

        if (File.Exists(path))
            File.Replace(temporary, path, null);
        else
            File.Move(temporary, path);
    }

    private static PluginConfig LoadConfig() =>
        SafeXml.DeserializeFile(
            new XmlSerializer(typeof(PluginConfig)),
            PluginPaths.ConfigFile
        ) as PluginConfig;

    private static void Archive(string path, IPluginLogger log)
    {
        if (Plugin.Instance?.PluginConfig?.ImportMode == Shared.Config.ConfigImportMode.Delete)
        {
            File.Delete(path);
            return;
        }

        // The fractional part keeps two imports in the same second apart.
        string folder = Path.Combine(
            PluginPaths.ImportedDir,
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture)
        );
        Directory.CreateDirectory(folder);
        File.Move(path, Path.Combine(folder, Path.GetFileName(path)));
        log.Info("Archived the imported config in {0}", folder);
    }
}

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class ConfigImportCommands : CommandModule
{
    [Command("admin importconfig check", "Show what a main-branch Essentials config would import. Defaults to UserData\\Essentials.cfg.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Check(string path = null)
    {
        if (!TryResolvePath(path, out string source, out string error))
            return error;

        ConfigImporter.ImportReport report = ConfigImporter.Check(source, EssentialsPorts.Logger);
        return report.ToText();
    }

    [Command("admin importconfig apply", "Import a main-branch Essentials config, then archive or delete it.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Apply(string path = null)
    {
        if (!TryResolvePath(path, out string source, out string error))
            return error;

        ConfigImporter.ImportReport report = ConfigImporter.Apply(source, EssentialsPorts.Logger, archive: true);
        return report.HasErrors
            ? "Import failed; the legacy file was kept.\n" + report.ToText()
            : "Import complete. The imported values are live.\n" + report.ToText();
    }

    [Command("admin importconfig", "List the legacy configs found on this server.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Sources()
    {
        IReadOnlyList<string> sources = EssentialsPorts.LegacyConfigSources();
        if (sources.Count == 0)
            return "No legacy Essentials configs were found.";

        return "Legacy configs:\n" + JoinWith('\n', sources);
    }

    [Command("admin configcheck", "Validate the current Essentials configuration and report problems.")]
    [Permission(MyPromoteLevel.Admin)]
    public IEnumerable<string> ConfigCheck()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
        {
            yield return "Configuration is not loaded.";
            yield break;
        }

        List<string> problems = ConfigValidator.Validate(config);
        if (problems.Count == 0)
        {
            yield return "No configuration problems found.";
            yield break;
        }

        foreach (string problem in problems)
            yield return problem;
    }

    private static bool TryResolvePath(string path, out string source, out string error)
    {
        source = null;
        error = null;

        if (!string.IsNullOrWhiteSpace(path))
        {
            source = path.Trim().Trim('"');
            if (!System.IO.File.Exists(source))
            {
                error = $"File not found: {source}";
                return false;
            }

            return true;
        }

        IReadOnlyList<string> sources = EssentialsPorts.LegacyConfigSources();
        if (sources.Count == 0)
        {
            error = "No legacy config was found. Pass a full path to the file.";
            return false;
        }

        if (sources.Count > 1)
        {
            error = "Several legacy configs exist; pass the one to import:\n"
                + JoinWith('\n', sources);
            return false;
        }

        source = sources[0];
        return true;
    }
}

/// <summary>Checks the parts of the configuration that can be validated without a running world.</summary>
public static class ConfigValidator
{
    public static List<string> Validate(PluginConfig config)
    {
        List<string> problems = new List<string>();
        ValidateAutoCommands(config, problems);
        ValidatePresets(config, problems);
        ValidateInfoCommands(config, problems);
        ValidatePermissions(config, problems);
        ValidateDiscord(config, problems);
        ValidateHomes(config, problems);
        ValidateShipFixer(config, problems);
        return problems;
    }

    private static void ValidateAutoCommands(PluginConfig config, List<string> problems)
    {
        List<AutoCommand> commands = config.AutoCommands ?? new List<AutoCommand>();
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (AutoCommand command in commands)
        {
            string name = command.Name?.Trim() ?? "";
            if (name.Length == 0)
            {
                problems.Add("Auto command: every command needs a name.");
                continue;
            }

            if (!names.Add(name))
                problems.Add($"Auto command '{name}': the name is used more than once.");

            if (
                !string.IsNullOrWhiteSpace(command.Id)
                && !ids.Add(command.Id)
            )
                problems.Add($"Auto command '{name}': the id is used more than once.");

            // A sim speed event is a heuristic of its own tab; its action is the
            // automation entry's steps, which may be added there at any time.
            if (
                (command.Steps == null || command.Steps.Count == 0)
                && command.Trigger != AutoTrigger.SimSpeed
            )
                problems.Add($"Auto command '{name}': it has no steps.");

            if (command.Trigger == AutoTrigger.Vote && !TriggerMath.IsRatio(command.TriggerRatio))
                problems.Add($"Auto command '{name}': the vote ratio must be a number from 0 to 1.");

            if (command.Trigger == AutoTrigger.SimSpeed && !TriggerMath.IsRatio(command.TriggerRatio))
                problems.Add($"Auto command '{name}': the sim speed ratio must be a number from 0 to 1.");

            if (
                command.Trigger == AutoTrigger.SimSpeed
                && !TriggerMath.IsRatio(command.HysteresisRatio)
            )
                problems.Add(
                    $"Auto command '{name}': the hysteresis recovery ratio must be a number from 0 to 1."
                );

            // The time rules are the runtime's own (AutoCommandRules), so a config that passes here runs.
            if (!TimeText.IsBlankOrTime(command.Interval))
                problems.Add(
                    $"Auto command '{name}': the interval '{command.Interval}' is not a time. {TimeText.Help}"
                );
            else if (AutoCommandRules.IntervalProblem(command) is { } intervalProblem)
                problems.Add($"Auto command '{name}': {intervalProblem}.");

            List<CommandStep> commandSteps = command.Steps ?? new List<CommandStep>();
            for (int stepNumber = 1; stepNumber <= commandSteps.Count; stepNumber++)
            {
                string delay = commandSteps[stepNumber - 1].Delay;
                if (!TimeText.IsBlankOrTime(delay))
                    problems.Add(
                        Inv(
                            $"Auto command '{name}': step {stepNumber} has the delay '{delay}', which is not a time. {TimeText.Help}"
                        )
                    );
            }
        }

        foreach (AutoCommand command in commands)
        {
            foreach (CommandStep step in command.Steps ?? new List<CommandStep>())
            {
                if (
                    step.Action == StepAction.RunAuto
                    && !names.Contains((step.Command ?? "").Trim())
                )
                    problems.Add(
                        $"Auto command '{command.Name}': RunAuto step names '{step.Command}', which is not configured."
                    );
            }
        }
    }

    private static void ValidatePresets(PluginConfig config, List<string> problems)
    {
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (BlockPreset preset in config.BlockPresets ?? new List<BlockPreset>())
        {
            string name = preset.Name?.Trim() ?? "";
            if (name.Length > 0 && !names.Add(name))
                problems.Add($"Preset '{name}': the name is used more than once.");

            string problem = PresetBuilder.Problem(preset);
            if (problem != null)
                problems.Add($"Block preset '{(name.Length == 0 ? "(unnamed)" : name)}': {problem}.");
        }

        foreach (CleanupPreset preset in config.CleanupPresets ?? new List<CleanupPreset>())
        {
            string name = preset.Name?.Trim() ?? "";
            if (name.Length > 0 && !names.Add(name))
                problems.Add($"Preset '{name}': the name is used more than once.");

            string problem = PresetBuilder.Problem(preset);
            if (problem != null)
                problems.Add($"Cleanup preset '{(name.Length == 0 ? "(unnamed)" : name)}': {problem}.");
        }
    }

    private static void ValidateInfoCommands(PluginConfig config, List<string> problems)
    {
        HashSet<string> commands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (InfoCommand info in config.InfoCommands ?? new List<InfoCommand>())
        {
            string command = info.Command?.Trim() ?? "";
            if (command.Length == 0)
            {
                problems.Add("Info command: every entry needs a command name.");
                continue;
            }

            if (!commands.Add(command))
                problems.Add($"Info command '{command}': the name is used more than once.");

            if (
                command.Equals("help", StringComparison.OrdinalIgnoreCase)
                || command.Equals("admin", StringComparison.OrdinalIgnoreCase)
            )
                problems.Add($"Info command '{command}': the name is reserved.");
        }
    }

    private static void ValidatePermissions(PluginConfig config, List<string> problems)
    {
        ValidateRules(config.PlayerPermissions, "player", problems);
        ValidateRules(config.GameRolePermissions, "game role", problems);
        ValidateRules(config.DiscordRolePermissions, "Discord role", problems);
    }

    private static readonly HashSet<string> PromoteLevels =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "None",
            "Scripter",
            "Moderator",
            "SpaceMaster",
            "Admin",
            "Owner",
        };

    private static readonly char[] Space = { ' ', '\t' };

    /// <summary>The words of a rule's command: no leading "!" and single spaces.</summary>
    private static string[] Words(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return Array.Empty<string>();

        return command.Trim().TrimStart('!').Split(Space, StringSplitOptions.RemoveEmptyEntries);
    }

    private static void ValidateRules(
        List<CommandPermissionRule> rules,
        string kind,
        List<string> problems
    )
    {
        Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (CommandPermissionRule rule in rules ?? new List<CommandPermissionRule>())
        {
            if (string.IsNullOrWhiteSpace(rule.Subject))
                problems.Add($"Permission rule ({kind}): the subject is empty.");
            if (string.IsNullOrWhiteSpace(rule.Command))
                problems.Add($"Permission rule ({kind}): the command is empty.");

            if (kind == "game role" && !PromoteLevels.Contains(rule.Subject?.Trim() ?? ""))
                problems.Add(
                    $"Permission rule (game role): '{rule.Subject}' is not a promote level."
                );

            string[] words = Words(rule.Command);
            if (rule.Allowed && words.Length == 1 && words[0] == "*")
                problems.Add(
                    $"Permission rule ({kind}) '{rule.Subject}': an Allow rule of * lends every command up to the Admin rank to everyone it names."
                );

            if (kind == "player" && rule.Subject?.Trim() == "0")
                problems.Add(
                    "Permission rule (player): 0 is not a Steam ID, so this rule never applies. Enter the player's Steam ID or name."
                );

            if (string.IsNullOrWhiteSpace(rule.Subject) || words.Length == 0)
                continue;

            // The same player and command twice: the second does nothing, or fights the first.
            string key = rule.Subject.Trim() + "|" + JoinWith(' ', words) + "|" + rule.Scope.ToString();
            if (!seen.TryGetValue(key, out bool earlier))
                seen.Add(key, rule.Allowed);
            else if (earlier == rule.Allowed)
                problems.Add(
                    $"Permission rule ({kind}) '{rule.Subject}' '{rule.Command}': the rule is listed more than once."
                );
            else
                problems.Add(
                    $"Permission rule ({kind}) '{rule.Subject}' '{rule.Command}': there is both an Allow and a Deny rule; Deny wins."
                );
        }
    }

    private static void ValidateDiscord(PluginConfig config, List<string> problems)
    {
        foreach (DiscordLogHandlerConfig handler in config.DiscordLogHandlers ?? new List<DiscordLogHandlerConfig>())
        {
            string name = string.IsNullOrWhiteSpace(handler.Name) ? "(unnamed)" : handler.Name;
            if (handler.Enabled && string.IsNullOrWhiteSpace(handler.ChannelId))
                problems.Add($"Discord handler '{name}': a channel ID is required.");

            if (handler.MinLevel > handler.MaxLevel)
                problems.Add($"Discord handler '{name}': MinLevel is above MaxLevel.");

            if (!string.IsNullOrWhiteSpace(handler.ChannelId) && !IsSnowflake(handler.ChannelId))
                problems.Add($"Discord handler '{name}': the channel ID must be numeric.");
            if (!IdsAreValid(handler.RolePings))
                problems.Add($"Discord handler '{name}': role pings must be numeric IDs separated by commas.");
            if (!IdsAreValid(handler.UserPings))
                problems.Add($"Discord handler '{name}': user pings must be numeric IDs separated by commas.");
        }
    }

    private static void ValidateHomes(PluginConfig config, List<string> problems)
    {
        if (config.HomeCooldownSeconds < 0)
            problems.Add("Homes: the cooldown cannot be negative.");
        if (config.MaxHomesPerPlayer < 0)
            problems.Add("Homes: the home limit cannot be negative.");
        foreach (HomeRankLimit limit in config.HomeRankLimits ?? new List<HomeRankLimit>())
        {
            if (limit.MaxHomes < 0)
                problems.Add($"Homes: rank {limit.Rank} has a negative limit.");
        }
    }

    private static void ValidateShipFixer(PluginConfig config, List<string> problems)
    {
        if (config.ShipFixerSpeedThresholdMps < 0)
            problems.Add("Ship fixer: the speed threshold cannot be negative.");
        if (config.ShipFixerSafeSearchRadius < 0)
            problems.Add("Ship fixer: the safe search radius cannot be negative.");
        if (config.ShipFixerConfirmationInSeconds < 0)
            problems.Add("Ship fixer: the confirmation window cannot be negative.");
        if (config.ShipFixerCooldownInSeconds < 0)
            problems.Add("Ship fixer: the cooldown cannot be negative.");
    }

    private static bool IsSnowflake(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.All(char.IsDigit);

    private static readonly char[] IdSeparators = { ',', ' ' };

    private static bool IdsAreValid(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;

        return value
            .Split(IdSeparators, StringSplitOptions.RemoveEmptyEntries)
            .All(part => part.All(char.IsDigit));
    }
}
