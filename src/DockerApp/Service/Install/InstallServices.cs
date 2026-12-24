using Base.Core;
using Base.Service;
using DockerApp.Caddy;
using DockerApp.Stacks;
using DockerApp.Deploy;
using Npgsql;
using Base.Data;

namespace DockerApp.Install;

// Slice 5, installing (decision 73). The person's side: the list of the catalog, the confirm page's plan, the start, the answers, the progress, the removal. The door of JulOS's store is in DoorServices; both start the same InstallDesk.
// A model has the same acts as tools since decision 167 (install_app, reinstall_app, uninstall_app, connect_app, set_stack_address, install_status, below the person's services): a tool call is the act (since decision 209 install_app, reinstall_app, connect_app and answer_install take only the owner's own catalog and an address at home; install_app_from_source, set_stack_address and set_stack_reach ask the person); what stays a person's is the yes to the exceptions
// an entry names, and deleting data needs the tool's own confirm.

internal static class InstallChecks
{
    public static Error? App(string? app) => StackNames.IsValid(app) ? null : Error.Invalid("invalid", "That is not an app name.");

    public static Error? Job(string? id) => id is { Length: 32 } && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();

    public static Error? Reach(string? reach, bool allowNone = false) => reach is null or "home" or "internet" || allowNone && reach == "none" ? null : Error.Invalid("invalid", "That is not a way to be reached.");

    public static Error? Host(string? host) => host is null or "" || InstallRules.IsHost(host) ? null : Error.Invalid("invalid", "That is not a host name.");
}

/// <summary>The apps of the catalog that can be installed, with the version an install would take, whether they run here and what stops an install now. Names and codes only.</summary>
[Tool(Main = true)]
public sealed class ReadCatalogApps(InstallDesk desk, StackStore stacks, CaddyKeyStore keys, SourceStore sources) : Service<None, CatalogList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override async ValueTask<Result<CatalogList>> Run(Call<None> c)
    {
        var installed = (await stacks.ListAsync(c.Sql, c.Ct)).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        return desk.List(installed, await keys.IsSetAsync(c.Sql, c.Ct), null, await sources.ListedAsync(c.Sql, c.Ct), await stacks.SourcedAsync(c.Sql, c.Ct), await stacks.CurrentComposesAsync(c.Sql, c.Ct));
    }
}

/// <summary>
/// What the confirm page of an app shows: the entry, the exceptions it names, and Caddy's proposal for the address (a call to Caddy; without a connection or without an answer the page shows no proposal and says why). Changes nothing, so it is a read, and a model
/// reads it as a person reads the confirm page before an install (slice 4b).
/// </summary>
[Tool]
public sealed class ReadInstallPlan(InstallDesk desk, CatalogFile catalog, StackStore stacks, CaddyKeyStore keys, CaddyClient caddy, NpgsqlDataSource db, SourceStore sources, Base.Web.HubKeyStore hubKeys) : Service<AppName, InstallPlan>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<InstallPlan>> Run(Call<AppName> c)
    {
        var data = catalog.Read();
        var entry = data.State == DockerApp.Machine.CatalogState.Ok ? data.InstallOf(c.In.App) : null;
        bool installed, connected;
        StoredEntry? stored = null;
        IReadOnlyList<ForeignEntry> listed = [];
        IReadOnlyDictionary<string, string> sourced = new Dictionary<string, string>();
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
        {
            installed = await stacks.FindAsync(tx, c.In.App, c.Ct) is not null;
            connected = await keys.IsSetAsync(tx, c.Ct);
            if (entry is null) { stored = await sources.EntryAsync(tx, c.In.App, c.Ct); listed = await sources.ListedAsync(tx, c.Ct); sourced = await stacks.SourcedAsync(tx, c.Ct); }
        }
        if (entry is null && stored is null) return data.State != DockerApp.Machine.CatalogState.Ok ? Error.Conflict("catalog_unavailable", "The catalog cannot be read.") : Error.NotFound();
        var list = desk.List(installed ? new HashSet<string> { c.In.App } : [], connected, null, listed, sourced);
        var app = list.Apps.First(a => a.Id == c.In.App);
        string? host = null, label = null, domain = null, code = connected ? null : "caddy_not_connected";
        if (connected)
        {
            var proposal = await caddy.ProposalAsync(c.In.App, c.Ct);
            if (proposal.Ok) (host, label, domain) = (proposal.Value.Host, proposal.Value.Label, proposal.Value.Domain);
            else code = proposal.Error!.Code;
        }
        if (entry is null)
        {
            var fields = StoreEntryRules.Read(stored!.FieldsJson);
            var linked = false;
            try { linked = (await hubKeys.GetAsync(c.Ct)).Complete; } catch (Exception e) when (e is NpgsqlException or InvalidOperationException or System.Text.Json.JsonException) { }
            return new InstallPlan(app, [], host, label, domain, connected, code, list.DatabaseConfigured, fields?.Asked ?? [], fields is { WantsOidc: true } && !linked);
        }
        return new InstallPlan(app, entry.Exceptions, host, label, domain, connected, code, list.DatabaseConfigured);
    }
}

