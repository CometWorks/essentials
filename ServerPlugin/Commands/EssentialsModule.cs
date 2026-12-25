namespace ServerPlugin.Commands;

/// <summary>
/// Has no commands. The cluster plugin finds Essentials by a type of this name, which held all commands up to 1.1.5,
/// and only then replaces <c>!ess grids list</c> with its own and adds <c>!grids list</c>. Keep the name and namespace.
/// </summary>
internal static class EssentialsModule { }
