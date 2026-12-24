using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Install;

// The install of an entry of a source of apps (decision 184): the same job as an install of the catalog (address through Caddy, the stack as version 1, the check, the start and the wait until the containers run), with the entry's own Compose text. What it adds: the
// address is decided before anything is made (the app's origin goes to the hub), the sign-in client is asked from the hub before the first start (and taken back by a failure and by an uninstall), and the settings the entry declares are filled and sealed.
public sealed partial class InstallDesk
{
    /// <summary>What can be refused before the job starts: a required input that is missing or a value that cannot be written, and an entry that signs in through the hub when the hub is not linked.</summary>
    private async Task<Error?> SourceStartProblemAsync(StoredEntry stored, InstallRequest request, CancellationToken ct)
    {
        if (StoreEntryRules.Read(stored.FieldsJson) is not { } fields) return Error.Conflict("entry_unfit", "The entry cannot be installed.");
        var (missing, unknown, invalid) = StoreEntryRules.Check(fields, request.Variables);
        if (missing.Count + unknown.Count + invalid.Count > 0)
        {
            var v = new Validator();
            foreach (var k in missing) v.Fail("var_" + k, Validator.Required);
            foreach (var k in unknown.Concat(invalid)) v.Fail("var_" + k, Validator.NotValid);
            return v.Error;
        }
        if (fields.WantsOidc && !await HubLinkedAsync(ct)) return Error.Conflict("needs_hub_link", "This app signs in through the hub: connect this app to the hub (Settings, Connect) and give it the install right.");
        return null;
    }