/// <summary>
/// A person starts an install from the confirm page: the name of the address (the label may be changed), whether it is reached from the home network or the internet, Caddy's sign-in only for the internet, and the yes to the exceptions the entry names.
/// The answer is the id of the job; its page shows the progress. Not a tool: the exceptions are only ever a person's yes.
/// </summary>
[NoTool("a model has install_app, which starts the same job with the address taken from Caddy and no yes to exceptions (decision 167)")]
public sealed class StartInstall(InstallDesk desk) : Service<InstallInput, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(InstallInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<InstallInput> c)
    {
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.App, host, c.In.Reach, c.In.Protected, c.In.AllowExceptions, null, null, c.In.Replace, Variables: c.In.Variables), c.Caller.Via == Via.Browser, c.Ct, c.Caller.Via == Via.Browser);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

/// <summary>A person answers what an install asks on its page (the exceptions, the address). Only in the browser.</summary>
[NoTool("a person's answer on the page; a model has answer_install, which never says yes to exceptions")]
public sealed class AnswerInstallByPerson(InstallDesk desk) : Service<InstallAnswer, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(InstallAnswer input) => InstallChecks.Job(input.Id) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach, allowNone: true);

    protected override ValueTask<Result<None>> Run(Call<InstallAnswer> c)
    {
        if (c.Caller.Via != Via.Browser) return ValueTask.FromResult<Result<None>>(Error.Forbidden("person_only", "Only a person answers this."));
        return ValueTask.FromResult<Result<None>>(desk.Answer(c.In.Id, c.In) is { } error ? error : default(None));
    }
}

/// <summary>A model's answer to the address question an install waits for: the id of the install, the host (Caddy's proposal when left out), how it is reached, and whether Caddy's sign-in guards it; reach <c>none</c> says no address.</summary>
public sealed record AnswerInstallInput(string Id, string? Host = null, string? Reach = null, bool? Protected = null);

/// <summary>
/// A tool answers the address question an install waits for (the host, how it is reached, Caddy's sign-in; <c>reach</c> none for no address). The question about exceptions is never answered here: no tool widens what a stack may do, so it is refused
/// (<c>person_only</c>) and stays on the install's page. An id that no install has is not found. An answer that would put the app on the internet is refused (<c>use_set_stack_reach</c>, decision 209).
/// </summary>
[Tool]
public sealed class AnswerInstall(InstallDesk desk) : Service<AnswerInstallInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(AnswerInstallInput input) => InstallChecks.Job(input.Id) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach, allowNone: true);

    protected override async ValueTask<Result<None>> Run(Call<AnswerInstallInput> c)
    {
        if (desk.Find(c.In.Id) is not { } job) return Error.NotFound();
        if (job.Question is { Key: "exceptions" }) return Error.Forbidden("person_only", "The yes to exceptions is a person's, on the install's page.");
        return await desk.AnswerAtHomeAsync(new InstallAnswer(c.In.Id, c.In.Host, c.In.Reach, c.In.Protected, false), c.Ct) is { } error ? error : default(None);
    }
}

/// <summary>An install or an uninstall as the page of its job shows it, from memory. No secret is in it.</summary>
[Tool(Main = true)]
public sealed class ReadInstall(InstallDesk desk) : Service<InstallId, InstallView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(InstallId input) => InstallChecks.Job(input.Id);

    protected override ValueTask<Result<InstallView>> Run(Call<InstallId> c) =>
        ValueTask.FromResult<Result<InstallView>>(desk.Find(c.In.Id) is { } view ? view : Error.NotFound());
}

