using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Npgsql;

namespace Base.Paperless;

// The services of the Paperless reader (decision 916). Every statement names the caller (DATA-03); the token is in no answer, no log and no audit row, and neither the token nor the address is ever an input or an answer of a tool.
// The services that call the Paperless are Op.Execute: a call to another server must not sit inside an open transaction or hold a connection of the request, so they are exempt from the trip budget (PERF-01) and own their statements.

/// <summary>A document the reader gave up on: its title and the code of why.</summary>
public sealed record PaperlessFailure(long DocumentId, string Title, string Code);

/// <summary>
/// The search of one kind: what is looked for, whether it is on, the last run (when, how many it took, its code), how many documents were seen (<paramref name="Seen"/>) and taken (<paramref name="Taken"/>), whether a run is going on and what failed.
/// </summary>
public sealed record PaperlessSearchState(string Kind, string TitleKey, bool Enabled, string Pattern, string Text, DateTimeOffset? LastRunAt, int LastNew, string? LastError, bool Running, int Seen, int Taken, IReadOnlyList<PaperlessFailure> Failures);

/// <summary>What a person sees of their reader. Never a token and never the address.</summary>
public sealed record PaperlessState(bool AddressSet, bool Connected, bool TokenNeeded, int IntervalMinutes, IReadOnlyList<PaperlessSearchState> Searches);

/// <summary>Read state: whether an address is set and the person is connected, and each kind with its search, counts and failures.</summary>
[Tool]
[ServiceEndpoint("GET", "/api/paperless")]
public sealed class ReadPaperlessState(PaperlessOptions options) : Service<None, PaperlessState>
{
    // the titles of the failed documents are text of the Paperless, so of strangers (decision 905)
    public override ServiceInfo Info => new(Op.Read, options.Permission) { ForeignText = true };

    protected override async ValueTask<Result<PaperlessState>> Run(Call<None> c)
    {
        var setup = (await c.Sql.QueryAsync("""
            select (select value::text from instance_settings where key = $2), (select value::text from instance_settings where key = $3),
                   (select base_url from paperless_connections where user_id = $1)
            """, static r => (Address: r.TextOrNull(0), Interval: r.TextOrNull(1), Base: r.TextOrNull(2)), c.Ct, c.UserId, PaperlessModule.AddressKey, PaperlessModule.IntervalKey))[0];
        var address = setup.Address is null ? null : System.Text.Json.JsonSerializer.Deserialize<string>(setup.Address);
        var rows = await c.Sql.QueryAsync("""
            select s.kind, s.enabled, s.type_pattern, s.text_filter, s.last_run_at, s.last_new, s.last_error, s.run_started is not null,
                   count(d.document_id)::int, count(d.document_id) filter (where d.state = 'taken')::int
            from paperless_searches s left join paperless_documents d on d.user_id = s.user_id and d.kind = s.kind
            where s.user_id = $1 group by s.user_id, s.kind
            """, static r => (Kind: r.GetString(0), Enabled: r.GetBoolean(1), Pattern: r.GetString(2), Text: r.GetString(3), LastRunAt: r.IsDBNull(4) ? (DateTimeOffset?)null : r.Time(4),
                LastNew: r.GetInt32(5), LastError: r.TextOrNull(6), Running: r.GetBoolean(7), Seen: r.GetInt32(8), Taken: r.GetInt32(9)), c.Ct, c.UserId);
        var failed = await c.Sql.QueryAsync("select kind, document_id, title, code from paperless_documents where user_id = $1 and state = 'failed' order by updated_at desc, document_id limit 50",
            static r => (Kind: r.GetString(0), Failure: new PaperlessFailure(r.GetInt64(1), r.GetString(2), r.TextOrNull(3) ?? PaperlessCodes.Failed)), c.Ct, c.UserId);

        var searches = options.Kinds.Select(k =>
        {
            var row = rows.FirstOrDefault(x => x.Kind == k.Id);
            var failures = failed.Where(f => f.Kind == k.Id).Select(f => f.Failure).ToList();
            return row.Kind is null
                ? new PaperlessSearchState(k.Id, k.TitleKey, false, k.DefaultTypePattern, k.DefaultText ?? "", null, 0, null, false, 0, 0, failures)
                : new PaperlessSearchState(k.Id, k.TitleKey, row.Enabled, row.Pattern, row.Text, row.LastRunAt, row.LastNew, row.LastError, row.Running, row.Seen, row.Taken, failures);
        }).ToList();
        var interval = setup.Interval is not null && int.TryParse(setup.Interval, out var minutes) ? minutes : PaperlessModule.DefaultIntervalMinutes;
        return new PaperlessState(!string.IsNullOrEmpty(address), setup.Base is not null, setup.Base is not null && setup.Base != address, interval, searches);
    }
}

