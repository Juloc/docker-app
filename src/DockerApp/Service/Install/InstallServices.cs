using Base.Core;
using Base.Service;
using DockerApp.Caddy;
using DockerApp.Stacks;
using DockerApp.Deploy;
using Npgsql;
using Base.Data;

namespace DockerApp.Install;

// Slice 5, installing (decision 73). The person's side: the list of the catalog, the confirm page's plan, the start, the answers, the progress, the removal. The door of JulOS's store is in DoorServices; both start the same InstallDesk.
// A model has the same acts as tools since decision 167 (install_app, reinstall_app, uninstall_app, connect_app, set_stack_address, install_status, below the person's services): a tool call is the act, with no question; what stays a person's is the yes to the exceptions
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
public sealed class ReadCatalogApps(InstallDesk desk, StackStore stacks, CaddyKeyStore keys) : Service<None, CatalogList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<CatalogList>> Run(Call<None> c)
    {
        var installed = (await stacks.ListAsync(c.Sql, c.Ct)).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        return desk.List(installed, await keys.IsSetAsync(c.Sql, c.Ct));
    }
}

/// <summary>
/// What the confirm page of an app shows: the entry, the exceptions it names, and Caddy's proposal for the address (a call to Caddy, so an execute step; without a connection or without an answer the page shows no proposal and says why). Changes nothing.
/// </summary>
[NoTool("it asks Caddy; the person's confirm page")]
public sealed class ReadInstallPlan(InstallDesk desk, CatalogFile catalog, StackStore stacks, CaddyKeyStore keys, CaddyClient caddy, NpgsqlDataSource db) : Service<AppName, InstallPlan>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<InstallPlan>> Run(Call<AppName> c)
    {
        var data = catalog.Read();
        if (data.State != DockerApp.Machine.CatalogState.Ok) return Error.Conflict("catalog_unavailable", "The catalog cannot be read.");
        if (data.InstallOf(c.In.App) is not { } entry) return Error.NotFound();
        bool installed, connected;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
        {
            installed = await stacks.FindAsync(tx, c.In.App, c.Ct) is not null;
            connected = await keys.IsSetAsync(tx, c.Ct);
        }
        var list = desk.List(installed ? new HashSet<string> { c.In.App } : [], connected);
        var app = list.Apps.First(a => a.Id == c.In.App);
        string? host = null, label = null, domain = null, code = connected ? null : "caddy_not_connected";
        if (connected)
        {
            var proposal = await caddy.ProposalAsync(c.In.App, c.Ct);
            if (proposal.Ok) (host, label, domain) = (proposal.Value.Host, proposal.Value.Label, proposal.Value.Domain);
            else code = proposal.Error!.Code;
        }
        return new InstallPlan(app, entry.Exceptions, host, label, domain, connected, code, list.DatabaseConfigured);
    }
}

/// <summary>
/// A person starts an install from the confirm page: the name of the address (the label may be changed), whether it is reached from the home network or the internet, Caddy's sign-in only for the internet, and the yes to the exceptions the entry names.
/// The answer is the id of the job; its page shows the progress. Not a tool: the exceptions are only ever a person's yes.
/// </summary>
[NoTool("an install makes a database and runs a program: the person's or the store's act (decision 73)")]
public sealed class StartInstall(InstallDesk desk) : Service<InstallInput, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(InstallInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<InstallInput> c)
    {
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.App, host, c.In.Reach, c.In.Protected, c.In.AllowExceptions, null, null, c.In.Replace), c.Caller.Via == Via.Browser, c.Ct, c.Caller.Via == Via.Browser);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

/// <summary>A person answers what an install asks on its page (the exceptions, the address). Only in the browser.</summary>
[NoTool("only a person answers an install's question")]
public sealed class AnswerInstall(InstallDesk desk) : Service<InstallAnswer, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(InstallAnswer input) => InstallChecks.Job(input.Id) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach, allowNone: true);

    protected override ValueTask<Result<None>> Run(Call<InstallAnswer> c)
    {
        if (c.Caller.Via != Via.Browser) return ValueTask.FromResult<Result<None>>(Error.Forbidden("person_only", "Only a person answers this."));
        return ValueTask.FromResult<Result<None>>(desk.Answer(c.In.Id, c.In) is { } error ? error : default(None));
    }
}

/// <summary>An install or an uninstall as the page of its job shows it, from memory. No secret is in it.</summary>
[Tool(Main = true)]
public sealed class ReadInstall(InstallDesk desk) : Service<InstallId, InstallView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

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

