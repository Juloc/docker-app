using System.Text.Json;
using System.Text.Json.Serialization;
using DockerApp.Copies;
using DockerApp.Stacks;

namespace DockerApp.Backup;

/// <summary>One file of a set as the run keeps it for the page (migration 027): what it is, whose it is, its part (a volume, a database or a service) and its plain size. Names and sizes only; no path, no fingerprint, no secret.</summary>
public sealed record ContentEntry([property: JsonPropertyName("k")] string Kind, [property: JsonPropertyName("s")] string? Stack, [property: JsonPropertyName("p")] string Part, [property: JsonPropertyName("z")] long Size, [property: JsonPropertyName("e")] string? Engine = null);

/// <summary>One app of a set as the choose page and the tool show it: its size and what a restore would replace; <see cref="State"/> is <c>ok</c> (can be put back here), <c>core</c> (a core or protected stack: not restored here) or <c>not_kept</c> (the machine has no such stack now).</summary>
public sealed record RestoreApp(string Stack, long Size, bool Database, IReadOnlyList<string> Volumes, string State)
{
    public bool Can => State == "ok";
}

/// <summary>
/// The rules of the restore from a machine backup that need no machine (decision 203): which files of a set belong to a stack, which stacks are refused, what a restore replaces, and the names of its temp files and points. Pure; tested.
/// The shared database server's dumps are kept under the stack <c>db</c> (the server's own stack) with the database's name as their part; they belong to an app by the database name the app's row holds NOW.
/// </summary>
public static class RestoreRules
{
    /// <summary>The stack under which the dumps of the shared server are kept in a set.</summary>
    public const string SharedStack = "db";

    public const string JobKind = "machine-restore";

    /// <summary>The steps of a restore job and of a way back (the texts are <c>restore.step.&lt;key&gt;</c>).</summary>
    public const string StepOpen = "open", StepPoint = "point", StepBeside = "beside", StepSwap = "swap", StepStart = "start";

    /// <summary>The point of one stack of one restore job: <c>restore-&lt;job&gt;-&lt;stack&gt;</c>. The way back finds the points of a job by the prefix <see cref="PointPrefix"/>.</summary>
    public static string PointJob(long job, string stack) => PointPrefix(job) + stack;

    public static string PointPrefix(long job) => "restore-" + job.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-";

    /// <summary>Whether a file of a set belongs to this stack's restore: its own databases and volumes, and (on the shared server) the dump whose part is the database the stack's row names now. Never the roles, never the stored stacks.</summary>
    public static bool Belongs(string kind, string? fileStack, string part, string stack, string? sharedDatabase) =>
        kind is BackupRules.DbOwn or BackupRules.Volume ? fileStack == stack
        : kind == BackupRules.DbShared && fileStack == SharedStack && sharedDatabase is not null && part == sharedDatabase;

    public static IReadOnlyList<ManifestFile> FilesOf(Manifest manifest, string stack, string? sharedDatabase) =>
        [.. manifest.Files.Where(f => Belongs(f.Kind, f.Stack, f.Part, stack, sharedDatabase)).OrderBy(f => f.File, StringComparer.Ordinal)];

    /// <summary>The refusal code of a stack that is not restored on the running machine, or null: <c>core</c> (the docker app and the shared database server, the protected and core stacks), <c>not_kept</c> (the machine has no such stack, so there is nothing to put the data into and no file to start).</summary>
    public static string? Refusal(string stack, bool isCoreOrProtected, bool kept)
    {
        if (stack == BackupRules.LooseStack) return "not_kept";                      // what had no Compose project: no files to start, nothing to put it into
        if (!StackNames.IsValid(stack) || PointDesk.Excluded(stack) || isCoreOrProtected || stack == ComposeContext.SelfStack) return "core";
        return kept ? null : "not_kept";
    }

    /// <summary>The files of a set as the page keeps them, one JSON list (null for a list that is empty: a run that holds nothing).</summary>
    public static string? ContentsOf(IEnumerable<ManifestFile> files)
    {
        var list = files.Where(f => f.Kind != BackupRules.Stacks).Select(f => new ContentEntry(f.Kind, f.Stack, f.Part.Length > 120 ? f.Part[..120] : f.Part, f.Size, f.Engine)).ToList();
        return list.Count == 0 ? null : JsonSerializer.Serialize(list, JsonSerializerOptions.Web);
    }

    public static IReadOnlyList<ContentEntry>? ReadContents(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<List<ContentEntry>>(json, JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// The apps of a set: every stack that has a database or a volume in it, with the size of those files and what a restore would replace. <paramref name="kept"/> maps the stacks the machine keeps now to the database each has on the shared server (or null);
    /// <paramref name="isCore"/> says which names are core or protected. A core stack and a stack the machine does not keep are listed with their state and cannot be put back here. Sorted by name; the shared server's own entries are the stack <c>db</c> (core).
    /// </summary>
    public static IReadOnlyList<RestoreApp> Apps(IReadOnlyList<ContentEntry> contents, IReadOnlyDictionary<string, string?> kept, Func<string, bool> isCore)
    {
        var names = contents.Where(c => c.Kind is BackupRules.DbOwn or BackupRules.Volume && c.Stack is not null).Select(c => c.Stack!)
            .Concat(kept.Where(k => k.Value is not null && contents.Any(c => c.Kind == BackupRules.DbShared && c.Stack == SharedStack && c.Part == k.Value)).Select(k => k.Key))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var apps = new List<RestoreApp>();
        foreach (var name in names)
        {
            var database = kept.TryGetValue(name, out var shared) ? shared : null;
            var mine = contents.Where(c => Belongs(c.Kind, c.Stack, c.Part, name, database)).ToList();
            apps.Add(new RestoreApp(name, mine.Sum(c => c.Size), mine.Any(c => c.Kind is BackupRules.DbOwn or BackupRules.DbShared), [.. mine.Where(c => c.Kind == BackupRules.Volume).Select(c => c.Part).Order(StringComparer.Ordinal)],
                Refusal(name, isCore(name), kept.ContainsKey(name)) ?? "ok"));
        }
        return apps;
    }
}
