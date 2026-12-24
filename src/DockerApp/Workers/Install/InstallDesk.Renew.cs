using System.Collections.Concurrent;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Drift;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp.Install;

/// <summary>
/// Whether a renewal of an installed app (<c>replace</c>) would be refused before anything is stopped (decision 252), for the store's list. It asks what the renewal itself asks, with the same functions, and writes nothing. The list never waits for it: it
/// is made after each update check and after an install job, and the list carries the last answer with its time.
/// </summary>
public sealed partial class InstallDesk
{
    private readonly ConcurrentDictionary<string, (string Code, DateTimeOffset At)> _renewals = new(StringComparer.Ordinal);

    /// <summary>Looks at every installed app of the catalog and of a source.</summary>
    public async Task LookRenewalsAsync(CancellationToken ct)
    {
        List<string> names;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            var sourced = await stacks.SourcedAsync(tx, ct);
            var own = catalog.Read().Installs.Select(i => i.AppId).ToHashSet(StringComparer.Ordinal);
            names = [.. (await stacks.NamesAsync(tx, ct)).Where(n => own.Contains(n) || sourced.ContainsKey(n))];
        }
        catch (Exception e) when (e is Npgsql.NpgsqlException or InvalidOperationException) { log.LogWarning("The renewals could not be looked at: {Reason}", e.GetType().Name); return; }
        foreach (var gone in _renewals.Keys.Where(k => !names.Contains(k)).ToList()) _renewals.TryRemove(gone, out _);
        foreach (var app in names) await LookRenewalAsync(app, ct);
    }

    private async Task LookRenewalAsync(string app, CancellationToken ct)
    {
        try
        {
            if (await RenewBlockAsync(app, ct) is { } code) _renewals[app] = (code, time.GetUtcNow()); else _renewals.TryRemove(app, out _);
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("The renewal of {App} could not be looked at: {Reason}", app, e.GetType().Name); }
    }

    /// <summary>
    /// The one judgement of what a renewal would drop (decision 252), asked by the job and by the list: a renewal to ANOTHER version is refused when something runs that no file says, or when the engine could not be asked. One of the same version is a
    /// repair (decision 227) and goes on.
    /// </summary>
    private static string? Drops(DriftResult drifted, bool sameVersion) =>
        sameVersion ? null : drifted.Blind ? "docker_unavailable" : drifted.Unlike.Count > 0 ? "runs_unlike_stored" : null;

    /// <summary>Names in the job what the containers have more than any file says (names only), and ends the job when the renewal would drop it.</summary>
    private async Task JudgeRunsAsync(Job job, DriftResult drifted, bool sameVersion)
    {
        lock (job.Gate) job.Warnings.AddRange(drifted.Unlike.Take(20).Select(w => "runs:" + w));
        if (Drops(drifted, sameVersion) is not { } code) return;
        await BeginAsync(job, "stack");
        throw new InstallFailure(code);
    }

    /// <summary>
    /// Whether an entry of a source would start the very images that run: only a reference that names a release (a fingerprint, or a tag that is not <c>latest</c>) can say so; anything else counts as another version.
    /// </summary>
    private async Task<bool> SameImagesAsync(string app, string composeText, CancellationToken ct)
    {
        if (ComposeModel.Parse(composeText).Model is not { } model) return false;
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return false;
        var running = all.Value!.Where(c => c.Stack == app && c.Running).ToList();
        return model.Services.All(s => ImageRef.Parse(s.Image.Value) is { } named && (named.Digest is not null || named.Tag is not (null or "latest"))
            && running.FirstOrDefault(c => c.Service == s.Name)?.Image is { } image && DriftRules.SameImage(s.Image.Value, image));
    }

    /// <summary>The fixed code a renewal of this app would be refused with now, or null. Not an installed app: null.</summary>
    public async Task<string?> RenewBlockAsync(string app, CancellationToken ct)
    {
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, app, ct);
        if (row is null) return null;
        if (deploy.Refuse(app) is { } refused) return refused.Code;
        var data = catalog.Read();
        try
        {
            if (data.InstallOf(app) is not { } entry) return await SourceBlockAsync(row, ct);
            if (data.IsSystem(app)) return "system_app";
            if (row.Kind != "family" || row.CurrentVersion is null) return "protected";
            if (data.InstallVersion(app, time.GetUtcNow(), await RunningOfAsync(data, entry, app, ct)) is not { } chosen) return data.NoneBecause(app, time.GetUtcNow());
            if (entry.Database && shared.Source is null) return "db_not_configured";
            if (InstallRules.UnpinnedImage(entry, chosen) is not null) return "unpinned";
            var (netValues, netCode) = await NetValuesAsync(app, entry, ct);
            if (netCode is not null) return netCode;
            var drifted = await LookDriftAsync(app, ct);
            var runs = await RefuseOlderAsync(data, entry, app, chosen.Version, ct);
            if (Drops(drifted, runs == chosen.Version) is { } drop) return drop;
            if (await RunningVersionAsync(row, ct) is not { } running) return null;
            var made = InstallRules.Render(entry, chosen.Fingerprint, chosen.Images, netValues, InstallRules.ProxyTrustedOf(running.Compose, entry.Service));
            var own = await OwnOfAsync(row, running, new FileSet(made, running.Env), ct);
            if (own.Merged is not { } merged) return "own_changes";
            // the exceptions the entry asks for are given by the renewal before its check
            IReadOnlyList<StackException> given = [.. entry.Exceptions.SelectMany(x => x.For(ImageRepo.OfCompose(made)))];
            return await deploy.RenewRefusalAsync(app, drifted, merged.Compose, running.Env, given, ct);
        }
        catch (InstallFailure f) { return f.Code; }
    }

    // the look writes nothing the first time (decision 232)
    private Task<DriftResult> LookDriftAsync(string app, CancellationToken ct) => drift.CheckAsync(new Actor("docker", "check", null), app, ct, DriftLook.Check);

    private async Task<string?> SourceBlockAsync(StackRow row, CancellationToken ct)
    {
        await using (var tx = await SqlTx.BeginAsync(db, ct))
            if (await stacks.SourceOfAsync(tx, row.Name, ct) is null) return null;
        var stored = await ReadEntryAsync(row.Name, ct);
        if (StoreEntryRules.Read(stored.FieldsJson) is not { } fields) return "entry_unfit";
        if (await RunningVersionAsync(row, ct) is not { } running) return "protected";
        var kept = KeptOf(running.Env);
        if (StoreEntryRules.Check(fields, null, kept).Missing.Count > 0) return "needs_input";
        var client = fields.WantsOidc ? StoreEntryRules.KeptOidc(kept) : null;
        var (text, names) = StoreEntryRules.Env(fields, null, kept, row.Address, await HubOriginAsync(ct) ?? (client is null ? null : StoreEntryRules.OriginOf(client.Authority)), client);
        var recipe = fields.UiService is not null && fields.UiPort is not null ? StoreEntryRules.Compose(stored.Compose, fields.UiService, names) : stored.Compose;
        if (recipe is null) return "entry_unfit";
        var drifted = await LookDriftAsync(row.Name, ct);
        if (Drops(drifted, await SameImagesAsync(row.Name, recipe, ct)) is { } drop) return drop;
        var own = await OwnOfAsync(row, running, new FileSet(recipe, text), ct);
        return own.Merged is { } merged ? await deploy.RenewRefusalAsync(row.Name, drifted, merged.Compose, merged.Env, [], ct) : "own_changes";
    }
}