    private async Task<bool> HubLinkedAsync(CancellationToken ct)
    {
        try { return (await hubKeys.GetAsync(ct)).Complete; }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or System.Text.Json.JsonException) { return false; }
    }

    private async Task<string?> HubOriginAsync(CancellationToken ct)
    {
        try { return StoreEntryRules.OriginOf((await hubKeys.GetAsync(ct)).Url); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or System.Text.Json.JsonException) { return null; }
    }

    private void Skip(Job job, string key)
    {
        lock (job.Gate) job.Steps = [.. job.Steps.Select(s => s.Key == key ? s with { State = StepState.Skipped } : s)];
        Tell(job);
    }

    /// <summary>The entry as the address step reads an app of the catalog: the service and port the proxy points at, reached from the home network unless asked otherwise.</summary>
    private static CatalogInstall Synthetic(string app, StoredEntry stored, EntryFields fields) =>
        new(app, stored.Name, "", stored.Compose, fields.UiService ?? "", fields.UiPort ?? 0, false, "home", false, []);

    /// <summary>The warnings of the check without the <c>secret_env</c> of a value this job made itself (decision 189): a generated setting, the hub's client secret and notice token are in the sealed env the job wrote, so they are no finding for the person; a secret typed into the file stays one.</summary>
    internal static List<Finding> Unmade(IEnumerable<Finding> warnings, string env)
    {
        var own = EnvFile.Parse(env).Vars.Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
        return [.. warnings.Where(w => !(w.Rule == "secret_env" && own.Contains(w.Where[(w.Where.LastIndexOf(':') + 1)..])))];
    }

    private static IReadOnlyDictionary<string, string> KeptOf(string env)
    {
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in EnvFile.Parse(env).Vars) kept[v.Name] = v.Value;
        return kept;
    }

    private async Task<StoredEntry> ReadEntryAsync(string app, CancellationToken ct)
    {
        await using var look = await SqlTx.BeginAsync(db, ct);
        return await sources.EntryAsync(look, app, ct) ?? throw new InstallFailure("not_found");
    }

    /// <summary>Asks the hub for the sign-in client of the app, for exactly the address the app gets. Nothing is made before it and the hub keeps nothing when it refuses.</summary>
    private async Task<OidcValues> AskOidcAsync(Job job, EntryFields fields, Undo undo, CancellationToken stop)
    {
        if (job.Host is null) throw new InstallFailure(await caddy.ConnectedAsync(stop) ? "needs_address" : "caddy_not_connected");
        var got = await hubClient.OidcClientAsync(job.App, job.Host, fields.Paths.Callback, fields.Paths.SignedOut, fields.Paths.Backchannel, false, stop);
        if (!got.Ok) throw new InstallFailure(got.Error!.Code);
        undo.OidcMade = true;
        // the secret and the notice token come once: a client the hub already holds answers null, and with no stored secret the one way on is a new secret (asked once)
        if (Incomplete(got.Value!))
        {
            got = await hubClient.OidcClientAsync(job.App, job.Host, fields.Paths.Callback, fields.Paths.SignedOut, fields.Paths.Backchannel, true, stop);
            if (!got.Ok) throw new InstallFailure(got.Error!.Code);
            if (Incomplete(got.Value!)) throw new InstallFailure("hub_bad_answer");
        }
        return ValuesOf(got.Value!);
    }

    private static bool Incomplete(OidcClientAnswer a) => a.ClientSecret is null || a.NotifyUrl is not null && a.NotifyToken is null;

    private static OidcValues ValuesOf(OidcClientAnswer a) => new(a.Authority, a.InternalUrl, a.ClientId, a.ClientSecret!, a.NotifyUrl, a.NotifyToken);

    /// <summary>The entry of a stack installed from a source, as the address step reads an app; null when the stack has none or its entry has no ui.</summary>
    private async Task<CatalogInstall?> ForeignEntryAsync(string app, CancellationToken ct)
    {
        StoredEntry? stored;
        try { await using var look = await SqlTx.BeginAsync(db, ct); stored = await sources.EntryAsync(look, app, ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { return null; }
        return stored is not null && StoreEntryRules.Read(stored.FieldsJson) is { UiService: not null, UiPort: not null } fields ? Synthetic(app, stored, fields) : null;
    }

    /// <summary>
    /// After a foreign app's address moved (decision 186): the hub is asked for the client again with the new origin and <c>rotate</c> (a new secret and notice token), the new values are sealed in the next version and rolled out. Only a stack that holds a client is
    /// touched. When the hub refuses the move stands and the job notes <c>sign_in_not_moved:&lt;code&gt;</c>.
    /// </summary>
    private async Task MoveSignInAsync(Job job, CancellationToken stop)
    {
        var app = job.App;
        try
        {
            StackRow row;
            StackVersion running;
            StoredEntry? stored;
            await drift.CheckAsync(job.Actor, app, stop);                    // (decision 213) the settings and the version come from what runs
            await using (var tx = await SqlTx.BeginAsync(db, stop))
            {
                if (await stacks.FindAsync(tx, app, stop) is not { Kind: "foreign", CurrentVersion: { } now } found) return;
                row = found;
                running = await stacks.VersionAsync(tx, row.Id, now, stop) ?? throw new InstallFailure("not_installed");
                stored = await sources.EntryAsync(tx, app, stop);
            }
            var kept = KeptOf(running.Env);
            if (stored is null || StoreEntryRules.Read(stored.FieldsJson) is not { WantsOidc: true } fields || StoreEntryRules.KeptOidc(kept) is null || job.Host is null) return;
            var got = await hubClient.OidcClientAsync(app, job.Host, fields.Paths.Callback, fields.Paths.SignedOut, fields.Paths.Backchannel, true, stop);
            if (!got.Ok || Incomplete(got.Value!)) { lock (job.Gate) job.Warnings.Add("sign_in_not_moved:" + (got.Ok ? "hub_bad_answer" : got.Error!.Code)); return; }
            var oidc = ValuesOf(got.Value!);
            var hubOrigin = await HubOriginAsync(stop) ?? StoreEntryRules.OriginOf(oidc.Authority);
            var (env, uiNames) = StoreEntryRules.Env(fields, null, kept, job.Host, hubOrigin, oidc);
            var compose = fields.UiService is not null ? StoreEntryRules.Compose(stored.Compose, fields.UiService, uiNames) : stored.Compose;
            if (compose is null) { lock (job.Gate) job.Warnings.Add("sign_in_not_moved:entry_unfit"); return; }
            var saved = await deploy.SaveAsync(job.Actor, job.Client, app, compose, env, "address moved: sign-in client renewed", row.CurrentVersion, false, "app.address", stop, wait: true, again: true);
            if (!saved.Ok) lock (job.Gate) job.Warnings.Add("sign_in_not_moved:" + saved.Error!.Code);
            else if (saved.Value.DeployError is { } failure) lock (job.Gate) job.Warnings.Add("sign_in_not_moved:" + failure);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is InstallFailure or NpgsqlException or InvalidOperationException)
        {
            log.LogWarning(e, "The sign-in client could not be moved with the address");
            lock (job.Gate) job.Warnings.Add("sign_in_not_moved:failed");
        }
    }

    private async Task RunSourceInstallAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var (app, actor) = (job.App, job.Actor);
        var undo = new Undo();
        long? whole = await jobHistory.BeginAsync(actor, "app.install", app, null);
        try
        {
            if (job.Request.TakeLeftover)
            {
                var dropped = await deploy.ReplaceLeftoverAsync(actor, job.Client, app, false, stop);
                if (!dropped.Ok) throw new InstallFailure(dropped.Error!.Code == "has_containers" ? "exists" : dropped.Error.Code);
            }
            await BeginAsync(job, "entry");
            var stored = await ReadEntryAsync(app, stop);
            job.Entry = stored;
            var fields = StoreEntryRules.Read(stored.FieldsJson) ?? throw new InstallFailure("entry_unfit");
            var hasUi = fields.UiService is not null && fields.UiPort is not null;
            var entry = Synthetic(app, stored, fields);

            // the address first: the app's origin goes to the hub and into the app's settings
            if (hasUi && job.Host is null && job.Reach != "none" && await caddy.ConnectedAsync(stop))
            {
                var proposal = await caddy.ProposalAsync(app, stop, InstallRules.Upstream(app, entry), null);
                if (proposal.Ok)
                {
                    job.Proposal = proposal.Value;
                    if (job.Request.AutoAddress) job.Host = proposal.Value.Host;
                    else await WaitAsync(job, Open(job, new InstallQuestion("address", proposal.Value.Host, proposal.Value.Label, [])), stop);
                }
                else lock (job.Gate) job.Warnings.Add(proposal.Error!.Code);
            }
            if (job.Reach == "none") job.Host = null;
            if (job.Host is not null) job.Request = job.Request with { Host = job.Host };               // the route is made for this name and no other

            // what the file needs a person's yes for is known before anything is made
            var preview = StoreEntryRules.Env(fields, job.Request.Variables, new Dictionary<string, string>(), job.Host, null, fields.WantsOidc ? new OidcValues("https://hub.invalid", null, "x", "x", null, null) : null);
            var earlyCompose = hasUi ? StoreEntryRules.Compose(stored.Compose, fields.UiService!, preview.UiNames) ?? throw new InstallFailure("entry_unfit") : stored.Compose;
            IReadOnlyList<StackException> grants = [];
            if (stored.State == "needs_grant")
            {
                var early = await deploy.CheckTextAsync(app, earlyCompose, preview.Env, stop);
                if (!early.Ok) throw new InstallFailure(early.Error!.Code);
                grants = [.. early.Value.Check.Refusals.Where(r => r.Needs is not null).Select(r => r.Needs!).Distinct()];
            }
            await EndAsync(job, "entry", stored.Source);
            if (grants.Count > 0 && !job.AllowExceptions && !await WaitAsync(job, Open(job, new InstallQuestion("exceptions", null, null, grants)), stop)) throw new InstallFailure("not_confirmed");

            OidcValues? oidc = null;
            var hubOrigin = await HubOriginAsync(stop);
            if (fields.WantsOidc)
            {
                await BeginAsync(job, "oidc");
                oidc = await AskOidcAsync(job, fields, undo, stop);
                hubOrigin ??= StoreEntryRules.OriginOf(oidc.Authority);
                await EndAsync(job, "oidc", "");
            }
            else Skip(job, "oidc");

            var (env, uiNames) = StoreEntryRules.Env(fields, job.Request.Variables, new Dictionary<string, string>(), job.Host, hubOrigin, oidc);
            job.Request = job.Request with { Variables = null };                                          // what the person typed leaves this job's memory
            var composeText = hasUi ? StoreEntryRules.Compose(stored.Compose, fields.UiService!, uiNames) ?? throw new InstallFailure("entry_unfit") : stored.Compose;

            await BeginAsync(job, "stack");
            await WriteSourceStackAsync(job, stored, composeText, env, job.AllowExceptions ? grants : [], undo);
            await EndAsync(job, "stack", "v1");

            await BeginAsync(job, "check");
            var check = await deploy.CheckTextAsync(app, composeText, env, stop);
            if (!check.Ok) throw new InstallFailure(check.Error!.Code);
            var (result, _) = check.Value;
            var seen = Unmade(result.Warnings, env);
            lock (job.Gate) job.Warnings.AddRange(seen.Take(10).Select(w => w.Code));
            if (!result.Ok) throw new InstallFailure("unsafe_compose");
            await EndAsync(job, "check", seen.Count == 0 ? "" : seen.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

            await BeginAsync(job, "start");
            undo.Started = true;
            var rolled = await deploy.UpdateAsync(actor, job.Client, app, 1, false, stop, wait: true, install: true);
            if (!rolled.Ok) throw new InstallFailure(rolled.Error!.Code);
            await EndAsync(job, "start", "");

            if (hasUi) await AddressStepAsync(job, entry, stop); else Skip(job, "address");
            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailAsync(job, "unreachable", undo); }
        catch (InstallFailure f) { await FailAsync(job, f.Code, undo); }
        catch (Exception e)
        {
            log.LogWarning(e, "An install of an entry of a source failed");
            await FailAsync(job, "failed", undo);
        }
        finally { await Closing(job, whole); }
    }

    private async Task WriteSourceStackAsync(Job job, StoredEntry stored, string composeText, string env, IReadOnlyList<StackException> grants, Undo undo)
    {
        var actor = job.Actor;
        var who = actor.Id.Length > 64 ? actor.Id[..64] : actor.Id;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            var id = await stacks.CreateAsync(tx, new NewStack(job.App, "foreign", null, null), CancellationToken.None);
            await stacks.AddVersionAsync(tx, id, new NewVersion(composeText, env, "install from " + stored.Source, "person", who, actor.Chat), CancellationToken.None);
            await stacks.SetSourceAsync(tx, id, stored.SourceId, stored.Source, CancellationToken.None);
            foreach (var x in grants) await exceptions.AddAsync(tx, Ids.New(), job.App, x, who, time.GetUtcNow(), "install", CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
            undo.StackMade = true;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { throw new InstallFailure("exists"); }
    }

    /// <summary>
    /// A reinstall of an app of a source: the entry's current file becomes the next version, with the settings of the version that runs (a secret, the app's key and the sign-in client stay as they are: the hub is asked again only when the app has no client). Nothing is
    /// deleted; a failed roll-out leaves the new version saved and says why.
    /// </summary>
    private async Task RunSourceReinstallAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var (app, actor) = (job.App, job.Actor);
        var undo = new Undo();
        long? whole = await jobHistory.BeginAsync(actor, "app.install", app, null);
        try
        {
            await BeginAsync(job, "entry");
            var stored = await ReadEntryAsync(app, stop);
            job.Entry = stored;
            var fields = StoreEntryRules.Read(stored.FieldsJson) ?? throw new InstallFailure("entry_unfit");
            var hasUi = fields.UiService is not null && fields.UiPort is not null;
            StackRow row;
            StackVersion running;
            var drifted = await drift.CheckAsync(actor, app, stop);          // (decision 213) as the catalog's reinstall does
            await using (var tx = await SqlTx.BeginAsync(db, stop))
            {
                row = await stacks.FindAsync(tx, app, stop) ?? throw new InstallFailure("not_installed");
                running = row.CurrentVersion is { } now ? await stacks.VersionAsync(tx, row.Id, now, stop) ?? throw new InstallFailure("not_installed") : throw new InstallFailure("not_installed");
            }
            var kept = KeptOf(running.Env);
            if (StoreEntryRules.Check(fields, null, kept).Missing.Count > 0) throw new InstallFailure("needs_input");
            job.Host = job.Request.Host ?? row.Address;
            await EndAsync(job, "entry", stored.Source);

            // (decision 226) what a person or a tool changed is known before anything is asked or written: the recipe as it would be with the sign-in client the app has
            var origin = await HubOriginAsync(stop);
            (string Compose, string Env) Recipe(OidcValues? client)
            {
                var (text, names) = StoreEntryRules.Env(fields, null, kept, job.Host, origin ?? (client is null ? null : StoreEntryRules.OriginOf(client.Authority)), client);
                return (hasUi ? StoreEntryRules.Compose(stored.Compose, fields.UiService!, names) ?? throw new InstallFailure("entry_unfit") : stored.Compose, text);
            }
            var first = Recipe(fields.WantsOidc ? StoreEntryRules.KeptOidc(kept) : null);
            await JudgeRunsAsync(job, drifted, await SameImagesAsync(app, first.Compose, stop));
            await KeepOwnAsync(job, row, running, new FileSet(first.Compose, first.Env), stop, say: false);

            var oidc = StoreEntryRules.KeptOidc(kept);
            if (fields.WantsOidc && oidc is null)
            {
                await BeginAsync(job, "oidc");
                oidc = await AskOidcAsync(job, fields, undo, stop);
                await EndAsync(job, "oidc", "");
            }
            else Skip(job, "oidc");
            if (!fields.WantsOidc) oidc = null;
            var final = Recipe(oidc);
            var (merged, own) = await KeepOwnAsync(job, row, running, new FileSet(final.Compose, final.Env), stop);
            var (composeText, env) = (merged.Compose, merged.Env);

            await BeginAsync(job, "stack");
            var saved = await deploy.SaveAsync(actor, job.Client, app, composeText, env, "reinstall from " + stored.Source, row.CurrentVersion, false, "app.reinstall", stop, wait: true, again: true);
            if (!saved.Ok) throw new InstallFailure(saved.Error!.Code);
            undo.OidcMade = false;                                                                          // the version that holds the client is saved: the client stays
            await EndAsync(job, "stack", StackDetail(saved.Value.Version, own));
            await BeginAsync(job, "start");
            if (saved.Value.DeployError is { } failure) { await PutBackAsync(job, row, saved.Value.Version, failure, stop); throw new InstallFailure(failure); }
            await EndAsync(job, "start", "");

            if (hasUi) await AddressStepAsync(job, Synthetic(app, stored, fields), stop); else Skip(job, "address");
            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailAsync(job, "unreachable", undo); }
        catch (InstallFailure f) { await FailAsync(job, f.Code, undo); }
        catch (Exception e)
        {
            log.LogWarning(e, "A reinstall of an entry of a source failed");
            await FailAsync(job, "failed", undo);
        }
        finally { await Closing(job, whole); }
    }
}