/// <summary>A person takes an installed app away: its address, its containers, its row and files. Its data stays (the database and the volumes, removed on their own pages, with a copy).</summary>
[NoTool("a person's click on the app; a model has uninstall_app")]
public sealed class UninstallAppByPerson(InstallDesk desk) : Service<AppName, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<AppName> c)
    {
        var (id, error) = await desk.UninstallAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, c.Ct);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

/// <summary>A person takes an installed app away with its data, after the question that named the volumes: the volumes go after a copy made first (kept like every copy), the database with them. The post of the question page.</summary>
[NoTool("a person's click on the question; a model has uninstall_app_delete_data")]
public sealed class UninstallAppDataByPerson(InstallDesk desk) : Service<AppName, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<AppName> c)
    {
        var (id, error) = await desk.UninstallAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, c.Ct, deleteData: true);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

// ---- the tools (decision 167, the owner, 15 Dec: "everything by MCP")

internal static class InstallToolText
{
    public const string NoLink = "The app has no link to the hub: the store's Connect, or a connect with a code from the hub, makes it.";
    public const string Source = "An app of another source has no link code of its own: when it signs in through the hub, the install asks the hub for its sign-in client.";
    public const string Linked = "The app is linked to the hub: the install hands the one-time code over.";
    public const string Pending = "The app is linked; the owner grants the rights it still waits for on its tile in JulOS.";
    public const string NoRight = "The docker app's hub key lacks the right install: the owner gives it once by linking the docker app to JulOS again.";
}

/// <summary>What asking the hub for a link code came to (decision 177): the link to hand to the install (null for none), the <c>hubLink</c> word, the code that says why there is none, the note, or a refusal when the link was asked for explicitly.</summary>
internal sealed record LinkOffer(HubLink? Link, string Word, string? Reason, string Note, Error? Refusal)
{
    /// <summary>
    /// The code for the origin <c>https://&lt;host&gt;</c> of the app, only for the host the route gets and nowhere else. <paramref name="asked"/>: false asks nothing, true refuses on any error, null links when it can and goes on without a link otherwise.
    /// </summary>
    public static async Task<LinkOffer> AskAsync(HubStoreClient hub, string app, string? label, string? host, bool? asked, CancellationToken ct)
    {
        if (asked == false) return Missing(null, null);
        if (host is null || !InstallRules.IsHost(host)) return Fail(asked, Error.Conflict("no_host", "The app has no address to link."));
        var got = await hub.CodeAsync(app, host, label, ct);
        if (!got.Ok) return Fail(asked, got.Error!);
        var answer = got.Value!;
        var link = new HubLink(answer.Hub, answer.Code, answer.Inner);
        if (InstallRules.LinkProblem(link, host) is not null) return Fail(asked, Error.Conflict("hub_bad_answer", "The hub's answer is not understood."));
        return answer.Pending.Count > 0 ? new LinkOffer(link, "pending:" + string.Join(',', answer.Pending), null, InstallToolText.Pending, null) : new LinkOffer(link, "linked", null, InstallToolText.Linked, null);
    }

    private static LinkOffer Fail(bool? asked, Error error) => asked == true ? new LinkOffer(null, "missing", error.Code, error.Message, error) : Missing(error.Code, error.Message);

    private static LinkOffer Missing(string? reason, string? message) => new(null, "missing", reason, reason == "hub_no_install_right" ? InstallToolText.NoRight : InstallToolText.NoLink + (reason is null ? "" : " (" + reason + ")"), null);
}

/// <summary>
/// A tool installs an app of the owner's own catalog as the store's door does: the database, the stack, the containers and the route (Caddy's proposal is taken without asking, or the given host), reachable at home. With the hub connected the app is linked too (decision 177): the host is decided
/// first, the hub gives a one-time code for <c>https://&lt;host&gt;</c> and the install hands it over as a store install does; <c>link</c> false installs without it, <c>link</c> true refuses when no code can be had. The answer says <c>hubLink</c>: <c>linked</c>, <c>pending:&lt;rights&gt;</c>
/// or <c>missing</c> with a <c>reason</c> code. An entry that names exceptions waits for a person's yes on the job's page (no tool says it). A leftover (a kept row with no container) is replaced as a person's install does (decision 162). An app of another source and an address on the
/// internet are refused (<c>use_install_app_from_source</c>, decision 209). Answers the job id; ask install_status.
/// </summary>
[Tool(Main = true)]
public sealed class InstallApp(InstallDesk desk, CatalogFile catalog, HubStoreClient hub) : Service<InstallAppInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(InstallAppInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<InstallAppInput> c)
    {
        if (await desk.OwnAtHomeProblemAsync(c.In.App, c.In.Reach, false, c.Ct) is { } other) return other;
        return await InstallStart.RunAsync(desk, catalog, hub, Actor.Of(c.Caller), c.Client.Address, c.In, homeOnly: true, c.Ct);
    }
}