/// <summary>The token of the person; empty or missing keeps the stored one.</summary>
public sealed record ConnectPaperlessInput(string? Token)
{
    public override string ToString() => "ConnectPaperlessInput { Token = *** }";
}

/// <summary>
/// Saves the connection: the connection is tested before anything is stored. No token keeps the stored one, but only for the address it was stored with. A connection to another address forgets the records and the places of the searches
/// (the ids of another Paperless mean nothing here).
/// </summary>
[NoTool("the connection holds a secret")]
[ServiceEndpoint("PUT", "/api/paperless")]
public sealed class ConnectPaperless(PaperlessOptions options, PaperlessStore store, IPaperlessSource source, TimeProvider time) : Service<ConnectPaperlessInput, None>
{
    private const int MaxToken = 200;

    public override ServiceInfo Info => new(Op.Execute, options.Permission) { Secret = true };

    protected override Error? Validate(ConnectPaperlessInput input)
    {
        var v = new Validator();
        var token = (input.Token ?? "").Trim();
        if (token.Length > MaxToken) v.Fail("token", Validator.TooLong);
        else if (token.Any(c => c is <= ' ' or > '~')) v.Fail("token", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<ConnectPaperlessInput> c)
    {
        var setup = await store.SetupAsync(c.Ct);
        if (setup.Address is null) return Error.Invalid(PaperlessCodes.NoAddress, "No address of a Paperless is set.");
        var existing = await store.ConnectionAsync(c.UserId, c.Ct);
        var token = (c.In.Token ?? "").Trim();
        if (token.Length == 0)
        {
            // no token: the stored one, for the address it was stored with
            if (existing is not { } old || old.BaseUrl != setup.Address.AbsoluteUri || store.Token(c.UserId, old.Token) is not { } kept) return Error.Invalid(PaperlessCodes.TokenRequired, "A token is needed for this address.");
            token = kept;
        }
        var tested = await source.TestAsync(new PaperlessTarget(setup.Address, token, setup.Networks), c.Ct);
        if (!tested.Ok) return tested.Error!;

        await using var tx = await SqlTx.BeginAsync(store.Data, c.Ct);
        // the connection first: a job that is writing a record holds this row, so what follows sees that record
        await tx.ExecAsync("""
            insert into paperless_connections (user_id, id, base_url, token_sealed, created_at) values ($1, $2, $3, $4, $5)
            on conflict (user_id) do update set id = excluded.id, base_url = excluded.base_url, token_sealed = excluded.token_sealed
            """, c.Ct, c.UserId, Guid.NewGuid(), setup.Address.AbsoluteUri, store.Seal(c.UserId, token), time.GetUtcNow());
        if (existing is { } before && before.BaseUrl != setup.Address.AbsoluteUri)
        {
            await tx.ExecAsync("delete from paperless_documents where user_id = $1", c.Ct, c.UserId);
            await tx.ExecAsync("update paperless_searches set cursor_modified = null, cursor_id = 0, cursor_types = '', run_started = null, run_horizon = null, run_id = null, last_new = 0 where user_id = $1", c.Ct, c.UserId);
        }
        await tx.ExecAsync("update paperless_searches set last_error = null, last_run_at = null where user_id = $1", c.Ct, c.UserId);
        await tx.CommitAsync(c.Ct);
        c.Wrote();
        return new None();
    }
}

public sealed record PaperlessTestAnswer(string? ServerVersion);

/// <summary>Tests the stored connection: one small request.</summary>
[NoTool("the connection holds a secret")]
[ServiceEndpoint("POST", "/api/paperless/test")]
public sealed class TestPaperless(PaperlessOptions options, PaperlessStore store, IPaperlessSource source) : Service<None, PaperlessTestAnswer>
{
    public override ServiceInfo Info => new(Op.Execute, options.Permission) { ReadsOnly = true };

