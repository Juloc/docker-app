namespace DockerApp.Stacks;

/// <summary>Where a stack's files are on disk for a Compose call.</summary>
public sealed record StackPaths(string Compose, string Env);

/// <summary>Files made only to look at a file (render it, check it) and removed after.</summary>
public sealed class ScratchFiles(string folder, StackPaths paths) : IDisposable
{
    public StackPaths Paths => paths;

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Writes a version of a stack where Compose reads it: <c>&lt;BASE_DATA&gt;/stacks/&lt;name&gt;/compose.yml</c> and <c>.env</c>, before every Compose call (decision 66). Both files are for this app's user alone (0600, the folder 0700), and a file is
/// written whole under a temporary name and then renamed over the old one, so a reader never sees half of one. The name is checked against the stack pattern here too: no text of a person becomes a path.
/// </summary>
public sealed class StackFiles(IConfiguration configuration)
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public string Root => Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data", "stacks");

    public string FolderOf(string stack) =>
        StackNames.IsValid(stack) ? Path.Combine(Root, stack) : throw new ArgumentException("That is not a stack name.", nameof(stack));

    /// <summary>The version a stack runs now (or is about to): its files, in the stack's folder. The .env file is always written (empty when the stack has no settings), so every call can name it.</summary>
    public StackPaths Write(string stack, string compose, string env)
    {
        var folder = FolderOf(stack);
        Folder(folder);
        var paths = new StackPaths(Path.Combine(folder, "compose.yml"), Path.Combine(folder, ".env"));
        Replace(paths.Compose, compose);
        Replace(paths.Env, env);
        return paths;
    }

    /// <summary>A file the stack needs beside its Compose file (decision 246), written where <paramref name="relative"/> says inside the stack's folder, readable by the app alone; one that is there already stays.</summary>
    public void WriteSide(string stack, string relative, byte[] content)
    {
        var names = relative.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        if (relative.StartsWith('/') || names.Length == 0 || names.Contains("..")) return;
        var folder = FolderOf(stack);
        Folder(folder);
        foreach (var name in names[..^1]) Folder(folder = Path.Combine(folder, name));
        var path = Path.Combine(folder, names[^1]);
        if (File.Exists(path) || Directory.Exists(path)) return;
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = Private;
        using var stream = new FileStream(path, options);
        stream.Write(content);
    }

    /// <summary>The stack's folder with its files goes (an install that is taken back, an uninstall). A folder that is not there is fine.</summary>
    public void Remove(string stack)
    {
        try { Directory.Delete(FolderOf(stack), recursive: true); }
        catch (DirectoryNotFoundException) { }
    }

    /// <summary>A copy to look at (render, check) that is not the stack's own files: in a folder of its own inside the stack's, removed when disposed.</summary>
    public ScratchFiles Scratch(string stack, string compose, string env)
    {
        var folder = Path.Combine(FolderOf(stack), "scratch-" + Guid.NewGuid().ToString("N"));
        Folder(folder);
        var paths = new StackPaths(Path.Combine(folder, "compose.yml"), Path.Combine(folder, ".env"));
        Replace(paths.Compose, compose);
        Replace(paths.Env, env);
        return new ScratchFiles(folder, paths);
    }

    private static void Folder(string folder)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, PrivateFolder);
    }

    private static void Replace(string path, string text)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = Private;
            using (var stream = new FileStream(temp, options))
            {
                using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
                writer.Write(text);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