/// <summary>
/// The same install with no limit on where the app comes from and who reaches it: an entry of an added source (a text nobody reviewed) and an app of the catalog with an address on the internet; with <c>reinstall</c> it renews an installed app from its current entry.
/// Dangerous (decision 209): the person is asked once per call. Answers the job id; ask install_status.
/// </summary>
[Tool(Main = true)]
public sealed class InstallAppFromSource(InstallDesk desk, CatalogFile catalog, HubStoreClient hub) : Service<InstallFromSourceInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };      // may run a text nobody reviewed or publish an app (decision 209)

    protected override Error? Validate(InstallFromSourceInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach)
        ?? (input.Reinstall == true && input.Link is not null ? Error.Invalid("invalid", "A reinstall keeps the app's link to the hub.") : null);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<InstallFromSourceInput> c)
    {
        var i = c.In;
        if (i.Reinstall != true) return await InstallStart.RunAsync(desk, catalog, hub, Actor.Of(c.Caller), c.Client.Address, new InstallAppInput(i.App, i.Host, i.Reach, i.Protected, i.Link), homeOnly: false, c.Ct);
        var request = new InstallRequest(i.App, string.IsNullOrEmpty(i.Host) ? null : i.Host, i.Reach, i.Protected, false, Replace: true, AutoAddress: true);
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, request, fromBrowser: false, c.Ct, byPerson: true);
        return id is not null ? new AppJobStarted(id) : error!;
    }
}

/// <summary>The install of the two tools: the address first, then the hub's code for exactly that origin, then the job.</summary>
internal static class InstallStart
{
    public static async Task<Result<AppJobStarted>> RunAsync(InstallDesk desk, CatalogFile catalog, HubStoreClient hub, Actor actor, string? client, InstallAppInput input, bool homeOnly, CancellationToken ct)
    {
        var host = string.IsNullOrEmpty(input.Host) ? null : input.Host;
        var offer = new LinkOffer(null, "missing", null, InstallToolText.NoLink, null);
        if (input.Link == true && catalog.Read().InstallOf(input.App) is null) return Error.Invalid("invalid", "An app of another source has no link code: the install gives it a sign-in client when it needs one.");
        if (input.Link == null && catalog.Read().InstallOf(input.App) is null) offer = new LinkOffer(null, "none", null, InstallToolText.Source, null);
        if (input.Link != false && catalog.Read().InstallOf(input.App) is { } entry)
        {
            // the host is decided first (given, or Caddy's proposal); the code is for exactly that origin
            if (host is null && await desk.ProposalAsync(input.App, ct) is { Ok: true } proposal) host = proposal.Value!.Host;
            offer = await LinkOffer.AskAsync(hub, input.App, entry.Label, host, input.Link, ct);
            if (offer.Refusal is { } refused) return refused;
        }
        var request = new InstallRequest(input.App, host, input.Reach, input.Protected, false, Link: offer.Link, AutoAddress: true, HomeOnly: homeOnly);
        var (id, error) = await desk.StartAsync(actor, client, request, fromBrowser: false, ct, byPerson: true);
        return id is not null ? new AppJobStarted(id, offer.Word, offer.Note, offer.Reason) : error!;
    }
}

/// <summary>A tool renews an installed family app from the catalog's current entry, as the store's replace does: the next version of its stack, rolled out; the database and the volumes stay. Caddy's proposal for an app with no route is taken without asking. An app of another source or one reached from the internet is <c>use_install_app_from_source</c> (decision 209). Answers the job id.</summary>
[Tool(Main = true)]
public sealed class ReinstallApp(InstallDesk desk) : Service<AppName, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<AppName> c)
    {
        if (await desk.OwnAtHomeProblemAsync(c.In.App, null, true, c.Ct) is { } other) return other;
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.App, null, null, null, false, Replace: true, AutoAddress: true, HomeOnly: true), fromBrowser: false, c.Ct, byPerson: true);
        return id is not null ? new AppJobStarted(id) : error!;
    }
}

