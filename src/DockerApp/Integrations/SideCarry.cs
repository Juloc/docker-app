using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>
/// The files a stack needs beside its Compose file (decision 246): says which one is missing in the folder the app rolls out from, and first brings it along when the project has it in its own folder under an import root (a small file, of the app alone to
/// read; never its content in a log, a page or an answer).
/// </summary>
public sealed class SideCarry(ComposeCli compose, StackFiles files, DockerAccess docker, ImportFiles import, ILogger<SideCarry> log)
{
    /// <summary>The first file or folder that is missing, of a text Compose rendered to <paramref name="configJson"/> in <paramref name="renderedIn"/>; null when nothing is.</summary>
    public async Task<SideNeed?> MissingAsync(string stack, string configJson, string renderedIn, CancellationToken ct)
    {
        var needs = SideFiles.Needed(configJson, renderedIn);
        var folder = files.FolderOf(stack);
        var missing = SideFiles.Missing(needs, folder);
        if (missing.Count > 0 && await BringAsync(stack, missing, ct)) missing = SideFiles.Missing(needs, folder);
        return missing.Count > 0 ? missing[0] : null;
    }

    /// <summary>The same for a stored text: rendered only when it can need a file at all. Null too when it cannot be rendered: the roll-out refuses that by itself.</summary>
    public async Task<SideNeed?> MissingOfAsync(string stack, string composeText, string env, CancellationToken ct)
    {
        if (!SideFiles.MayNeed(composeText)) return null;
        try
        {
            using var scratch = files.Scratch(stack, composeText, env);
            var config = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct, kept: true);
            return config.Ok ? await MissingAsync(stack, config.Active, Path.GetDirectoryName(scratch.Paths.Compose)!, ct) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { log.LogWarning("A file could not be looked at for what it needs: {Reason}", e.GetType().Name); return null; }
    }

    private async Task<bool> BringAsync(string stack, IReadOnlyList<SideNeed> missing, CancellationToken ct)
    {
        var found = await docker.ProjectsAsync(ct);
        if (!found.Ok || found.Value!.FirstOrDefault(p => p.Name == stack) is not { } project) return false;
        var home = project.ConfigFiles.Count == 1 ? ImportPaths.FolderOf(project.ConfigFiles[0]) : ImportPaths.Clean(project.WorkingDir);
        if (home is null) return false;
        var (total, any) = (0, false);
        foreach (var need in missing.Where(n => n.Kind == SideNeed.File && !Path.IsPathRooted(n.Path)))
        {
            if (import.ReadBeside(home, need.Path, SideFiles.MaxFile) is not { } content || total + content.Length > SideFiles.MaxTotal) continue;
            total += content.Length;
            try { files.WriteSide(stack, need.Path, content); any = true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("A file beside a Compose file could not be written: {Reason}", e.GetType().Name); }
        }
        return any;
    }
}
