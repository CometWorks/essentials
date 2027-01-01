using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using PluginSdk.Commands;
using Sandbox;
using Sandbox.Game;
using Sandbox.Game.World;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Support;
using Shared.Config;
using VRage.Game.ModAPI;
using VRageMath;
using ServerPlugin.Features.Grids;
using System.Globalization;
using static ServerPlugin.InvariantText;

namespace ServerPlugin;

// The Quasar companion surface. Quasar.Agent finds these members by name, so the
// plugin does not need a Magnetar.Protocol reference. Every operation returns JSON;
// game state is always read or written on the game thread.
public partial class Plugin
{
    public static string CompanionPluginIdValue => ServerIdentity.CompanionPluginId;

    // The Quasar editor selects enums by name; the game config itself still
    // binds names and numbers through Newtonsoft.
    // Held in its own class so the plugin's static state does not load Newtonsoft until a
    // Quasar request needs it.
    internal static JsonSerializerSettings ConfigJsonSettings => JsonSettings.Config;

    private static class JsonSettings
    {
        internal static readonly JsonSerializerSettings Config = new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() },
        };
    }

    /// <summary>Identifies this plugin to Quasar's companion channel.</summary>
    public string QuasarCompanionPluginId => CompanionPluginIdValue;

    public Task<string> HandleQuasarCompanionRequestAsync(
        string operation,
        string payloadJson,
        CancellationToken cancellationToken
    )
    {
        switch ((operation ?? "").Trim().ToLowerInvariant())
        {
            case "status":
                // Plain field reads and a locked count, so it answers while a world loads or the game thread is busy.
                return OffGameThread(Status, "status");
            case "commands.list":
                return Task.FromResult(CommandsJson());
            case "players.list":
                return OnGameThread(PlayersJson, "players.list", cancellationToken);
            case "config.get":
                return OnGameThread(ConfigJson, "config.get", cancellationToken);
            case "autocommands.snapshot":
                return OnGameThread(AutoCommandsJson, "autocommands.snapshot", cancellationToken);
            case "config.schema":
                return Task.FromResult(ConfigSchemaJson());
            case "config.apply":
                return OnGameThread(() => ApplyConfig(payloadJson), "config.apply", cancellationToken);
            case "command.run":
                return OnGameThread(() => CommandRun(payloadJson), "command.run", cancellationToken);
            case "config.check":
                return OnGameThread(() => ConfigCheckJson(), "config.check", cancellationToken);
            case "permissions.check":
                return OnGameThread(() => PermissionsCheck(payloadJson), "permissions.check", cancellationToken);
            case "permissions.check-discord":
                return OnGameThread(
                    () => PermissionsCheckDiscord(payloadJson),
                    "permissions.check-discord",
                    cancellationToken
                );
            case "homes.list":
                return OnGameThreadTask(
                    () => HomesListAsync(payloadJson),
                    "homes.list",
                    cancellationToken
                );
            case "homes.delete":
                return OnGameThreadTask(
                    () => HomesDeleteAsync(payloadJson),
                    "homes.delete",
                    cancellationToken
                );
            case "homes.clear":
                return OnGameThreadTask(
                    () => HomesClearAsync(payloadJson),
                    "homes.clear",
                    cancellationToken
                );
            case "homes.export":
                return OnGameThreadTask(
                    () => HomesExportAsync(payloadJson),
                    "homes.export",
                    cancellationToken
                );
            case "homes.import":
                return OnGameThread(() => HomesImport(payloadJson), "homes.import", cancellationToken);
            case "homes.export-all":
                return OnGameThread(HomesExportAll, "homes.export-all", cancellationToken);
            case "homes.import-all":
                return OnGameThread(() => HomesImportAll(payloadJson), "homes.import-all", cancellationToken);
            case "log.drain":
                return Task.FromResult(DiscordLogRelay.DrainJson(ReadInt(payloadJson, "max", 100)));
            case "log.test":
                return Task.FromResult(
                    DiscordLogRelay.TestJson(Parse(payloadJson).Value<string>("handler"))
                );
            case "log.clear":
                DiscordLogRelay.Clear();
                return Task.FromResult(JsonOk("Log buffer cleared."));
            case "import.sources":
                return Task.Run(ImportSourcesJson, cancellationToken);
            case "import.check":
                return Task.Run(() => ImportCheckJson(payloadJson), cancellationToken);
            case "import.apply":
                return OnGameThread(() => ImportApplyJson(payloadJson), "import.apply", cancellationToken);
            default:
                return Task.FromResult(
                    JsonConvert.SerializeObject(
                        new { success = false, error = $"Unknown operation '{operation}'." }
                    )
                );
        }
    }

    // How long a request waits for the game thread. Quasar gives up on a companion call after 30 s, so the
    // wait ends first and the work is not run after its caller has stopped waiting.
    private static readonly TimeSpan GameThreadWait = TimeSpan.FromSeconds(25);

    private static Task<string> OffGameThread(Func<string> action, string name)
    {
        try
        {
            return Task.FromResult(action());
        }
        catch (Exception e)
        {
            Instance?.Log.Warning(e, "Quasar companion operation {0} failed", name);
            return Task.FromResult(JsonError(e.Message));
        }
    }

    private static Task<string> OnGameThread(
        Func<string> action,
        string name,
        CancellationToken cancellationToken
    )
    {
        MySandboxGame game = MySandboxGame.Static;
        if (game == null)
            return Task.FromResult(JsonError("The game is not running, so '" + name + "' was not run."));
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(JsonError("The request was cancelled before '" + name + "' ran."));

        CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(GameThreadWait);
        TaskCompletionSource<string> completion = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        // 0 = waiting, 1 = the work has started, 2 = given up. Whichever comes first wins: work that has
        // started always reports its own result, and work given up on does nothing when the game gets to it.
        int state = 0;
        CancellationTokenRegistration registration = limit.Token.Register(() =>
        {
            if (Interlocked.CompareExchange(ref state, 2, 0) != 0)
                return;

            string reason = cancellationToken.IsCancellationRequested
                ? "The request was cancelled before '" + name + "' ran."
                : "The server did not start '" + name + "' within " + GameThreadWait.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)
                    + " seconds; its world may be loading or saving. Nothing was changed.";
            if (!cancellationToken.IsCancellationRequested)
                Instance?.Log.Warning("Quasar companion operation {0} did not start in time and was dropped", name);
            completion.TrySetResult(JsonError(reason));
        });

        try
        {
            game.Invoke(
                () =>
                {
                    if (Interlocked.CompareExchange(ref state, 1, 0) != 0)
                        return;

                    try
                    {
                        completion.TrySetResult(action());
                    }
                    catch (Exception e)
                    {
                        Instance?.Log.Warning(e, "Quasar companion operation {0} failed", name);
                        completion.TrySetResult(JsonError(e.Message));
                    }
                },
                "Essentials:" + name
            );
        }
        catch (Exception e)
        {
            Interlocked.Exchange(ref state, 2);
            Instance?.Log.Warning(e, "Quasar companion operation {0} could not be queued", name);
            completion.TrySetResult(JsonError("The server could not queue '" + name + "': " + e.Message));
        }

        completion.Task.ContinueWith(
            _ =>
            {
                registration.Dispose();
                limit.Dispose();
            },
            TaskScheduler.Default
        );
        return completion.Task;
    }

    /// <summary>
    /// Starts an asynchronous operation on the game thread and returns its result. The action may
    /// wait for a callback that the home store delivers on the game thread.
    /// </summary>
    private static Task<string> OnGameThreadTask(
        Func<Task<string>> action,
        string name,
        CancellationToken cancellationToken
    )
    {
        MySandboxGame game = MySandboxGame.Static;
        if (game == null)
            return Task.FromResult(JsonError("The game is not running, so '" + name + "' was not run."));
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(
                JsonError("The request was cancelled before '" + name + "' ran.")
            );

        var completion = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        try
        {
            game.Invoke(
                () =>
                {
                    Task<string> task;
                    try
                    {
                        task = action();
                    }
                    catch (Exception e)
                    {
                        Instance?.Log.Warning(e, "Quasar companion operation {0} failed", name);
                        completion.TrySetResult(JsonError(e.Message));
                        return;
                    }

                    task.ContinueWith(
                        done =>
                        {
                            if (done.IsFaulted)
                            {
                                Exception error = done.Exception?.GetBaseException();
                                Instance?.Log.Warning(
                                    error,
                                    "Quasar companion operation {0} failed",
                                    name
                                );
                                completion.TrySetResult(
                                    JsonError(error?.Message ?? "The operation failed.")
                                );
                            }
                            else if (done.IsCanceled)
                                completion.TrySetResult(JsonError("The operation was cancelled."));
                            else
                                completion.TrySetResult(done.Result);
                        },
                        TaskScheduler.Default
                    );
                },
                "Essentials:" + name
            );
        }
        catch (Exception e)
        {
            Instance?.Log.Warning(e, "Quasar companion operation {0} could not be queued", name);
            completion.TrySetResult(
                JsonError("The server could not queue '" + name + "': " + e.Message)
            );
        }

        cancellationToken.Register(() =>
            completion.TrySetResult(JsonError("The request was cancelled."))
        );
        return completion.Task;
    }

    private static string Status()
    {
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                plugin = CompanionPluginIdValue,
                version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "",
                enabled = Instance?.PluginConfig?.Enabled == true,
                worldLoaded = MySession.Static?.Ready == true,
                sessionName = MySession.Static?.Name ?? "",
                configPath = PluginPaths.ConfigFile,
                pendingLogs = DiscordLogRelay.PendingCount,
            }
        );
    }

    private static string ConfigJson()
    {
        return JsonConvert.SerializeObject(
            new { success = true, config = Instance?.PluginConfig },
            ConfigJsonSettings
        );
    }

    private static string AutoCommandsJson()
    {
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                snapshot = Instance?.AutoCommands?.Snapshot(),
            }
        );
    }

    private static string ConfigSchemaJson()
    {
        PluginConfig defaults = new PluginConfig();
        List<object> options = new List<object>();

        foreach (
            PropertyInfo property in typeof(PluginConfig).GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            )
        )
        {
            if (!property.CanRead || !property.CanWrite)
                continue;

            PluginSdk.Config.ConfigOptionAttribute option =
                property.GetCustomAttribute<PluginSdk.Config.ConfigOptionAttribute>(true);
            if (option == null)
                continue;

            Type type = property.PropertyType;
            Type element = type.IsGenericType ? type.GetGenericArguments()[0] : type;
            string kind = KindName(type);

            List<string> enumValues = new List<string>();
            List<string> enumCaptions = new List<string>();
            if (element.IsEnum)
                EnumOptions(element, enumValues, enumCaptions);

            List<object> itemFields = new List<object>();
            string itemCaption = "";
            object itemDefault = null;
            if (type.IsGenericType && element != typeof(string) && !element.IsPrimitive)
            {
                (itemFields, itemCaption) = StructFields(element);
                itemDefault = EditorDefaultOf(element);
            }

            options.Add(
                new
                {
                    name = property.Name,
                    label = SplitLabel(property.Name),
                    description = option.Description,
                    section = option.Parent,
                    kind,
                    elementKind = element.IsEnum ? "enum" : element.Name,
                    enumValues,
                    enumCaptions,
                    multiline =
                        property.GetCustomAttribute<PluginSdk.Config.StringOptionAttribute>(true)
                            is { Multiline: true },
                    min = ReadRange(option, "Min"),
                    max = ReadRange(option, "Max"),
                    value = property.GetValue(defaults),
                    itemFields,
                    itemCaption,
                    itemDefault,
                }
            );
        }

        List<object> sections = new List<object>();
        foreach (
            PluginSdk.Config.SectionAttribute section in typeof(PluginConfig).GetCustomAttributes<
                PluginSdk.Config.SectionAttribute
            >(false)
        )
        {
            sections.Add(new { id = section.Id, tab = section.Parent, label = section.Caption });
        }

        List<object> tabs = new List<object>();
        foreach (
            PluginSdk.Config.TabAttribute tab in typeof(PluginConfig).GetCustomAttributes<
                PluginSdk.Config.TabAttribute
            >(false)
        )
        {
            tabs.Add(new { id = tab.Id, label = tab.Caption });
        }

        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                tabs,
                sections,
                options,
            },
            ConfigJsonSettings
        );
    }

    /// <summary>
    /// The row the editor adds to a list of this struct, when the struct names its own through a public
    /// static EditorDefault method. Null when it does not, and the editor uses the type defaults.
    /// </summary>
    private static object EditorDefaultOf(Type element)
    {
        MethodInfo method = element.GetMethod(
            "EditorDefault",
            BindingFlags.Public | BindingFlags.Static,
            null,
            Type.EmptyTypes,
            null
        );
        return method != null && method.ReturnType == element ? method.Invoke(null, null) : null;
    }

    private static (List<object> Fields, string Caption) StructFields(Type element)
    {
        List<object> fields = new List<object>();
        string caption = "";
        foreach (
            PropertyInfo member in element.GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            )
        )
        {
            PluginSdk.Config.StructMemberAttribute attribute =
                member.GetCustomAttribute<PluginSdk.Config.StructMemberAttribute>(true);
            if (attribute == null)
                continue;

            Type memberType = member.PropertyType;
            Type memberElement = memberType.IsGenericType
                ? memberType.GetGenericArguments()[0]
                : memberType;
            string kind = KindName(memberType);

            List<string> enumValues = new List<string>();
            List<string> enumCaptions = new List<string>();
            if (memberType.IsEnum)
                EnumOptions(memberType, enumValues, enumCaptions);
            bool isFlags =
                memberType.IsEnum
                && memberType.IsDefined(typeof(FlagsAttribute), inherit: false);

            List<object> itemFields = new List<object>();
            string itemCaption = "";
            if (
                memberType.IsGenericType
                && memberElement != typeof(string)
                && !memberElement.IsPrimitive
            )
                (itemFields, itemCaption) = StructFields(memberElement);

            List<string> suggestions = new List<string>();
            List<string> suggestionCaptions = new List<string>();
            bool allowCustom = false;
            if (
                memberType == typeof(string)
                && string.Equals(member.Name, "Condition", StringComparison.Ordinal)
                && (
                    string.Equals(element.Name, "CleanupTarget", StringComparison.Ordinal)
                    || string.Equals(element.Name, "PresetCondition", StringComparison.Ordinal)
                )
            )
            {
                foreach ((string suggestionName, string suggestionCaption) in CleanupCommands.ConditionOptions())
                {
                    suggestions.Add(suggestionName);
                    suggestionCaptions.Add(suggestionCaption);
                }
            }
            else if (
                memberType == typeof(string)
                && string.Equals(element.Name, "BlockPresetItem", StringComparison.Ordinal)
                && string.Equals(member.Name, "Value", StringComparison.Ordinal)
            )
            {
                // Categories and the world's block types; a subtype is typed by hand.
                allowCustom = true;
                foreach ((string value, string valueCaption) in BlockSelectorOptions.Current())
                {
                    suggestions.Add(value);
                    suggestionCaptions.Add(valueCaption);
                }
            }
            else if (
                memberType == typeof(string)
                && string.Equals(element.Name, "CommandPermissionRule", StringComparison.Ordinal)
                && string.Equals(member.Name, "Command", StringComparison.Ordinal)
            )
            {
                allowCustom = true;
                suggestions.Add("*");
                suggestionCaptions.Add("Every command");
                suggestions.Add("admin *");
                suggestionCaptions.Add("Every admin command");
                foreach ((string path, string description) in PermissionCommandPaths())
                {
                    if (
                        suggestions.Exists(existing =>
                            string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                        continue;
                    suggestions.Add(path);
                    suggestionCaptions.Add(description);
                }
            }

            bool isCaption =
                memberType == typeof(string)
                && Attribute.IsDefined(member, typeof(PluginSdk.Config.StructCaptionAttribute), true);
            if (
                isCaption
                && (
                    caption.Length == 0
                    || (string.Equals(caption, "Id", StringComparison.Ordinal)
                        && string.Equals(member.Name, "Name", StringComparison.Ordinal))
                )
            )
                caption = member.Name;

            fields.Add(
                new
                {
                    name = member.Name,
                    label = SplitLabel(member.Name),
                    description = attribute.Description,
                    kind,
                    elementKind = ElementKindName(memberType, memberElement),
                    enumValues,
                    enumCaptions,
                    isFlags,
                    suggestions,
                    suggestionCaptions,
                    allowCustom,
                    itemFields,
                    itemCaption,
                }
            );
        }

        return (fields, caption);
    }

    private static string KindName(Type type)
    {
        if (type == typeof(bool))
            return "bool";
        if (type == typeof(string))
            return "string";
        if (type == typeof(int))
            return "int";
        if (type == typeof(long))
            return "long";
        if (type == typeof(float))
            return "float";
        if (type == typeof(double))
            return "double";
        if (type.IsEnum)
            return "enum";
        return type.IsGenericType ? "list" : "struct";
    }

    private static string ElementKindName(Type memberType, Type memberElement)
    {
        if (memberType.IsEnum)
            return "enum";
        return memberType.IsGenericType ? memberElement.Name : memberType.Name;
    }

    private static void EnumOptions(
        Type enumType,
        List<string> values,
        List<string> captions
    )
    {
        foreach (string name in Enum.GetNames(enumType))
        {
            values.Add(name);
            FieldInfo field = enumType.GetField(name);
            PluginSdk.Config.EnumCaptionAttribute caption =
                field?.GetCustomAttribute<PluginSdk.Config.EnumCaptionAttribute>();
            captions.Add(caption?.Caption ?? name);
        }
    }

    private static double? ReadRange(PluginSdk.Config.ConfigOptionAttribute option, string name)
    {
        PropertyInfo property = option.GetType().GetProperty(name);
        if (property == null)
            return null;

        object value = property.GetValue(option);
        if (value == null)
            return null;

        try
        {
            double number = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            if (double.IsInfinity(number) || Math.Abs(number) >= 1e15)
                return null;
            return number;
        }
        catch (Exception e)
            when (e is FormatException || e is InvalidCastException || e is OverflowException)
        {
            Instance?.Log.Debug(e, "The {0} range of a config option is not a number.", name);
            return null;
        }
    }

    private static string SplitLabel(string name)
    {
        System.Text.StringBuilder label = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                label.Append(' ');
            label.Append(name[i]);
        }

        return label.ToString();
    }

    private static string CommandRun(string payloadJson)
    {
        JObject payload = Parse(payloadJson);
        string line = payload.Value<string>("command");
        if (string.IsNullOrWhiteSpace(line))
            return JsonError("'command' is required.");

        line = line.Trim();
        if (!StartsWithChar(line, '!'))
            line = "!" + line;

        CaptureResponder responder = new CaptureResponder();
        CommandCaller caller = new CommandCaller(0UL, 0L, "Quasar", MyPromoteLevel.Owner, true);
        bool handled = ServerCommands.Execute(line, caller, responder);
        return JsonConvert.SerializeObject(
            new
            {
                success = handled,
                replies = responder.Lines,
                error = handled ? null : $"'{line}' is not a registered command.",
            }
        );
    }

    private sealed class CaptureResponder : ICommandResponder
    {
        public List<string> Lines { get; } = new List<string>();

        public void Send(in CommandReply reply, in CommandCaller caller)
        {
            if (reply.HasContent)
                Lines.Add(reply.Text);
        }
    }

    private static string PlayersJson()
    {
        List<MyPlayer> players = Utilities
            .GetOnlinePlayers()
            .OrderBy(player => player.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                players = players.ConvertAll(player => new
                {
                    name = player.DisplayName ?? "",
                    steamId = player.Id.SteamId.ToString(CultureInfo.InvariantCulture),
                }),
            }
        );
    }

    private static List<(string Path, string Description)> PermissionCommandPaths()
    {
        List<(string Path, string Description)> paths = new List<(string, string)>();
        foreach (Type type in typeof(Plugin).Assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(CommandModule).IsAssignableFrom(type))
                continue;

            CommandRootAttribute root = type.GetCustomAttribute<CommandRootAttribute>(false);
            if (root == null)
                continue;

            foreach (
                MethodInfo method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
                )
            )
            {
                CommandAttribute command = method.GetCustomAttribute<CommandAttribute>(false);
                if (command == null)
                    continue;

                string path = command.Command?.Trim() ?? "";
                if (path.Length == 0)
                    continue;

                paths.Add((path, command.Description ?? ""));
            }
        }

        return paths;
    }

    private static string CommandsJson()
    {
        List<(string Path, object Entry)> commands = new List<(string, object)>();
        foreach (Type type in typeof(Plugin).Assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(CommandModule).IsAssignableFrom(type))
                continue;

            CommandRootAttribute root = type.GetCustomAttribute<CommandRootAttribute>(false);
            if (root == null)
                continue;

            foreach (
                MethodInfo method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
                )
            )
            {
                CommandAttribute command = method.GetCustomAttribute<CommandAttribute>(false);
                if (command == null)
                    continue;

                PermissionAttribute permission = method.GetCustomAttribute<PermissionAttribute>(
                    false
                );
                string path = JoinWith(
                    ' ',
                    new[] { root.Prefix, command.Command }
                        .Where(part => !string.IsNullOrWhiteSpace(part))
                );

                commands.Add(
                    (
                        path,
                        new
                        {
                            path = "!" + path,
                            description = command.Description,
                            permission = (permission?.Level ?? MyPromoteLevel.Admin).ToString(),
                        }
                    )
                );
            }
        }

        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                commands = commands
                    .OrderBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(entry => entry.Entry)
                    .ToList(),
            }
        );
    }

    private static string ApplyConfig(string payloadJson)
    {
        PluginConfig live = Instance?.PluginConfig;
        if (live == null)
            return JsonError("Configuration is not loaded.");

        if (!QuasarConfigMerge.TryApply(live, payloadJson, out string reply))
            return reply;

        Instance?.SaveConfigNow();
        return reply;
    }

    private static string ConfigCheckJson()
    {
        PluginConfig liveConfig = Instance?.PluginConfig;
        if (liveConfig == null)
            return JsonError("Configuration is not loaded.");

        return JsonConvert.SerializeObject(
            new { success = true, problems = ConfigValidator.Validate(liveConfig) }
        );
    }

    private static string PermissionsCheck(string payloadJson)
    {
        JObject payload = Parse(payloadJson);
        string player = payload.Value<string>("player");
        string command = payload.Value<string>("command");
        if (string.IsNullOrWhiteSpace(player) || string.IsNullOrWhiteSpace(command))
            return JsonError("Both 'player' and 'command' are required.");

        if (!TryResolveSteamId(player, out ulong steamId, out long identityId, out string name))
            return JsonError($"Player '{player}' was not found.");

        CommandCaller caller = new CommandCaller(
            steamId,
            identityId,
            name,
            MySession.Static?.GetUserPromoteLevel(steamId) ?? MyPromoteLevel.None
        );

        string line = command.TrimStart();
        if (!StartsWithChar(line, '!'))
            line = "!" + line;

        CommandDispatcher dispatcher = CommandAliases.HostDispatcher();
        bool allowed = CommandPermissions.IsAllowed(caller, line, dispatcher);
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                allowed,
                explanation = CommandPermissions.Explain(caller, line, dispatcher),
            }
        );
    }

    private static string PermissionsCheckDiscord(string payloadJson)
    {
        PluginConfig liveConfig = Instance?.PluginConfig;
        if (liveConfig == null)
            return JsonError("Configuration is not loaded.");

        JObject payload = Parse(payloadJson);
        string[] roles =
            payload["roles"] is JArray array
                ? array.Select(token => token.Value<string>() ?? "").ToArray()
                : Array.Empty<string>();
        string command = payload.Value<string>("command") ?? "";

        if (!liveConfig.EnableCommandPermissions || roles.Length == 0)
        {
            return JsonConvert.SerializeObject(
                new
                {
                    success = true,
                    allowed = false,
                    matched = false,
                    reason = "Command permissions are off; only Discord administrators may use this action.",
                }
            );
        }

        if (!CommandPermissions.TryGetPath(command, out string[] path))
            return JsonConvert.SerializeObject(new { success = true, allowed = true, matched = true });

        int bestSpecificity = -1;
        bool denied = false;
        foreach (CommandPermissionRule rule in liveConfig.DiscordRolePermissions ?? new List<CommandPermissionRule>())
        {
            if (rule.Scope != PermissionScope.Discord && rule.Scope != PermissionScope.Both)
                continue;
            if (!roles.Any(role => string.Equals(role, rule.Subject?.Trim(), StringComparison.OrdinalIgnoreCase)))
                continue;
            if (!CommandPermissions.MatchesCommand(rule.Command, path))
                continue;

            int specificity = CommandPermissions.Specificity(rule.Command);
            if (specificity > bestSpecificity)
            {
                bestSpecificity = specificity;
                denied = !rule.Allowed;
            }
            else if (specificity == bestSpecificity && !rule.Allowed)
            {
                denied = true;
            }
        }

        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                allowed = !denied,
                matched = bestSpecificity >= 0,
            }
        );
    }

    private static async Task<string> HomesListAsync(string payloadJson)
    {
        if (!TryResolveHomesPlayer(payloadJson, out ulong steamId, out string name, out string error))
            return JsonError(error);

        var completion = new TaskCompletionSource<
            (IReadOnlyList<(string Name, Vector3D Position)> Homes, string Error)
        >(TaskCreationOptions.RunContinuationsAsynchronously);
        HomeStore.ListWithPositions(
            steamId,
            (homes, why) => completion.TrySetResult((homes, why))
        );
        var (found, unavailable) = await completion.Task.ConfigureAwait(false);
        if (unavailable != null)
            return JsonError(unavailable);

        List<object> homes = new List<object>();
        foreach ((string home, Vector3D position) in found)
            homes.Add(new { name = home, x = position.X, y = position.Y, z = position.Z });

        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                player = name,
                steamId = steamId.ToString(CultureInfo.InvariantCulture),
                homes,
            }
        );
    }

    private static async Task<string> HomesDeleteAsync(string payloadJson)
    {
        JObject payload = Parse(payloadJson);
        string home = payload.Value<string>("home");
        if (string.IsNullOrWhiteSpace(home))
            return JsonError("'home' is required.");

        if (!TryResolveHomesPlayer(payloadJson, out ulong steamId, out string name, out string error))
            return JsonError(error);

        var completion = new TaskCompletionSource<(bool Removed, string Error)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        HomeStore.Remove(
            steamId,
            home,
            (removed, why) => completion.TrySetResult((removed, why))
        );
        var (wasRemoved, unavailable) = await completion.Task.ConfigureAwait(false);
        if (unavailable != null)
            return JsonError(unavailable);

        return JsonConvert.SerializeObject(
            new
            {
                success = wasRemoved,
                player = name,
                error = wasRemoved ? null : $"'{name}' has no home named '{home}'.",
            }
        );
    }

    private static async Task<string> HomesClearAsync(string payloadJson)
    {
        if (!TryResolveHomesPlayer(payloadJson, out ulong steamId, out string name, out string error))
            return JsonError(error);

        var listed = new TaskCompletionSource<(IReadOnlyList<string> Homes, string Error)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        HomeStore.List(steamId, (homes, why) => listed.TrySetResult((homes, why)));
        var (homes, unavailable) = await listed.Task.ConfigureAwait(false);
        if (unavailable != null)
            return JsonError(unavailable);

        int removed = 0;
        foreach (string home in homes)
        {
            var completion = new TaskCompletionSource<(bool Removed, string Error)>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            HomeStore.Remove(
                steamId,
                home,
                (wasRemoved, why) => completion.TrySetResult((wasRemoved, why))
            );
            var (wasRemoved, why) = await completion.Task.ConfigureAwait(false);
            if (why != null)
                return JsonError(why);
            if (wasRemoved)
                removed++;
        }

        return JsonConvert.SerializeObject(new { success = true, player = name, removed });
    }

    private static async Task<string> HomesExportAsync(string payloadJson)
    {
        if (!TryResolveHomesPlayer(payloadJson, out ulong steamId, out string name, out string error))
            return JsonError(error);

        var completion = new TaskCompletionSource<
            (IReadOnlyList<(string Name, Vector3D Position)> Homes, string Error)
        >(TaskCreationOptions.RunContinuationsAsynchronously);
        HomeStore.ListWithPositions(
            steamId,
            (homes, why) => completion.TrySetResult((homes, why))
        );
        var (found, unavailable) = await completion.Task.ConfigureAwait(false);
        if (unavailable != null)
            return JsonError(unavailable);

        List<object> homes = new List<object>();
        foreach ((string home, Vector3D position) in found)
            homes.Add(
                new
                {
                    name = home,
                    position = new[] { position.X, position.Y, position.Z },
                }
            );

        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                player = name,
                steamId = steamId.ToString(CultureInfo.InvariantCulture),
                homes,
            }
        );
    }

    private static string HomesImport(string payloadJson)
    {
        if (!HomeStore.SupportsCentralSync)
            return JsonError("Homes already live in the cluster's shared storage.");

        JObject payload = Parse(payloadJson);
        if (!TryResolveHomesPlayer(payloadJson, out ulong steamId, out string name, out string error))
            return JsonError(error);

        if (!(payload["homes"] is JArray homes))
            return JsonError("'homes' must be an array.");

        List<HomeExportItem> items = new List<HomeExportItem>();
        foreach (JToken token in homes)
        {
            string home = token.Value<string>("name");
            JArray position = token["position"] as JArray;
            if (string.IsNullOrWhiteSpace(home) || position == null || position.Count != 3)
                continue;

            items.Add(
                new HomeExportItem
                {
                    SteamId = steamId,
                    Name = home,
                    X = position[0].Value<double>(),
                    Y = position[1].Value<double>(),
                    Z = position[2].Value<double>(),
                    UpdatedUtc = DateTime.MinValue,
                }
            );
        }

        HomeMergeResult merged = HomeStore.ImportAll(
            items,
            Array.Empty<HomeTombstone>(),
            HomeLimits.ForPlayer
        );
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                player = name,
                imported = merged.Changed,
                dropped = DroppedJson(merged),
            }
        );
    }

    private static string HomesExportAll()
    {
        HomeExport export = HomeStore.ExportAll();
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                homes = export.Homes.Select(home => new
                {
                    steamId = home.SteamId.ToString(CultureInfo.InvariantCulture),
                    name = home.Name,
                    position = new[] { home.X, home.Y, home.Z },
                    updatedUtc = home.UpdatedUtc.ToString("o"),
                }),
                deleted = export.Deleted.Select(deleted => new
                {
                    steamId = deleted.SteamId.ToString(CultureInfo.InvariantCulture),
                    name = deleted.Name,
                    removedUtc = deleted.RemovedUtc.ToString("o"),
                }),
            }
        );
    }

    private static string HomesImportAll(string payloadJson)
    {
        JObject payload = Parse(payloadJson);
        if (!(payload["homes"] is JArray homes))
            return JsonError("'homes' must be an array.");

        List<HomeExportItem> items = new List<HomeExportItem>();
        foreach (JToken token in homes)
        {
            string steamIdText = token.Value<string>("steamId");
            string name = token.Value<string>("name");
            JArray position = token["position"] as JArray;
            if (!ulong.TryParse(steamIdText, out ulong steamId) || steamId == 0)
                continue;
            if (string.IsNullOrWhiteSpace(name) || position == null || position.Count != 3)
                continue;

            items.Add(
                new HomeExportItem
                {
                    SteamId = steamId,
                    Name = name,
                    X = position[0].Value<double>(),
                    Y = position[1].Value<double>(),
                    Z = position[2].Value<double>(),
                    UpdatedUtc = ParseTimestamp(token.Value<string>("updatedUtc")),
                }
            );
        }

        List<HomeTombstone> deleted = new List<HomeTombstone>();
        if (payload["deleted"] is JArray tombstones)
        {
            foreach (JToken token in tombstones)
            {
                if (!ulong.TryParse(token.Value<string>("steamId"), out ulong steamId) || steamId == 0)
                    continue;
                string name = token.Value<string>("name");
                DateTime removedUtc = ParseTimestamp(token.Value<string>("removedUtc"));
                if (string.IsNullOrWhiteSpace(name) || removedUtc == DateTime.MinValue)
                    continue;

                deleted.Add(
                    new HomeTombstone
                    {
                        SteamId = steamId,
                        Name = name,
                        RemovedUtc = removedUtc,
                    }
                );
            }
        }

        HomeMergeResult merged = HomeStore.ImportAll(items, deleted, HomeLimits.ForPlayer);
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                changed = merged.Changed,
                homes = items.Count,
                deleted = deleted.Count,
                dropped = DroppedJson(merged),
            }
        );
    }

    /// <summary>The homes a player's limit kept off this server, for Quasar's conflict list.</summary>
    private static IEnumerable<object> DroppedJson(HomeMergeResult merged) =>
        merged.Dropped.Select(home => new
        {
            steamId = home.SteamId.ToString(CultureInfo.InvariantCulture),
            name = home.Name,
            limit = home.Limit,
        });

    private static DateTime ParseTimestamp(string text) =>
        DateTime.TryParse(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind,
            out DateTime value
        )
            ? value.ToUniversalTime()
            : DateTime.MinValue;

    private static string ImportSourcesJson()
    {
        return JsonConvert.SerializeObject(
            new { success = true, sources = ConfigImporter.FindLegacySources() }
        );
    }

    private static string ImportCheckJson(string payloadJson) => ImportJson(payloadJson, apply: false);

    private static string ImportApplyJson(string payloadJson) => ImportJson(payloadJson, apply: true);

    /// <summary>
    /// Checks or imports a legacy config: an upload from the admin's computer (base64 'content',
    /// named by 'fileName'), which is read in memory and never written here; else a 'path' on this
    /// server; else the main-branch Essentials.cfg found here.
    /// </summary>
    private static string ImportJson(string payloadJson, bool apply)
    {
        JObject payload = Parse(payloadJson);
        ConfigImporter.ImportReport report;
        string content = payload.Value<string>("content");
        if (!string.IsNullOrEmpty(content))
        {
            byte[] bytes;
            try
            {
                bytes = System.Convert.FromBase64String(content);
            }
            catch (FormatException)
            {
                return JsonError("The uploaded file could not be decoded.");
            }

            string fileName = payload.Value<string>("fileName");
            report = apply
                ? ConfigImporter.Apply(fileName, bytes, Instance.Log)
                : ConfigImporter.Check(fileName, bytes, Instance.Log);
        }
        else
        {
            string path = payload.Value<string>("path");
            if (string.IsNullOrWhiteSpace(path))
            {
                List<string> sources = ConfigImporter.FindLegacySources();
                if (sources.Count == 0)
                    return JsonError("Upload a file or pass 'path'; no legacy Essentials config was found.");
                path = sources[0];
            }

            path = path.Trim().Trim('"');
            report = apply
                ? ConfigImporter.Apply(path, Instance.Log, archive: true)
                : ConfigImporter.Check(path, Instance.Log);
        }

        return JsonConvert.SerializeObject(
            new
            {
                success = !report.HasErrors,
                imported = report.Imported,
                skipped = report.Skipped,
                warnings = report.Warnings,
                errors = report.Errors,
            }
        );
    }

    private static bool TryResolveHomesPlayer(
        string payloadJson,
        out ulong steamId,
        out string name,
        out string error
    )
    {
        JObject payload = Parse(payloadJson);
        string player = payload.Value<string>("player");
        if (string.IsNullOrWhiteSpace(player))
        {
            steamId = 0;
            name = null;
            error = "'player' is required.";
            return false;
        }

        if (!TryResolveSteamId(player, out steamId, out _, out name, out error))
            return false;

        return true;
    }

    private static bool TryResolveSteamId(
        string player,
        out ulong steamId,
        out long identityId,
        out string name
    ) => TryResolveSteamId(player, out steamId, out identityId, out name, out _);

    private static bool TryResolveSteamId(
        string player,
        out ulong steamId,
        out long identityId,
        out string name,
        out string error
    )
    {
        steamId = 0;
        identityId = 0;
        name = player;
        error = null;

        if (ulong.TryParse(player, out ulong parsed) && parsed != 0)
        {
            steamId = parsed;
            IMyIdentity byId = Utilities.GetIdentityByNameOrIds(player);
            if (byId != null)
            {
                identityId = byId.IdentityId;
                name = byId.DisplayName;
            }
            return true;
        }

        IMyIdentity identity = Utilities.GetIdentityByNameOrIds(player);
        if (identity == null)
        {
            error = $"Player '{player}' was not found.";
            return false;
        }

        identityId = identity.IdentityId;
        name = identity.DisplayName;
        steamId = Utilities.GetSteamId(identityId);
        if (steamId == 0)
        {
            error = $"Player '{player}' has no Steam ID.";
            return false;
        }

        return true;
    }

    private static JObject Parse(string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
            return new JObject();

        try
        {
            return JObject.Parse(payloadJson);
        }
        catch (JsonException)
        {
            return new JObject();
        }
    }

    private static int ReadInt(string payloadJson, string name, int fallback)
    {
        JToken token = Parse(payloadJson)[name];
        return token != null && int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    private static string JsonOk(string message) =>
        JsonConvert.SerializeObject(new { success = true, message });

    private static string JsonError(string message) =>
        JsonConvert.SerializeObject(new { success = false, error = message });
}