/// <summary>
/// A tool takes an installed app away: its route, its containers, its row and files. Its data (the volumes and the database) stays. A call that sets <c>deleteData</c> is refused (<c>invalid</c>): removing the data is
/// <see cref="UninstallAppDeleteData"/>. Answers the job id.
/// </summary>
[Tool(Main = true)]
public sealed class UninstallApp(InstallDesk desk, DeployDesk deploy) : Service<UninstallInput, AppJobStarted>
{
    // the app's containers and its stack go (the data stays): deleting, so Dangerous
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(UninstallInput input)
    {
        if (input.DeleteData is not null) return Error.Invalid("invalid", "deleteData is not accepted here: uninstall_app keeps the data. To remove the app with its data, call uninstall_app_delete_data.");
        return InstallChecks.App(input.App);
    }

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<UninstallInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        var (id, error) = await desk.UninstallAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, c.Ct);
        return id is not null ? new AppJobStarted(id) : error!;
    }
}

/// <summary>
/// A tool takes an installed app away together with its data: the volumes go after a copy was made, the database goes with its user, for good. DANGEROUS: the hub asks the person once per call (decision 178). Answers the job id.
/// </summary>
[Tool(Main = true)]
public sealed class UninstallAppDeleteData(InstallDesk desk, DeployDesk deploy) : Service<UninstallDeleteDataInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(UninstallDeleteDataInput input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<UninstallDeleteDataInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        var (id, error) = await desk.UninstallAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, c.Ct, deleteData: true);
        return id is not null ? new AppJobStarted(id) : error!;
    }
}

/// <summary>
/// A tool connects an app of the catalog that runs here (started by hand, with a saved version) but has no route or no link: its containers are not made again (decision 174), the route is set (the stack's own host, the given one or Caddy's proposal) and, with the hub
/// connected, the app is linked (decision 177): the hub gives a one-time code for <c>https://&lt;the address&gt;</c> and the connect hands it over, as the store's connect does. <c>link</c> false connects without it, true refuses when no code can be had. The answer says
/// <c>hubLink</c> (<c>linked</c>, <c>pending:&lt;rights&gt;</c> or <c>missing</c> with a <c>reason</c>). Answers the job id.
/// </summary>
[Tool(Main = true)]
public sealed class ConnectApp(InstallDesk desk, DeployDesk deploy, CatalogFile catalog, HubStoreClient hub, StackStore stacks, NpgsqlDataSource db) : Service<ConnectAppInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(ConnectAppInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<ConnectAppInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        if (await desk.ConnectAtHomeProblemAsync(c.In.App, c.Ct) is { } other) return other;
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var offer = new LinkOffer(null, "missing", null, InstallToolText.NoLink, null);
        if (c.In.Link != false && catalog.Read().InstallOf(c.In.App) is { } entry)
        {
            StackRow? row;
            await using (var tx = await SqlTx.BeginAsync(db, c.Ct)) row = await stacks.FindAsync(tx, c.In.App, c.Ct);
            // the address is the stack's own, else the given host, else Caddy's proposal; a stack that has another address than the given host is the desk's to refuse
            var origin = row?.Address ?? host;
            if (row is not null && origin is null && await desk.ProposalAsync(c.In.App, c.Ct) is { Ok: true } proposal) origin = host = proposal.Value!.Host;
            if (row is not null && (row.Address is null || host is null || host == row.Address))
            {
                offer = await LinkOffer.AskAsync(hub, c.In.App, entry.Label, origin, c.In.Link, c.Ct);
                if (offer.Refusal is { } refused) return refused;
            }
        }
        var (id, error) = await desk.ConnectAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.App, host, null, null, false, Link: offer.Link, HomeOnly: true), c.Ct, withoutLink: offer.Link is null);
        return id is not null ? new AppJobStarted(id, offer.Word, offer.Note, offer.Reason) : error!;
    }
}

/// <summary>Whether the stack's stored address is linked at the hub (decision 177): <c>linked</c>, the app the hub knows it as and its rights, as the hub says it. A stack with no address is <c>no_address</c>; no hub connection is <c>hub_not_connected</c>. Changes nothing.</summary>
[Tool(Main = true)]
public sealed class ReadLinkState(StackStore stacks, NpgsqlDataSource db, HubStoreClient hub) : Service<LinkStateInput, LinkStateView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false };

    protected override Error? Validate(LinkStateInput input) => InstallChecks.App(input.Stack);

    protected override async ValueTask<Result<LinkStateView>> Run(Call<LinkStateInput> c)
    {
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct)) row = await stacks.FindAsync(tx, c.In.Stack, c.Ct);
        if (row is null) return Error.NotFound();
        if (row.Address is not { Length: > 0 } address) return Error.Conflict("no_address", "This stack has no address.");
        var state = await hub.StateAsync(address, c.Ct);
        return state.Ok ? new LinkStateView(state.Value!.Linked, state.Value.App, state.Value.Scopes, address) : state.Error!;
    }
}