// ---- the tools (decision 167, the owner, 15 Dec: "everything by MCP")

internal static class InstallToolText
{
    public const string NoLink = "The app has no link to the hub (needs JulOS's code): the store's Connect, or a later link, makes it.";
}

/// <summary>
/// A tool installs an app of the catalog as the store's door does: the database, the stack, the containers and the route (Caddy's proposal is taken without asking, or the given host). No link to the hub is made: the answer says <c>hubLink: "missing"</c> and the
/// store's Connect (or a later link) makes it. An entry that names exceptions waits for a person's yes on the job's page (no tool says it). A leftover (a kept row with no container) is replaced as a person's install does (decision 162). Answers the job id; ask install_status.
/// </summary>
[Tool(Main = true)]
public sealed class InstallApp(InstallDesk desk) : Service<InstallAppInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(InstallAppInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<InstallAppInput> c)
    {
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var request = new InstallRequest(c.In.App, host, c.In.Reach, c.In.Protected, false, AutoAddress: true);
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, request, fromBrowser: false, c.Ct, byPerson: true);
        return id is not null ? new AppJobStarted(id, "missing", InstallToolText.NoLink) : error!;
    }
}

/// <summary>A tool renews an installed family app from the catalog's current entry, as the store's replace does: the next version of its stack, rolled out; the database and the volumes stay. Caddy's proposal for an app with no route is taken without asking. Answers the job id.</summary>
[Tool(Main = true)]
public sealed class ReinstallApp(InstallDesk desk) : Service<AppName, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<AppName> c)
    {
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.App, null, null, null, false, Replace: true, AutoAddress: true), fromBrowser: false, c.Ct, byPerson: true);
        return id is not null ? new AppJobStarted(id) : error!;
    }
}

/// <summary>
/// A tool takes an installed app away: its route, its containers, its row and files. Its data (the volumes and the database) stays unless <c>deleteData</c> is true, and then <c>confirm: true</c> is required (<c>confirm_needed</c> without it): the volumes go with a copy
/// made first and the database with its user, for good. Answers the job id.
/// </summary>
[Tool(Main = true)]
public sealed class UninstallApp(InstallDesk desk, DeployDesk deploy) : Service<UninstallInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(UninstallInput input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<UninstallInput> c)
    {
        if (c.In.DeleteData && !c.In.Confirm) return Error.Conflict("confirm_needed", "Deleting the data of an app is for good: call again with confirm true.");
        if (deploy.TakeBudget() is { } over) return over;
        var (id, error) = await desk.UninstallAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, c.Ct, c.In.DeleteData);
        return id is not null ? new AppJobStarted(id) : error!;
    }
}

/// <summary>
/// A tool connects an app of the catalog that runs here (started by hand, with a saved version) but has no route: its containers are made again from the version that runs (no new version, no pull, the data stays) and the route is set (the stack's own host, the
/// given one or Caddy's proposal). There is no link to the hub (it needs JulOS's code): that step is <c>skipped</c> and the answer says <c>hubLink: "missing"</c>. Answers the job id.
/// </summary>
[Tool(Main = true)]
public sealed class ConnectApp(InstallDesk desk, DeployDesk deploy) : Service<ConnectAppInput, AppJobStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(ConnectAppInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host);

    protected override async ValueTask<Result<AppJobStarted>> Run(Call<ConnectAppInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, error) = await desk.ConnectAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.App, host, null, null, false), c.Ct, withoutLink: true);
        return id is not null ? new AppJobStarted(id, "missing", InstallToolText.NoLink) : error!;
    }
}

/// <summary>A tool sets the route of an installed stack that has none (or whose first try failed, so none was stored): Caddy's proposal, or the given host, goes through the install's address step as a job. Refuses a stack that has a route (<c>has_address</c>). Answers the job id and the address.</summary>
[Tool(Main = true)]
public sealed class SetStackAddress(InstallDesk desk, DeployDesk deploy) : Service<StackAddressInput, AddressStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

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

/// <summary>The steps and the outcome of an install, reinstall, uninstall, connect, address or take-over job by its id (the store's door reads the same). Read only; it never shows a secret.</summary>
[Tool(Main = true)]
public sealed class InstallStatus(InstallDesk desk) : Service<InstallId, InstallView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(InstallId input) => InstallChecks.Job(input.Id);

    protected override ValueTask<Result<InstallView>> Run(Call<InstallId> c) =>
        ValueTask.FromResult<Result<InstallView>>(desk.Find(c.In.Id) is { } view ? view : Error.NotFound());
}
