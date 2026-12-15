using Base.Core;
using Base.Service;
using DockerApp.Caddy;
using DockerApp.Stacks;
using Npgsql;
using Base.Data;

namespace DockerApp.Install;

// Slice 5, installing (decision 73). The person's side: the list of the catalog, the confirm page's plan, the start, the answers, the progress, the removal. The door of JulOS's store is in DoorServices; both start the same InstallDesk.
// Nothing here is a tool for a model (an install makes a database and runs a program): the person or the store starts it. A tool may READ the list and a job.

internal static class InstallChecks
{
    public static Error? App(string? app) => StackNames.IsValid(app) ? null : Error.Invalid("invalid", "That is not an app name.");

    public static Error? Job(string? id) => id is { Length: 32 } && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();

    public static Error? Reach(string? reach, bool allowNone = false) => reach is null or "home" or "internet" || allowNone && reach == "none" ? null : Error.Invalid("invalid", "That is not a way to be reached.");

    public static Error? Host(string? host) => host is null or "" || InstallRules.IsHost(host) ? null : Error.Invalid("invalid", "That is not a host name.");
}

/// <summary>The apps of the catalog that can be installed, with the version an install would take, whether they run here and what stops an install now. Names and codes only.</summary>
[Tool]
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
[Tool]
public sealed class ReadInstall(InstallDesk desk) : Service<InstallId, InstallView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(InstallId input) => InstallChecks.Job(input.Id);

    protected override ValueTask<Result<InstallView>> Run(Call<InstallId> c) =>
        ValueTask.FromResult<Result<InstallView>>(desk.Find(c.In.Id) is { } view ? view : Error.NotFound());
}

/// <summary>A person takes an installed app away: its address, its containers, its row and files. Its data stays (the database and the volumes, removed on their own pages, with a copy).</summary>
[NoTool("removing an app is the person's or the store's act (decision 73)")]
public sealed class UninstallApp(InstallDesk desk) : Service<AppName, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<AppName> c)
    {
        var (id, error) = await desk.UninstallAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, c.Ct);
        return id is not null ? new InstallStarted(id) : error!;
    }
}