/// <summary>A tool sets the route of an installed stack that has none (or whose first try failed, so none was stored): Caddy's proposal, or the given host, goes through the install's address step as a job. Refuses a stack that has a route (<c>has_address</c>). Answers the job id and the address.</summary>
[Tool(Main = true)]
public sealed class SetStackAddress(InstallDesk desk, DeployDesk deploy) : Service<StackAddressInput, AddressStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };      // makes an app reachable (decision 209)

    protected override Error? Validate(StackAddressInput input) => InstallChecks.App(input.Stack) ?? InstallChecks.Host(input.Host);

    protected override async ValueTask<Result<AddressStarted>> Run(Call<StackAddressInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, address, error) = await desk.SetAddressAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, host, null, null, c.Ct, c.In.Move);
        return id is not null ? new AddressStarted(id, c.In.Stack, address!) : error!;
    }
}

/// <summary>A person's click on "Set address" or "Move address" of a store stack's page (decision 175): the same desk and the same job as the tool set_stack_address, without the tools' hourly budget.</summary>
[NoTool("a person's click on the stack's page; a model has set_stack_address")]
public sealed class SetStackAddressByPerson(InstallDesk desk) : Service<StackAddressInput, AddressStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(StackAddressInput input) => InstallChecks.App(input.Stack) ?? InstallChecks.Host(input.Host);

    protected override async ValueTask<Result<AddressStarted>> Run(Call<StackAddressInput> c)
    {
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, address, error) = await desk.SetAddressAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, host, null, null, c.Ct, c.In.Move);
        return id is not null ? new AddressStarted(id, c.In.Stack, address!) : error!;
    }
}

/// <summary>A tool changes how an installed stack is reached, "home" or "internet" (decision 190): the choice is kept on the stack and its route is put again, as a job. Answers the job id.</summary>
[Tool(Main = true)]
public sealed class SetStackReach(InstallDesk desk, DeployDesk deploy) : Service<StackReachInput, ReachStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };      // changes who can reach an app (decision 209)

    protected override Error? Validate(StackReachInput input) => InstallChecks.App(input.Stack) ?? (input.Reach is "home" or "internet" ? null : Error.Invalid("invalid", "That is not a way to be reached."));

    protected override async ValueTask<Result<ReachStarted>> Run(Call<StackReachInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        var (id, error) = await desk.SetReachAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Reach, c.Ct);
        return id is not null ? new ReachStarted(id, c.In.Stack, c.In.Reach) : error!;
    }
}

/// <summary>A person's click on "Save" of the reach on a stack's page: the same desk and job as the tool set_stack_reach, without the tools' hourly budget.</summary>
[NoTool("a person's click on the stack's page; a model has set_stack_reach")]
public sealed class SetStackReachByPerson(InstallDesk desk) : Service<StackReachInput, ReachStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(StackReachInput input) => InstallChecks.App(input.Stack) ?? (input.Reach is "home" or "internet" ? null : Error.Invalid("invalid", "That is not a way to be reached."));

    protected override async ValueTask<Result<ReachStarted>> Run(Call<StackReachInput> c)
    {
        var (id, error) = await desk.SetReachAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Reach, c.Ct);
        return id is not null ? new ReachStarted(id, c.In.Stack, c.In.Reach) : error!;
    }
}

/// <summary>The steps and the outcome of an install, reinstall, uninstall, connect, address or take-over job by its id (the store's door reads the same). Read only; it never shows a secret.</summary>
[Tool(Main = true)]
public sealed class InstallStatus(InstallDesk desk) : Service<InstallId, InstallView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(InstallId input) => InstallChecks.Job(input.Id);

    protected override ValueTask<Result<InstallView>> Run(Call<InstallId> c) =>
        ValueTask.FromResult<Result<InstallView>>(desk.Find(c.In.Id) is { } view ? view : Error.NotFound());
}
