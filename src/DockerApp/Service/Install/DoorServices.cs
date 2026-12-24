using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Caddy;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Install;

// Slice 5, the door of JulOS's store (decision 73, docs/INSTALL-CONTRACT.md): /api/install/v1 behind a connect key with the scope "install" (SEC-07, CONTRACT-03). The store lives in JulOS; this app does the work and shows the progress.
// The door has no field for the exceptions an entry names: they are applied only after a person said yes on the job's page, never by the store and never by a model. Every call is one line of the security history (the actor is "julos-store").

internal static class StoreDoor
{
    public const string Prefix = "/api/install/v1", Scope = "install";

    public static Actor Actor => new("person", "julos-store", null);

    /// <summary>The paths of the images of a foreign entry (decision 197), as <c>GET /apps</c> names them: relative to this app, behind the same key and scope.</summary>
    public const string IconPattern = Prefix + "/apps/{id}/icon", ShotPattern = Prefix + "/apps/{id}/screenshots/{n}";

    public static string IconPath(string app) => Prefix + "/apps/" + Uri.EscapeDataString(app) + "/icon";

    public static string ShotPath(string app, int index) => Prefix + "/apps/" + Uri.EscapeDataString(app) + "/screenshots/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

[NoTool("the store's door")]
[ServiceEndpoint("GET", "/api/install/v1/apps")]
public sealed class DoorListApps(InstallDesk desk, CaddyKeyStore keys, SourceStore sources, StackStore stacks, CatalogPictures pictures, DockerApp.Updates.UpdateStore updates, NpgsqlDataSource db) : Service<None, CatalogList>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<CatalogList>> Run(Call<None> c)
    {
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        var rows = await tx.QueryAsync("select name, address from stacks", r => (Name: r.GetString(0), Address: r.IsDBNull(1) ? null : r.GetString(1)), c.Ct);
        var installed = rows.Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        var addresses = rows.Where(r => r.Address is { Length: > 0 }).ToDictionary(r => r.Name, r => r.Address!, StringComparer.Ordinal);
        return desk.List(installed, await keys.IsSetAsync(tx, c.Ct), addresses, await sources.ListedAsync(tx, c.Ct), await stacks.SourcedAsync(tx, c.Ct), await stacks.CurrentComposesAsync(tx, c.Ct), await pictures.ListAsync(tx, c.Ct), (await updates.SkipsAsync(tx, c.Ct)).GroupBy(x => x.Stack).ToDictionary(g => g.Key, g => g.Last().Version, StringComparer.Ordinal));
    }
}

[NoTool("the store's door")]
[ServiceEndpoint("POST", "/api/install/v1/installs")]
public sealed class DoorStartInstall(InstallDesk desk) : Service<DoorStartInput, InstallStarted>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(DoorStartInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host) ?? InstallChecks.Reach(input.Reach);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<DoorStartInput> c)
    {
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        if (c.In.Connect)
        {
            var (connectId, connectError) = await desk.ConnectAsync(StoreDoor.Actor, c.Client.Address, new InstallRequest(c.In.App, host, c.In.Reach, c.In.Protected, false, null, c.In.HubLink, c.In.Replace), c.Ct);
            return connectId is not null ? new InstallStarted(connectId) : connectError!;
        }
        var (id, error) = await desk.StartAsync(StoreDoor.Actor, c.Client.Address, new InstallRequest(c.In.App, host, c.In.Reach, c.In.Protected, false, null, c.In.HubLink, c.In.Replace), fromBrowser: false, c.Ct, byPerson: true);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

[NoTool("the store's door")]
[ServiceEndpoint("GET", "/api/install/v1/proposal/{app}")]
public sealed class DoorReadProposal(InstallDesk desk) : Service<AppName, AddressChoice>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<AddressChoice>> Run(Call<AppName> c) => await desk.ProposalAsync(c.In.App, c.Ct);
}

[NoTool("the store's door")]
[ServiceEndpoint("GET", "/api/install/v1/installs/{id}")]
public sealed class DoorReadInstall(InstallDesk desk) : Service<InstallId, InstallView>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(InstallId input) => InstallChecks.Job(input.Id);

    protected override ValueTask<Result<InstallView>> Run(Call<InstallId> c) =>
        ValueTask.FromResult<Result<InstallView>>(desk.Find(c.In.Id) is { } view ? view : Error.NotFound());
}

[NoTool("the store's door")]
[ServiceEndpoint("POST", "/api/install/v1/uninstalls")]
public sealed class DoorUninstall(InstallDesk desk) : Service<DoorUninstallInput, InstallStarted>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(DoorUninstallInput input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<DoorUninstallInput> c)
    {
        var (id, error) = await desk.UninstallAsync(StoreDoor.Actor, c.Client.Address, c.In.App, c.Ct, deleteData: c.In.DeleteData == true);
        return id is not null ? new InstallStarted(id) : error!;
    }
}
