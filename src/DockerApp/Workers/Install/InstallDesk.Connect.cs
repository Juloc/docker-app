using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Deploy;
using DockerApp.Stacks;
using DockerApp.Caddy;

namespace DockerApp.Install;

/// <summary>
/// The connect job (decision 163): an app of the catalog that runs here (started by hand, with a saved version) but has no route and no link to the hub. The job hands the one-time code over into the app's data folder (the install's own link step), makes the containers
/// again from the version that runs (no new version, no pull, the data stays) and, when the stack has no address yet, asks Caddy for the route (the install's own address step). The kind of the stack's row is not changed.
/// </summary>
public sealed partial class InstallDesk
{
    /// <summary>
    /// Starts a connect. Refused before anything is done, with a fixed code: <c>invalid</c> (a bad host or reach, or a reinstall too), <c>invalid_link</c> (no link, a bad link, or no host to make its origin of), <c>not_found</c> (no catalog entry with an install block),
    /// <c>protected</c> (the docker app, caddy, a core or protected stack), <c>not_installed</c> (no kept stack with a saved version and containers on the machine; a leftover is not installed), <c>install_busy</c>.
    /// The address is the stack's own when it has one; else the requested host, else Caddy's proposal.
    /// <paramref name="withoutLink"/> (a tool's connect, decision 167): no link is needed or taken; the step <c>link</c> is skipped (the hub's code needs JulOS), the containers are made again and the route is set. The door always needs the link.
    /// </summary>
    public async Task<(string? Id, Error? Error)> ConnectAsync(Actor actor, string? client, InstallRequest request, CancellationToken ct, bool withoutLink = false)
    {
        if (!StackNames.IsValid(request.App)) return (null, Error.Invalid("invalid", "That is not a stack name."));
        if (request.Host is not null && !InstallRules.IsHost(request.Host)) return (null, Error.Invalid("invalid", "That is not a host name."));
        if (request.Reach is not null and not ("home" or "internet")) return (null, Error.Invalid("invalid", "That is not a way to be reached."));
        if (request.Replace) return (null, Error.Invalid("invalid", "A connect is no reinstall."));
        if (request.Link is null && !withoutLink) return (null, Error.Invalid("invalid_link", "A connect needs the link to the hub."));
        if (request.Link is not null && withoutLink) return (null, Error.Invalid("invalid_link", "A connect without a link takes none."));
        if (request.App == "caddy" || deploy.Refuse(request.App) is not null) return (null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        var data = catalog.Read();
        if (data.State != CatalogState.Ok) return (null, Error.Conflict("catalog_unavailable", "The catalog cannot be read."));
        if (data.InstallOf(request.App) is null) return (null, Error.NotFound());
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, request.App, ct);
        if (row is null || row.CurrentVersion is null) return (null, Error.Conflict("not_installed", "This app is not installed here."));
        if (row.Kind == "core") return (null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        if (machine.Current.At is null) await machine.RefreshAsync(ct);
        if (machine.Current.At is null) return (null, Error.Conflict("unreachable", "Docker could not be asked whether this app runs here."));
        if (!machine.Current.Stacks.Any(s => s.Name == request.App)) return (null, Error.Conflict("not_installed", "This app is not installed here."));     // a kept row without containers is a leftover
        if (row.Address is not null && request.Host is not null && request.Host != row.Address) return (null, Error.Invalid("invalid", "This app already has its address."));
        var host = row.Address ?? request.Host;                    // a host the caller gives is used exactly, never deduped (decision 169)
        if (host is null && await caddy.ConnectedAsync(ct))
        {
            var real = await RealEntryAsync(data.InstallOf(request.App)!, row, ct);
            if (await caddy.ProposalAsync(request.App, ct, InstallRules.Upstream(request.App, real), SameAs(request.App, real)) is { Ok: true } proposal) host = proposal.Value.Host;
        }
        if (InstallRules.LinkProblem(request.Link, host) is { } problem) return (null, Error.Invalid("invalid_link", "The link to the hub is not valid (" + problem + ")."));
        if (request.Link is not null && volumes.Dir is null) return (null, Error.Conflict("no_backup_dir", "This machine has no folder to hand the link over through."));
        var job = New(actor, client, "connect", request.App, request with { Host = host, AllowExceptions = false });
        return await RegisterAsync(job, RunConnectAsync);
    }

    /// <summary>The entry with the real service of the stack's current file (decision 168); the entry as it is when the file cannot be read or has no match.</summary>
    private async Task<CatalogInstall> RealEntryAsync(CatalogInstall entry, StackRow row, CancellationToken ct)
    {
        if (row.CurrentVersion is not { } current) return entry;
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var version = await stacks.VersionAsync(tx, row.Id, current, ct);
        return version is not null && RealService(entry, version.Compose) is { } real ? entry with { Service = real } : entry;
    }

    /// <summary>
    /// The service of a stack's file that the catalog entry means (decision 168): the entry's own service name when the file has it, else the one service whose image repository (no tag, no digest) is the entry's image. Null when none or several match.
    /// </summary>
    internal static string? RealService(CatalogInstall entry, string composeText)
    {
        var services = ComposeModel.Parse(composeText).Model?.Services;
        if (services is null) return null;
        if (services.Any(x => x.Name == entry.Service)) return entry.Service;
        var wanted = Repository(entry.Image);
        var same = services.Where(x => Repository(x.Image.Value) == wanted).Select(x => x.Name).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    private static string Repository(string image)
    {
        var at = image.IndexOf('@');
        if (at >= 0) image = image[..at];
        var colon = image.LastIndexOf(':');
        return colon > image.LastIndexOf('/') ? image[..colon] : image;
    }

    private async Task RunConnectAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var (app, actor) = (job.App, job.Actor);
        var undo = new Undo();
        long? whole = await jobHistory.BeginAsync(actor, "app.connect", app, null);
        try
        {
            var entry = catalog.Read().InstallOf(app) ?? throw new InstallFailure("not_found");
            StackRow row;
            StackVersion version;
            await using (var tx = await SqlTx.BeginAsync(db, stop))
            {
                row = await stacks.FindAsync(tx, app, stop) ?? throw new InstallFailure("not_installed");
                version = row.CurrentVersion is { } current ? await stacks.VersionAsync(tx, row.Id, current, stop) ?? throw new InstallFailure("not_installed") : throw new InstallFailure("not_installed");
            }
            // a stack that was built by hand may name its service differently from the catalog (decision 168): the real one is found by name, else by the image
            var real = RealService(entry, version.Compose);
            if (real is null) { lock (job.Gate) job.Warnings.Add("service_not_found"); throw new InstallFailure("link_no_place"); }
            entry = entry with { Service = real };
            var link = job.Request.Link;
            job.Request = job.Request with { Link = null };               // the code leaves this job's memory at once
            job.Host = row.Address ?? job.Request.Host;

            // the route first (decision 169): the hub link is never made for an origin that cannot be routed; the stack runs already, so the route can point at it now
            if (row.Address is not null)
            {
                lock (job.Gate) job.Steps = [.. job.Steps.Select(s => s.Key == "address" ? s with { State = StepState.Skipped, Detail = row.Address } : s)];
                Tell(job);
            }
            else
            {
                await AddressStepAsync(job, entry, stop);
                if (job.AddressOutcome == "address_failed")
                {
                    var why = job.Steps.FirstOrDefault(x => x.Key == "address")?.Detail;
                    throw new InstallFailure(why is not null && why.StartsWith("caddy_refused", StringComparison.Ordinal) ? "host_taken" : why is { Length: > 0 } ? why : "address_failed");
                }
            }

            if (link is null)
            {
                // a tool's connect: the hub's code needs JulOS, so there is nothing to hand over; the store's Connect (or a later link) does it
                lock (job.Gate) { job.Steps = [.. job.Steps.Select(s => s.Key == InstallRules.LinkStep ? s with { State = StepState.Skipped, Detail = "hub_link_missing" } : s)]; job.Warnings.Add("hub_link_missing"); }
                Tell(job);
            }
            else
            {
                await BeginAsync(job, InstallRules.LinkStep);
                var folder = await LinkFolderAsync(entry, version.Compose, stop);
                undo.LinkVolume = entry.DataVolume;
                undo.LinkFolder = folder;
                var put = await volumes.PutFileAsync(app, entry.DataVolume, folder, InstallRules.LinkFile, InstallRules.LinkText(link, job.Host!), entry.DataUser, stop);
                if (put != "ok") throw new InstallFailure(put == "copy_failed" ? "link_failed" : put);
                undo.LinkWritten = true;
                await EndAsync(job, InstallRules.LinkStep, "");
            }

            await BeginAsync(job, "restart");
            var restarted = await deploy.RestartCurrentAsync(actor, job.Client, app, stop);
            if (!restarted.Ok) throw new InstallFailure(restarted.Error!.Code);
            await EndAsync(job, "restart", "v" + version.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailAsync(job, "unreachable", undo); }
        catch (InstallFailure f) { await FailAsync(job, f.Code, undo); }
        catch (Exception e)
        {
            log.LogWarning(e, "A connect failed");
            await FailAsync(job, "failed", undo);
        }
        finally { await Closing(job, whole); }
    }

    // ---- the route of a stack that has none (decision 167, the tool set_stack_address)

    /// <summary>
    /// Starts the route of an installed app that has none (or whose first try failed, so none was stored): the host given, else Caddy's proposal, put through the install's own address step as a job (<c>address</c>). Refused before anything is done, with a fixed code:
    /// <c>invalid</c>, <c>protected</c> (the docker app, caddy, a core stack), <c>not_found</c> (no catalog entry with an install block), <c>not_installed</c>, <c>has_address</c> (the stack has a route already; its host is in the answer's message),
    /// <c>caddy_not_connected</c>, <c>install_busy</c>. The answer names the address the job asks Caddy for.
    /// </summary>
    public async Task<(string? Id, string? Host, Error? Error)> SetAddressAsync(Actor actor, string? client, string app, string? host, string? reach, bool? guarded, CancellationToken ct, bool move = false)
    {
        if (!StackNames.IsValid(app)) return (null, null, Error.Invalid("invalid", "That is not a stack name."));
        if (host is not null && !InstallRules.IsHost(host)) return (null, null, Error.Invalid("invalid", "That is not a host name."));
        if (reach is not null and not ("home" or "internet")) return (null, null, Error.Invalid("invalid", "That is not a way to be reached."));
        if (app == "caddy" || deploy.Refuse(app) is not null) return (null, null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        var data = catalog.Read();
        if (data.State != CatalogState.Ok) return (null, null, Error.Conflict("catalog_unavailable", "The catalog cannot be read."));
        if (data.InstallOf(app) is null) return (null, null, Error.NotFound());
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, app, ct);
        if (row is null || row.CurrentVersion is null) return (null, null, Error.Conflict("not_installed", "This app is not installed here."));
        if (row.Kind == "core") return (null, null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        // a stack with a route keeps it unless the caller moves it to another host (decision 173): the new route first, then the old one goes
        string? moveFrom = null;
        if (row.Address is { } have)
        {
            if (!move) return (null, null, Error.Conflict("has_address", "This stack has its route already: " + have));
            if (host is null) return (null, null, Error.Invalid("invalid", "A move needs the new host."));
            if (string.Equals(host, have, StringComparison.OrdinalIgnoreCase)) return (null, null, Error.Conflict("nothing_to_do", "The stack has this address already."));
            moveFrom = have;
        }
        if (machine.Current.At is null) await machine.RefreshAsync(ct);
        if (machine.Current.At is null) return (null, null, Error.Conflict("unreachable", "Docker could not be asked whether this app runs here."));
        if (!machine.Current.Stacks.Any(s => s.Name == app)) return (null, null, Error.Conflict("not_installed", "This app is not installed here."));
        if (!await caddy.ConnectedAsync(ct)) return (null, null, Error.Conflict("caddy_not_connected", "Caddy is not connected."));
        if (host is null)
        {
            var wanted = data.InstallOf(app)!;
            var proposal = await caddy.ProposalAsync(app, ct, InstallRules.Upstream(app, wanted), SameAs(app, wanted));
            if (!proposal.Ok) return (null, null, proposal.Error);
            host = proposal.Value.Host;
        }
        var job = New(actor, client, "address", app, new InstallRequest(app, host, reach, guarded, false, MoveFrom: moveFrom));
        var (id, error) = await RegisterAsync(job, RunAddressAsync);
        return (id, host, error);
    }

    private async Task RunAddressAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        long? whole = await jobHistory.BeginAsync(job.Actor, "app.address", job.App, null);
        try
        {
            var entry = catalog.Read().InstallOf(job.App) ?? throw new InstallFailure("not_found");
            await AddressStepAsync(job, entry, stop);
            if (job.Request.MoveFrom is { } old && job.AddressOutcome is "ok" or "ok_address_pending")
            {
                // the new route stands and is stored: the old one goes (a failure leaves it, named as a warning; the app is reached at the new one)
                var gone = await caddy.DeleteRouteAsync(old, stop);
                if (!gone.Ok) lock (job.Gate) job.Warnings.Add("old_route_left:" + old);
            }
            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailStepAsync(job, job.CurrentStep, "unreachable"); Finish(job, "unreachable"); }
        catch (InstallFailure f) { await FailStepAsync(job, job.CurrentStep, f.Code); Finish(job, f.Code); }
        catch (Exception e)
        {
            log.LogWarning(e, "Setting an address failed");
            await FailStepAsync(job, job.CurrentStep, "failed"); Finish(job, "failed");
        }
        finally { await Closing(job, whole); }
    }
}