/// <summary>Copies the options of a config JSON that Quasar sent onto a config, leaving the others as they are.</summary>
internal static class QuasarConfigMerge
{
    /// <summary>
    /// Applies the config JSON of a config.apply request onto <paramref name="live"/>. An option the JSON does
    /// not name, as from a page or saved profile older than this server's option set, keeps its current value
    /// instead of going back to its default. Returns false with the error reply when nothing was changed.
    /// </summary>
    internal static bool TryApply(PluginConfig live, string payloadJson, out string reply)
    {
        if (PersistentConfig.ChangeRefusal is string refusal)
        {
            reply = Error(refusal);
            return false;
        }

        JToken configToken;
        try
        {
            JObject payload = string.IsNullOrWhiteSpace(payloadJson)
                ? new JObject()
                : JObject.Parse(payloadJson);
            configToken = payload["config"] ?? payload;
        }
        catch (JsonException e)
        {
            Plugin.Instance?.Log.Warning(e, "The config payload from Quasar was not valid");
            reply = Error("The config payload is not valid: " + e.Message);
            return false;
        }

        if (!(configToken is JObject))
        {
            reply = Error("The config payload is not a config object.");
            return false;
        }

        ISet<string> sentKeys = KeysOf(configToken);

        PluginConfig incoming;
        try
        {
            // Deserialize into a fresh object so list options replace the live
            // lists. Populating a copy of the live config appends list items and
            // duplicates every rule/preset on each apply.
            incoming = JsonConvert.DeserializeObject<PluginConfig>(
                configToken.ToString(),
                Plugin.ConfigJsonSettings
            );
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.Warning(e, "The config payload from Quasar was not valid");
            reply = Error("The config payload is not valid: " + e.Message);
            return false;
        }

        if (incoming == null)
        {
            reply = Error("The config payload is empty.");
            return false;
        }

        // Checked as it will be after the apply, not as the sent JSON alone.
        PluginConfig result = new PluginConfig();
        Copy(live, result, null);
        Copy(incoming, result, sentKeys);

        List<string> problems = ConfigValidator.Validate(result);
        if (problems.Count > 0)
        {
            reply = JsonConvert.SerializeObject(
                new { success = false, error = "The config has problems.", problems }
            );
            return false;
        }

        Copy(incoming, live, sentKeys);
        reply = JsonConvert.SerializeObject(new { success = true, problems = Array.Empty<string>() });
        return true;
    }

    private static string Error(string message) =>
        JsonConvert.SerializeObject(new { success = false, error = message });

    /// <summary>The names of the options the JSON object names. Matched without regard to case, as Newtonsoft binds them.</summary>
    internal static ISet<string> KeysOf(JToken token)
    {
        HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (token is JObject values)
        {
            foreach (JProperty property in values.Properties())
                keys.Add(property.Name);
        }

        return keys;
    }

    /// <summary>
    /// Copies the public options from <paramref name="source"/> to <paramref name="target"/>. With
    /// <paramref name="keys"/> null every option is copied; otherwise only the ones named in it.
    /// </summary>
    internal static void Copy(PluginConfig source, PluginConfig target, ISet<string> keys)
    {
        foreach (
            PropertyInfo property in typeof(PluginConfig).GetProperties(
                BindingFlags.Public | BindingFlags.Instance
            )
        )
        {
            if (!property.CanRead || !property.CanWrite)
                continue;
            if (keys != null && !keys.Contains(property.Name))
                continue;
            property.SetValue(target, property.GetValue(source));
        }
    }
}
