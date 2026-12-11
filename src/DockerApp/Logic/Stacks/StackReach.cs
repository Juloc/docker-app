using DockerApp.Adopt;

namespace DockerApp.Stacks;

/// <summary>
/// How far the app reaches a Compose project (decision 101), as pure rules. <see cref="Kept"/>: the app keeps the stack (its own file is the truth). <see cref="InPlace"/>: not kept, but every config file and the working folder of
/// the project lie under an import root whose host path EQUALS its path in the app's container (for example <c>/opt/stacks=/opt/stacks</c>), so the app can run <c>docker compose</c> on the files where they are, read only.
/// <see cref="EngineOnly"/>: anything else; only the engine's own calls (pull the images, stop and remove the containers) are possible.
/// </summary>
public static class StackReach
{
    public const string Kept = "kept", InPlace = "in_place", EngineOnly = "engine_only";

    /// <summary>The reach of a project: the kept ones first, else in place only when ALL files and the working folder map to the very same path in the container.</summary>
    public static string Of(bool kept, IReadOnlyList<ImportRoot> roots, IReadOnlyList<string> configFiles, string? workingDir)
    {
        if (kept) return Kept;
        if (configFiles.Count == 0 || workingDir is null) return EngineOnly;
        foreach (var path in configFiles.Append(workingDir))
            if (ImportPaths.Map(roots, path) is not { } place || place.InContainer != ImportPaths.Clean(path)) return EngineOnly;
        return InPlace;
    }

    /// <summary>The kind of a project that is not kept: core by name or by <c>DOCKER_PROTECTED</c>, family by its label, else foreign.</summary>
    public static string KindOf(string name, IReadOnlySet<string> protectedNames, bool familyLabel) =>
        Core.Names.Contains(name) || protectedNames.Contains(name) ? "core" : familyLabel ? "family" : "foreign";

    /// <summary>The state of a stack from its containers: <c>running</c> (all), <c>partial</c>, <c>stopped</c> (none runs) or <c>absent</c> (no container at all).</summary>
    public static string StateOf(int running, int total) => total == 0 ? "absent" : running == total ? "running" : running == 0 ? "stopped" : "partial";
}
