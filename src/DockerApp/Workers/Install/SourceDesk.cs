using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Install;

/// <summary>What a fetch came to: the state of the source (<c>ok</c> or <c>error</c>), the fixed word of the error, the files read and the entries listed.</summary>
public sealed record SourceFetched(Guid Id, string State, string? Error, int Files, int Listed);

/// <summary>
/// The sources of apps (decision 182): adds one, fetches it (on add, on demand, daily), reads every file's <c>x-matos</c> block, asks <see cref="ComposeCheck"/> about its Compose file, and stores what each file came to. One fetch at a time. A failed fetch keeps the
/// entries of the last good one and says why on the source. Nothing here installs: an entry is only listed. The token is opened only to be sent to the host of the source's address, and is in no answer, no history line and no log.
/// </summary>
public sealed class SourceDesk(SourceStore store, SourceFetcher fetcher, ISourceResolver resolver, DeployDesk deploy, CatalogFile catalog, HistoryLog history, NpgsqlDataSource db, TimeProvider time, ILogger<SourceDesk> log)
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(24);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Result<SourceRow>> AddAsync(Actor actor, SourceInput input, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? "";
        var url = SourceRules.NormalUrl(input.Url);
        var branch = string.IsNullOrWhiteSpace(input.Branch) ? "main" : input.Branch.Trim();
        var folder = (input.Folder ?? "").Trim().Trim('/');
        var token = string.IsNullOrWhiteSpace(input.Token) ? null : input.Token.Trim();
        var v = new Validator();
        if (name.Length is < 1 or > 50 || name.Any(char.IsControl)) v.Fail("name", Validator.NotValid);
        if (url is null) v.Fail("url", Validator.NotValid);
        if (!SourceRules.IsBranch(branch)) v.Fail("branch", Validator.NotValid);
        if (!SourceRules.IsFolder(folder)) v.Fail("folder", Validator.NotValid);
        if (token is { } t && (t.Length > 500 || t.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))) v.Fail("token", Validator.NotValid);
        if (v.Error is { } invalid) return invalid;
        if ((await SourceAddresses.VetAsync(resolver, new Uri(url!).Host, ct)).Error == SourceAddresses.NotAllowed) return Error.Invalid(SourceAddresses.NotAllowed, "That address is on this machine or a private network; only public forges are accepted.");
        Guid id;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await store.CountAsync(tx, ct) >= SourceRules.MaxSources) return Error.Conflict("too_many_sources", "There are as many sources as are allowed.");
            if (await store.TakenAsync(tx, name, url!, branch, folder, ct)) return Error.Conflict("source_exists", "A source of that name or place exists.");
            id = await store.InsertAsync(tx, name, url!, branch, folder, token, actor.Id, ct);
            await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "source.add", null, name, "ok"), ct);
            await tx.CommitAsync(ct);
        }
        await FetchAsync(id, ct);
        return await FindAsync(id, ct) is { } row ? row : Error.NotFound();
    }

    public async Task<SourceRow?> FindAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return (await store.ListAsync(tx, ct)).Sources.FirstOrDefault(s => s.Id == id);
    }

    public async Task<Result<None>> RemoveAsync(Actor actor, Guid id, bool confirm, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        if (await store.AccessAsync(tx, id, ct) is not { } source) return Error.NotFound();
        if (await store.InstalledFromAsync(tx, id, ct) > 0 && !confirm) return Error.Conflict("confirm_needed", "Apps installed from this source stay; confirm to remove the source.");
        await store.DeleteAsync(tx, id, ct);
        await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "source.remove", null, source.Name, "ok"), ct);
        await tx.CommitAsync(ct);
        return default(None);
    }

    /// <summary>The daily look: every source not fetched for a day. A fault of one source is logged and does not stop the others.</summary>
    public async Task FetchDueAsync(CancellationToken ct)
    {
        List<Guid> due;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) due = await store.DueAsync(tx, time.GetUtcNow() - Every, ct);
        foreach (var id in due)
        {
            try { await FetchAsync(id, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A source could not be fetched"); }
        }
    }

    public async Task<Result<SourceFetched>> FetchAsync(Guid id, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            SourceAccess source;
            HashSet<string> taken;
            await using (var tx = await SqlTx.BeginAsync(db, ct))
            {
                source = await store.AccessAsync(tx, id, ct) ?? default!;
                taken = await store.IdsOfEarlierSourcesAsync(tx, id, ct);
            }
            if (source is null) return Error.NotFound();
            var got = await fetcher.FetchAsync(source.Url, source.Branch, source.Folder, source.Token, ct);
            if (got.Error is { } failed) { await Result(id, "error", "fetch: " + failed, null, ct); return new SourceFetched(id, "error", failed, 0, 0); }

            using var images = got.Images;                       // the reader of this fetch's images: the archive or the GitHub folder, the vetted client; gone with the fetch
            var data = catalog.Read();
            var own = new HashSet<string>(data.Versions.Select(x => x.AppId).Concat(data.Installs.Select(x => x.AppId)).Concat(CatalogData.FallbackSystemApps), StringComparer.Ordinal);
            var rows = new List<NewEntry>();
            var waiting = new List<(int At, Task<(IReadOnlyList<NewAsset> Assets, string? Note)> Pictures)>();
            foreach (var (file, fallback) in SourceFetcher.Entries(got.Files))
            {
                ct.ThrowIfCancellationRequested();
                if (file.Text is null) { rows.Add(Bad(file.Path, null, "file: " + file.Error)); continue; }
                var (row, pictures) = await ReadAsync(file, fallback, own, images, taken, ct);
                if (pictures is not null) waiting.Add((rows.Count, pictures));
                rows.Add(row);
            }
            foreach (var (at, pictures) in waiting)
            {
                var (assets, imageNote) = await pictures;
                var note = rows[at].Error;
                rows[at] = rows[at] with { Assets = assets, Error = imageNote is null ? note : note is null ? imageNote : note + "; " + imageNote };
            }
            rows.RemoveAll(r => r.State == "skip");
            await Result(id, "ok", null, rows, ct);
            return new SourceFetched(id, "ok", null, rows.Count, rows.Count(r => r.State != "error"));
        }
        finally { _gate.Release(); }
    }

    private async Task<(NewEntry Row, Task<(IReadOnlyList<NewAsset> Assets, string? Note)>? Pictures)> ReadAsync(SourceFile file, string fallback, IReadOnlySet<string> own, SourceFetcher.ImageReader? images, ISet<string> taken, CancellationToken ct)
    {
        var read = SourceEntryParser.Read(file.Text!, fallback.Length == 0 ? null : fallback, own);
        if (!read.IsEntry) return (file.Path.EndsWith("matos.yml", StringComparison.OrdinalIgnoreCase) ? Bad(file.Path, null, "file: no x-matos block") : new NewEntry(file.Path, null, null, null, null, null, null, null, "", "{}", "skip", null), null);
        if (read.Entry is not { } e) return (Bad(file.Path, read.Id, string.Join("; ", read.Errors)), null);
        if (deploy.Refuse(e.Id) is not null) return (Bad(file.Path, e.Id, "id: a name kept for the machine"), null);
        var check = await deploy.CheckTextAsync(e.Id, file.Text!, "", ct, machine: false);      // a listed entry is judged by its file; what the machine has is looked at when it is installed
        if (!check.Ok) return (Bad(file.Path, e.Id, "compose: " + (check.Error!.Code is "unavailable" or "timeout" ? "the check is not available now" : "Docker Compose cannot read the file")), null);
        var refusals = check.Value.Check.Refusals;
        var state = "ok"; string? note = null;
        if (refusals.Count > 0)
        {
            // what the owner may grant is listed with that word; anything else the check refuses is an error of the file
            if (refusals.Any(r => r.Needs is null)) return (Bad(file.Path, e.Id, "compose: " + string.Join(", ", refusals.Where(r => r.Needs is null).Take(4).Select(r => r.Code))), null);
            state = "needs_grant"; note = "needs the owner's grant: " + string.Join(", ", refusals.Take(4).Select(r => r.Code));
        }
        // an entry that loses "the first of its id" is not listed, so nothing is asked for its images (ids of earlier sources, and of earlier files of this one, are in <paramref name="taken"/>)
        var pictures = taken.Add(e.Id) ? ImagesAsync(file.Path, e, images, log, ct) : null;
        return (new NewEntry(file.Path, e.Id, e.Name, e.Tagline, e.Description, e.Category, e.IconUrl, e.Homepage, file.Text!, e.FieldsJson, state, note, []), pictures);
    }

    /// <summary>
    /// The icon and up to six screenshots of an entry (decision 197), read now and never when the store asks. An image is kept only when it is at most 256 KB and its first bytes say PNG, WebP or JPEG; one that is refused (or cannot be read) is named in the note of the entry
    /// by a fixed word, and the entry stays listed. The screenshots that are kept are numbered from 0 in their order.
    /// </summary>
    private static async Task<(IReadOnlyList<NewAsset> Assets, string? Note)> ImagesAsync(string file, ParsedEntry e, SourceFetcher.ImageReader? images, ILogger log, CancellationToken ct)
    {
        if (images is null) return ([], null);
        var shots = new List<(string Src, string? Caption)>();
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(e.FieldsJson) is System.Text.Json.Nodes.JsonObject o && o["screenshots"] is System.Text.Json.Nodes.JsonArray list)
                foreach (var item in list)
                    if (item is System.Text.Json.Nodes.JsonObject m && m["src"] is System.Text.Json.Nodes.JsonValue sv && sv.TryGetValue<string>(out var src))
                        shots.Add((src, m["caption"] is System.Text.Json.Nodes.JsonValue cv && cv.TryGetValue<string>(out var cap) ? cap : null));
        }
        catch (System.Text.Json.JsonException x) { log.LogWarning("The screenshots of the entry {App} of a source cannot be read: {Reason}", e.Id, x.GetType().Name); }
        // all are asked for at once (the reader reads four at a time) and taken in their order
        var icon = e.IconUrl is { } from ? images.ReadAsync(file, from, ct) : null;
        var reads = shots.Take(SourceImages.MaxShots).Select(x => (x.Caption, Read: images.ReadAsync(file, x.Src, ct))).ToList();
        var kept = new List<NewAsset>();
        var refused = new List<string>();
        async Task<bool> TakeAsync(string kind, int index, string label, Task<(byte[]? Bytes, string? Error)> read, string? caption)
        {
            var got = await read;
            var (asset, why) = got.Bytes is null ? (null, got.Error ?? "unreachable") : await SourceImages.AcceptAsync(kind, index, got.Bytes, caption, ct);
            if (asset is not null) kept.Add(asset); else refused.Add(label + " refused (" + why + ")");
            return asset is not null;
        }
        if (icon is not null) await TakeAsync(SourceImages.Icon, 0, "icon", icon, null);
        var next = 0;
        for (var i = 0; i < reads.Count; i++)
            if (await TakeAsync(SourceImages.Shot, next, "screenshot " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), reads[i].Read, reads[i].Caption)) next++;
        if (shots.Count > SourceImages.MaxShots) refused.Add("only the first " + SourceImages.MaxShots + " screenshots are kept");
        return (kept, refused.Count == 0 ? null : "images: " + string.Join(", ", refused.Take(4)));
    }

    private static NewEntry Bad(string path, string? id, string error) => new(path, id, null, null, null, null, null, null, "", "{}", "error", error);

    private async Task Result(Guid id, string state, string? error, IReadOnlyList<NewEntry>? rows, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        if (rows is not null) await store.ReplaceEntriesAsync(tx, id, rows, ct);
        await store.SetResultAsync(tx, id, state, error, time.GetUtcNow(), ct);
        await tx.CommitAsync(ct);
    }
}