    protected override async ValueTask<Result<PaperlessTestAnswer>> Run(Call<None> c)
    {
        var open = await store.OpenAsync(c.UserId, c.Ct);
        if (!open.Ok) return open.Error!;
        var tested = await source.TestAsync(open.Value.Target, c.Ct);
        return tested.Ok ? new PaperlessTestAnswer(tested.Value.ServerVersion) : tested.Error!;
    }
}

/// <summary>One search as it is saved: the switch and what it looks for. A missing pattern or text keeps the saved one (or the kind's default).</summary>
public sealed record SavePaperlessSearchInput(string? Kind, bool Enabled, string? Pattern = null, string? Text = null);

/// <summary>Saves the search of one kind. Another pattern or text looks at everything again; what was taken or rejected never comes again.</summary>
[NoTool("the person decides what is taken over")]
[ServiceEndpoint("PUT", "/api/paperless/search")]
public sealed class SavePaperlessSearch(PaperlessOptions options) : Service<SavePaperlessSearchInput, None>
{
    public override ServiceInfo Info => new(Op.Write, options.Permission);

    protected override Error? Validate(SavePaperlessSearchInput input)
    {
        var v = new Validator();
        if (options.Find(input.Kind) is null) v.Fail("kind", Validator.NotValid);
        if (input.Pattern is { } p && !PaperlessPatterns.Valid(p.Trim())) v.Fail("pattern", p.Trim().Length > PaperlessPatterns.MaxLength ? Validator.TooLong : Validator.NotValid);
        v.OptionalText("text", input.Text, 100);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<SavePaperlessSearchInput> c)
    {
        var kind = options.Find(c.In.Kind)!;
        var connected = await c.Tx.QueryAsync("select 1 from paperless_connections where user_id = $1", static r => r.GetInt32(0), c.Ct, c.UserId);
        if (connected.Count == 0) return Error.NotFound(PaperlessCodes.NotConnected, "There is no connection.");
        var old = await c.Tx.QueryAsync("select type_pattern, text_filter from paperless_searches where user_id = $1 and kind = $2", static r => (Pattern: r.GetString(0), Text: r.GetString(1)), c.Ct, c.UserId, kind.Id);
        var pattern = c.In.Pattern?.Trim() ?? (old.Count > 0 ? old[0].Pattern : kind.DefaultTypePattern);
        var text = c.In.Text?.Trim() ?? (old.Count > 0 ? old[0].Text : kind.DefaultText ?? "");
        // a search without a type and without a text would take every document
        if (c.In.Enabled && pattern.Length == 0 && text.Length == 0) return new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["pattern"] = Validator.Required });
        await c.Tx.ExecAsync("""
            insert into paperless_searches as s (user_id, kind, enabled, type_pattern, text_filter) values ($1, $2, $3, $4, $5)
            on conflict (user_id, kind) do update set enabled = excluded.enabled, type_pattern = excluded.type_pattern, text_filter = excluded.text_filter,
              cursor_modified = case when (s.type_pattern, s.text_filter) = (excluded.type_pattern, excluded.text_filter) then s.cursor_modified end,
              cursor_id = case when (s.type_pattern, s.text_filter) = (excluded.type_pattern, excluded.text_filter) then s.cursor_id else 0 end,
              run_started = case when (s.type_pattern, s.text_filter) = (excluded.type_pattern, excluded.text_filter) then s.run_started end,
              run_id = case when (s.type_pattern, s.text_filter) = (excluded.type_pattern, excluded.text_filter) then s.run_id end,
              last_error = null, last_run_at = null
            """, c.Ct, c.UserId, kind.Id, c.In.Enabled, pattern, text);
        return new None();
    }
}

