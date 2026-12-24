using System.Text.Json;

namespace DockerApp.Stacks;

/// <summary>A file or folder a Compose text needs beside it. <see cref="Path"/> is relative to the folder the stack is rolled out from (without a leading <c>./</c>), or absolute as written.</summary>
public sealed record SideNeed(string Path, string Kind)
{
    public const string File = "file", Folder = "folder", Bind = "bind";

    /// <summary>The words that name it: the relative path; of an absolute one only the file's name.</summary>
    public string Name => System.IO.Path.IsPathRooted(Path) ? System.IO.Path.GetFileName(Path) : Path;
}

/// <summary>
/// The local files and folders a stack needs beside its Compose text (decision 246), read from the file as Compose renders it (<c>config --format json</c>): a security profile (<c>seccomp</c>; <c>apparmor</c> names a profile of the kernel, never a file),
/// an <c>env_file</c> that is not marked <c>required: false</c>, the files of <c>configs</c> and <c>secrets</c>, build contexts, and binds of the folder itself. <c>extends</c> and <c>include</c> are gone in a rendered file: one that is missing stops the
/// rendering, before anything is done. Absolute binds are the machine's and are not named.
/// </summary>
public static class SideFiles
{
    public const int MaxFile = 256 * 1024, MaxTotal = 1024 * 1024;

    /// <summary>Whether a text can need a file beside it at all: only then is it worth a rendering.</summary>
    public static bool MayNeed(string compose) => new[] { "seccomp", "env_file", "file:", "build" }.Any(w => compose.Contains(w, StringComparison.Ordinal));

    private static IEnumerable<JsonProperty> Props(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v.EnumerateObject() : [];

    private static IEnumerable<JsonElement> Items(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string? Text(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <param name="renderedIn">The folder the file was rendered in: a path Compose resolved under it was relative in the text.</param>
    public static IReadOnlyList<SideNeed> Needed(string configJson, string renderedIn)
    {
        var found = new List<SideNeed>();
        var under = renderedIn.TrimEnd('/') + "/";
        void Add(string? path, string kind)
        {
            if (string.IsNullOrEmpty(path)) return;
            // a context that is fetched is no local folder
            if (path.Contains("://", StringComparison.Ordinal) || path.StartsWith("git@", StringComparison.Ordinal) || path.StartsWith("service:", StringComparison.Ordinal)) return;
            if (path.StartsWith(under, StringComparison.Ordinal)) path = path[under.Length..];
            else if (path == renderedIn.TrimEnd('/')) path = ".";
            while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            if (path.Length > 0 && !found.Any(n => n.Path == path && n.Kind == kind)) found.Add(new SideNeed(path, kind));
        }
        using var doc = JsonDocument.Parse(configJson);
        foreach (var (name, service) in Props(doc.RootElement, "services").Select(p => (p.Name, p.Value)))
        {
            foreach (var option in Items(service, "security_opt").Where(o => o.ValueKind == JsonValueKind.String).Select(o => o.GetString()!))
                if ((option.StartsWith("seccomp:", StringComparison.Ordinal) || option.StartsWith("seccomp=", StringComparison.Ordinal)) && option[8..] is var profile && profile is not ("unconfined" or "builtin") && !profile.StartsWith('{'))
                    Add(profile, SideNeed.File);
            if (service.TryGetProperty("env_file", out var envs))
                foreach (var one in envs.ValueKind == JsonValueKind.Array ? envs.EnumerateArray().ToList() : [envs])
                    if (one.ValueKind == JsonValueKind.String) Add(one.GetString(), SideNeed.File);
                    else if (!(one.ValueKind == JsonValueKind.Object && one.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.False)) Add(Text(one, "path"), SideNeed.File);
            if (service.TryGetProperty("build", out var build))
            {
                Add(build.ValueKind == JsonValueKind.String ? build.GetString() : Text(build, "context"), SideNeed.Folder);
                foreach (var more in Props(build, "additional_contexts")) if (more.Value.ValueKind == JsonValueKind.String) Add(more.Value.GetString(), SideNeed.Folder);
            }
            foreach (var mount in Items(service, "volumes"))
                if (Text(mount, "type") == "bind" && Text(mount, "source") is { } source && source.StartsWith(under, StringComparison.Ordinal)) Add(source, SideNeed.Bind);
        }
        foreach (var kind in new[] { "configs", "secrets" })
            foreach (var one in Props(doc.RootElement, kind)) Add(Text(one.Value, "file"), SideNeed.File);
        return found;
    }

    /// <summary>
    /// What is needed and not there, in <paramref name="folder"/>. A bind of a folder that is not there is not one: the engine makes an empty folder, as it did before.
    /// </summary>
    public static IReadOnlyList<SideNeed> Missing(IReadOnlyList<SideNeed> needs, string folder) =>
        [.. needs.Where(n => n.Kind != SideNeed.Bind && !(n.Kind == SideNeed.File ? File.Exists(System.IO.Path.Combine(folder, n.Path)) : Directory.Exists(System.IO.Path.Combine(folder, n.Path))))];
}
