using System.Text.Json;
using DockerApp.Adopt;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>
/// What the app knows before it takes a running, hand-installed stack into the store (decision 117), gathered by the caller and handed over as plain facts so that <see cref="TakeIntoStoreRules"/> stays pure.
/// <see cref="Block"/> is the catalog's install block (null: none), <see cref="Rendered"/> the block as the install would write it (null: no version may run), <see cref="BlockConfig"/> that text as Compose renders it (JSON; used for the names of its
/// volumes), <see cref="Running"/> whether a live Compose project of the name exists, <see cref="Reach"/> how far the app reaches its file (<see cref="StackReach"/>), <see cref="RowKind"/> the kind of the kept row (null: not kept),
/// <see cref="Volumes"/> the volumes that exist and <see cref="EnvNames"/> the names the running stack's settings file gives a value to.
/// </summary>
public sealed record TakeInFacts(string App, bool IsSelf, CatalogInstall? Block, string? Rendered, string? BlockConfig, bool Running, string Reach, string? RowKind, IReadOnlySet<string> Volumes, IReadOnlyList<string> EnvNames,
    IReadOnlyList<StackException> Granted);

/// <summary>The decision: <see cref="Refusal"/> is the first fixed code that stops it (null: it may go on). <see cref="MissingVolumes"/> lists the keys of the block's volumes that do not exist (with <c>volume_missing</c>), <see cref="MissingEnv"/> the names the block needs and nobody gives (with <c>env_missing</c>), <see cref="Grant"/> the exceptions the block needs that are not granted yet.</summary>
public sealed record TakeInDecision(string? Refusal, IReadOnlyList<string> MissingVolumes, IReadOnlyList<string> MissingEnv, IReadOnlyList<StackException> Grant)
{
    public bool Ok => Refusal is null;
}

/// <summary>
/// The rules of taking a hand-installed stack into the store (decision 117), pure. The refusals come in this order, the first one wins: <c>self</c> (the app's own stack), <c>not_in_catalog</c> (the catalog has no install block of the name),
/// <c>no_version</c> (no version of it may run now), <c>not_running</c> (no live project of that name), <c>unreachable_file</c> (not kept and the app cannot read the running file), <c>already_store</c> (the row is a family app's already),
/// <c>database_take_over</c> (the block makes a database on the shared server: not in this slice), <c>volume_missing</c> (a named volume of the block does not exist: the new version would start on an empty one; the keys are listed) and
/// <c>env_missing</c> (the block asks for a <c>${NAME}</c> that the running settings do not give and the store does not fill; the names are listed).
/// </summary>
public static class TakeIntoStoreRules
{
    public static TakeInDecision Decide(TakeInFacts f)
    {
        static TakeInDecision Refused(string code) => new(code, [], [], []);
        if (f.IsSelf || f.App == ComposeContext.SelfStack) return Refused("self");
        if (f.Block is null) return Refused("not_in_catalog");
        if (f.Rendered is null) return Refused("no_version");
        if (!f.Running) return Refused("not_running");
        if (f.Reach == StackReach.EngineOnly) return Refused("unreachable_file");
        if (f.RowKind == "family") return Refused("already_store");
        if (f.Block.Database) return Refused("database_take_over");
        var missingVolumes = VolumeKeys(f.BlockConfig, f.App).Where(v => !f.Volumes.Contains(v.Name)).Select(v => v.Key).ToList();
        if (missingVolumes.Count > 0) return new("volume_missing", missingVolumes, [], []);
        var missingEnv = EnvText.Missing(f.Rendered, f.EnvNames);
        if (missingEnv.Count > 0) return new("env_missing", [], missingEnv, []);
        return new(null, [], [], [.. f.Block.Exceptions.SelectMany(x => x.For(ImageRepo.OfCompose(f.Rendered))).Where(x => !f.Granted.Any(g => ComposeCheck.Covers(g, x)))]);
    }

    /// <summary>The volumes the block declares: the key and the name Docker has it under (its own <c>name:</c>, else <c>&lt;app&gt;_&lt;key&gt;</c>), from the block as Compose renders it. A text that is no JSON declares none (the caller has refused it before).</summary>
    public static IReadOnlyList<(string Key, string Name)> VolumeKeys(string? configJson, string app)
    {
        if (string.IsNullOrEmpty(configJson)) return [];
        try
        {
            using var doc = JsonDocument.Parse(configJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("volumes", out var volumes) || volumes.ValueKind != JsonValueKind.Object) return [];
            return [.. volumes.EnumerateObject().OrderBy(v => v.Name, StringComparer.Ordinal).Select(v =>
                (v.Name, v.Value.ValueKind == JsonValueKind.Object && v.Value.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } given ? given : app + "_" + v.Name))];
        }
        catch (JsonException) { return []; }
    }

    /// <summary>The words the job's steps go by, in order.</summary>
    public static readonly string[] Steps = ["catalog", "keep", "stack", "stop", "copy", "start", "address"];
}