/// <summary>What a search would find; an empty pattern or text means the saved one.</summary>
public sealed record PreviewPaperlessInput(string? Kind, string? Pattern = null, string? Text = null);

public sealed record PaperlessPreviewItem(long DocumentId, string Type, string Title, DateOnly? Created, bool AlreadyHere);

/// <summary>The first finds (<see cref="PreviewPaperless.Size"/>) and how many match in all.</summary>
public sealed record PaperlessPreview(IReadOnlyList<PaperlessPreviewItem> Items, int Count);

/// <summary>The first 10 finds of a search, so a person sees what would be taken over; nothing is stored.</summary>
[NoTool("the person looks before they switch a search on")]
[ServiceEndpoint("POST", "/api/paperless/preview")]
public sealed class PreviewPaperless(PaperlessOptions options, PaperlessStore store, IPaperlessSource source) : Service<PreviewPaperlessInput, PaperlessPreview>
{
    public const int Size = 10;

    public override ServiceInfo Info => new(Op.Execute, options.Permission) { ReadsOnly = true };

    protected override Error? Validate(PreviewPaperlessInput input)
    {
        var v = new Validator();
        if (options.Find(input.Kind) is null) v.Fail("kind", Validator.NotValid);
        if (input.Pattern is { } p && !PaperlessPatterns.Valid(p.Trim())) v.Fail("pattern", Validator.NotValid);
        v.OptionalText("text", input.Text, 100);
        return v.Error;
    }

    protected override async ValueTask<Result<PaperlessPreview>> Run(Call<PreviewPaperlessInput> c)
    {
        var kind = options.Find(c.In.Kind)!;
        var open = await store.OpenAsync(c.UserId, c.Ct);
        if (!open.Ok) return open.Error!;
        var target = open.Value.Target;
        var saved = await store.SearchAsync(c.UserId, kind.Id, c.Ct);
        var pattern = c.In.Pattern?.Trim() ?? saved?.Pattern ?? kind.DefaultTypePattern;
        var text = c.In.Text?.Trim() ?? saved?.Text ?? kind.DefaultText ?? "";
        if (pattern.Length == 0 && text.Length == 0) return new PaperlessPreview([], 0);
        var names = await source.NamesAsync(target, PaperlessNameKind.DocumentTypes, c.Ct);
        if (!names.Ok) return names.Error!;
        var types = PaperlessPatterns.Match(pattern, names.Value);
        if (!types.Ok) return types.Error!;
        if (pattern.Length > 0 && types.Value.Count == 0) return new PaperlessPreview([], 0);
        var page = await source.ListAsync(target, new PaperlessQuery(text.Length > 0 ? text : null, types.Value, PageSize: Size), 1, c.Ct);
        if (!page.Ok) return page.Error!;
        var here = await store.Data.QueryAsync("select document_id from paperless_documents where user_id = $1 and kind = $2 and state = 'taken' and document_id = any($3)", static r => r.GetInt64(0), c.Ct,
            c.UserId, kind.Id, page.Value.Items.Select(i => i.Id).ToArray());
        var name = names.Value.ToDictionary(n => n.Id, n => n.Name);
        return new PaperlessPreview([.. page.Value.Items.Take(Size).Select(i => new PaperlessPreviewItem(i.Id, i.DocumentType is { } t && name.TryGetValue(t, out var n) ? n : "", i.Title, i.Created, here.Contains(i.Id)))], page.Value.Count);
    }
}

/// <summary>Which search to fetch now; empty means every switched-on one.</summary>
public sealed record FetchPaperlessInput(string? Kind = null);

/// <summary>How many searches were queued.</summary>
public sealed record FetchPaperlessAnswer(int Queued);

/// <summary>Fetch now: runs the person's switched-on searches at once, whatever the interval says.</summary>
[Tool]
[ServiceEndpoint("POST", "/api/paperless/fetch")]
public sealed class FetchPaperlessNow(PaperlessOptions options, Jobs jobs) : Service<FetchPaperlessInput, FetchPaperlessAnswer>
{
    // it only reads the one Paperless the administrator named; nothing goes out (decision 904)
    public override ServiceInfo Info => new(Op.Write, options.Permission) { GoesOut = false };

    protected override Error? Validate(FetchPaperlessInput input) => input.Kind is null or "" || options.Find(input.Kind) is not null ? null : new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["kind"] = Validator.NotValid });

    protected override async ValueTask<Result<FetchPaperlessAnswer>> Run(Call<FetchPaperlessInput> c)
    {
        var rows = await c.Tx.QueryAsync("""
            select s.kind from paperless_searches s join paperless_connections p on p.user_id = s.user_id
            where s.user_id = $1 and s.enabled and ($2 = '' or s.kind = $2)
            """, static r => r.GetString(0), c.Ct, c.UserId, c.In.Kind ?? "");
        var kinds = rows.Where(k => options.Find(k) is not null).ToList();
        foreach (var kind in kinds) await PaperlessRunner.QueueAsync(jobs, c.Tx, c.UserId, kind, "now", 0, c.Ct);
        return new FetchPaperlessAnswer(kinds.Count);
    }
}

public sealed record RetryPaperlessInput(string? Kind, long DocumentId);

/// <summary>Asks for one document again: a failed one, or one that was taken or rejected.</summary>
[Tool]
[ServiceEndpoint("POST", "/api/paperless/retry")]
public sealed class RetryPaperlessDocument(PaperlessOptions options, Jobs jobs) : Service<RetryPaperlessInput, None>
{
    // it only reads the one Paperless the administrator named; nothing goes out (decision 904)
    public override ServiceInfo Info => new(Op.Write, options.Permission) { GoesOut = false };

    protected override Error? Validate(RetryPaperlessInput input) => options.Find(input.Kind) is not null ? null : new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["kind"] = Validator.NotValid });

    protected override async ValueTask<Result<None>> Run(Call<RetryPaperlessInput> c)
    {
        // updated_at in the past: it is taken also by a run that is already going on
        if (await c.Tx.ExecAsync("update paperless_documents set state = 'waiting', tries = 0, code = null, updated_at = to_timestamp(0) where user_id = $1 and kind = $2 and document_id = $3", c.Ct, c.UserId, c.In.Kind!, c.In.DocumentId) != 1)
            return Error.NotFound();
        var on = await c.Tx.QueryAsync("select 1 from paperless_searches where user_id = $1 and kind = $2 and enabled", static r => r.GetInt32(0), c.Ct, c.UserId, c.In.Kind!);
        // a search that is off runs nothing: the document would stand waiting and be seen nowhere (the refusal takes the change back)
        if (on.Count == 0) return Error.Conflict(PaperlessCodes.SearchOff, "The search is switched off.");
        await PaperlessRunner.QueueAsync(jobs, c.Tx, c.UserId, c.In.Kind!, "now", 0, c.Ct);
        return new None();
    }
}

/// <summary>Removes the token, the searches and the records of the person; what was taken stays.</summary>
[NoTool("removing a connection is the person's own step")]
[ServiceEndpoint("DELETE", "/api/paperless")]
public sealed class DisconnectPaperless(PaperlessOptions options) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Write, options.Permission) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        // the searches first: a job that is writing a record holds its row, so the delete of the records sees that record
        await c.Tx.ExecAsync("delete from paperless_searches where user_id = $1", c.Ct, c.UserId);
        await c.Tx.ExecAsync("delete from paperless_documents where user_id = $1", c.Ct, c.UserId);
        if (await c.Tx.ExecAsync("delete from paperless_connections where user_id = $1", c.Ct, c.UserId) != 1) return Error.NotFound(PaperlessCodes.NotConnected, "There is no connection.");
        return new None();
    }
}
