using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Deploy;
using DockerApp.Stacks;
using DockerApp.Caddy;

namespace DockerApp.Install;

/// <summary>
/// The connect job (decision 163): an app of the catalog that runs here (started by hand, with a saved version) but has no route and no link to the hub. The job hands the one-time code over into the app's data folder (the install's own link step), restarts the
/// containers that run (decision 174: in place through Docker, never a compose up, no stored version is read; no new version, no pull, the data stays) and, when the stack has no address yet, asks Caddy for the route (the install's own address step). The kind of the stack's row is not changed.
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
            var (running, real) = await FindRunningAsync(request.App, data.InstallOf(request.App)!, ct);
            if (await caddy.ProposalAsync(request.App, ct, UpstreamOf(request.App, real, running), SameAs(request.App, real)) is { Ok: true } proposal) host = proposal.Value.Host;
        }
        if (InstallRules.LinkProblem(request.Link, host) is { } problem) return (null, Error.Invalid("invalid_link", "The link to the hub is not valid (" + problem + ")."));
        if (request.Link is not null && volumes.Dir is null) return (null, Error.Conflict("no_backup_dir", "This machine has no folder to hand the link over through."));
        var job = New(actor, client, "connect", request.App, request with { Host = host, AllowExceptions = false });
        return await RegisterAsync(job, RunConnectAsync);
    }

    /// <summary>
    /// The app's container among those that RUN in the stack's Compose project (decision 174, decision 168 on the running containers): the one whose compose service label is the entry's service, else the one whose image repository (no tag, no digest) is the entry's image.
    /// Null when none or several match. A stored file is never read.
    /// </summary>
    internal static ContainerFacts? PickRunning(CatalogInstall entry, IEnumerable<ContainerFacts> containers)
    {
        var mine = containers.ToList();
        var named = mine.Where(c => c.Service == entry.Service).ToList();
        if (named.Count > 0) return named.Count == 1 ? named[0] : null;
        var wanted = Repository(entry.Image);
        var same = mine.Where(c => c.Service is not null && c.Image is not null && Repository(c.Image) == wanted).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The running container of the app and the entry with its real service; the entry as it is and null when Docker cannot say or none is found.</summary>
    private async Task<(ContainerFacts? Container, CatalogInstall Entry)> FindRunningAsync(string app, CatalogInstall entry, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return (null, entry);
        return PickRunning(entry, all.Value!.Where(c => c.Stack == app)) is { } found ? (found, entry with { Service = found.Service! }) : (null, entry);
    }

    /// <summary>The proxy's upstream: the running container's own name and the catalog's port; without a running container the name Compose would give.</summary>
    private static string UpstreamOf(string app, CatalogInstall entry, ContainerFacts? running) =>
        running is null ? InstallRules.Upstream(app, entry) : running.Name + ":" + entry.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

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
            await using (var tx = await SqlTx.BeginAsync(db, stop)) row = await stacks.FindAsync(tx, app, stop) ?? throw new InstallFailure("not_installed");
            await drift.CheckAsync(actor, app, stop);                // one truth (decision 185): the stored list follows what runs
            // a connect never deploys (decision 174): it works on what RUNS, not on the stored version (which may be old). The app's container is found by service, else by image (decision 168).
            var all = await docker.ContainersAsync(stop);
            if (!all.Ok) throw new InstallFailure("unreachable");
            var running = PickRunning(entry, all.Value!.Where(c => c.Stack == app));
            if (running?.Service is null) { lock (job.Gate) job.Warnings.Add("service_not_found"); throw new InstallFailure("link_no_place"); }
            entry = entry with { Service = running.Service };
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
                await AddressStepAsync(job, entry, stop, UpstreamOf(app, entry, running));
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
                var folder = await RunningLinkFolderAsync(app, entry, running, stop);
                undo.LinkVolume = entry.DataVolume;
                undo.LinkFolder = folder;
                var put = await volumes.PutFileAsync(app, entry.DataVolume, folder, InstallRules.LinkFile, InstallRules.LinkText(link, job.Host!), entry.DataUser, stop);
                if (put != "ok") throw new InstallFailure(put == "copy_failed" ? "link_failed" : put);
                undo.LinkWritten = true;
                await EndAsync(job, InstallRules.LinkStep, "");
            }

            await BeginAsync(job, "restart");
            var restarted = await deploy.RestartInPlaceAsync(actor, job.Client, app, stop);        // Docker's restart of what runs: no compose, no file
            if (!restarted.Ok) throw new InstallFailure(restarted.Error!.Code);
            await EndAsync(job, "restart", "");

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

    /// <summary>
    /// The folder of the data volume that the RUNNING container mounts (decision 174): the destination of the mount whose volume is the project's data volume (<c>&lt;project&gt;_&lt;data volume&gt;</c>, or the name the catalog gives), and <c>BASE_DATA</c> from the container's environment,
    /// else the image's own, else <c>data</c> under the image's working folder. No such mount, or a <c>BASE_DATA</c> outside it, is <c>link_no_place</c>. Nothing is written here.
    /// </summary>
    private async Task<string> RunningLinkFolderAsync(string app, CatalogInstall entry, ContainerFacts running, CancellationToken ct)
    {
        var facts = await docker.RunningFactsAsync(running.FullId, ct);
        if (!facts.Ok) throw new InstallFailure("link_failed");
        var candidates = facts.Value!.Mounts.Where(m => m.Kind == "volume" && m.ReadWrite && (m.Source == app + "_" + entry.DataVolume || m.Source == entry.DataVolume)).ToList();
        if (candidates.Count == 0) throw new InstallFailure("link_no_place");
        var value = facts.Value.BaseData;
        string? workingDir = null;
        if (string.IsNullOrEmpty(value) || !value.StartsWith('/'))
        {
            var config = await docker.ImageConfigAsync(running.Image ?? entry.Image, ct);
            if (!config.Ok) throw new InstallFailure("link_failed");
            workingDir = config.Value!.WorkingDir;
            value = string.IsNullOrEmpty(value) ? InstallRules.EnvValue(config.Value.Env, "BASE_DATA") : value;
        }
        var baseData = InstallRules.BaseDataPath(value, workingDir);
        // the volume may be mounted more than once (a secret folder, a subfolder): the mount that holds BASE_DATA is the one whose destination is the longest folder it lies under
        var mount = candidates.Where(m => InstallRules.LinkFolder(m.Target, null, baseData) is not null).OrderByDescending(m => m.Target.TrimEnd('/').Length).FirstOrDefault() ?? throw new InstallFailure("link_no_place");
        var subpath = facts.Value.HostMounts.FirstOrDefault(h => h.Target == mount.Target && h.Source == mount.Source && !h.ReadOnly)?.Subpath;       // the plain mount list does not show it
        return InstallRules.LinkFolder(mount.Target, subpath, baseData) ?? throw new InstallFailure("link_no_place");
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
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, app, ct);
        // an app of the store (decision 184) is not in the catalog: its entry stands in for the install block
        var wanted0 = data.State == CatalogState.Ok ? data.InstallOf(app) : null;
        if (wanted0 is null && row?.Kind == "foreign") wanted0 = await ForeignEntryAsync(app, ct);
        if (wanted0 is null) return (null, null, data.State != CatalogState.Ok && row?.Kind != "foreign" ? Error.Conflict("catalog_unavailable", "The catalog cannot be read.") : Error.NotFound());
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
            // the running container, not the catalog's service name, gives the upstream and the published port (decision 176, as a connect does)
            var (running, wanted) = await FindRunningAsync(app, wanted0, ct);
            var proposal = await caddy.ProposalAsync(app, ct, UpstreamOf(app, wanted, running), SameAs(app, wanted));
            if (!proposal.Ok) return (null, null, proposal.Error);
            host = proposal.Value.Host;
        }
        var job = New(actor, client, "address", app, new InstallRequest(app, host, reach, guarded, false, MoveFrom: moveFrom));
        var (id, error) = await RegisterAsync(job, RunAddressAsync);
        return (id, host, error);
    }

    /// <summary>The reach of the app's catalog entry (or the stand-in of a kept foreign stack); null when there is none. The page shows it while the stack keeps no reach of its own.</summary>
    public async Task<string?> EntryReachAsync(string app, CancellationToken ct)
    {
        var data = catalog.Read();
        var entry = data.State == CatalogState.Ok ? data.InstallOf(app) : null;
        return (entry ?? await ForeignEntryAsync(app, ct))?.Reach;
    }

    /// <summary>
    /// Changes how an installed app is reached, "home" or "internet" (decision 190): stores it on the stack and puts the route of the stored host again through the address job (the same step, upstream and outcome). Refused before anything is done, with a fixed code:
    /// <c>invalid</c>, <c>protected</c> (the docker app, caddy, a core stack), <c>not_found</c>, <c>not_installed</c>, <c>no_address</c>, <c>caddy_not_connected</c>, <c>nothing_to_do</c> (it is that way already),
    /// <c>protected_needs_internet</c> (the entry is protected by the proxy's sign-in, which only an address on the internet has), <c>install_busy</c>. The reach is stored when Caddy has taken the route.
    /// </summary>
    public async Task<(string? Id, Error? Error)> SetReachAsync(Actor actor, string? client, string app, string reach, CancellationToken ct)
    {
        if (!StackNames.IsValid(app)) return (null, Error.Invalid("invalid", "That is not a stack name."));
        if (reach is not ("home" or "internet")) return (null, Error.Invalid("invalid", "That is not a way to be reached."));
        if (app == "caddy" || deploy.Refuse(app) is not null) return (null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        var data = catalog.Read();
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, app, ct);
        var entry = data.State == CatalogState.Ok ? data.InstallOf(app) : null;
        if (entry is null && row?.Kind == "foreign") entry = await ForeignEntryAsync(app, ct);
        if (entry is null) return (null, data.State != CatalogState.Ok && row?.Kind != "foreign" ? Error.Conflict("catalog_unavailable", "The catalog cannot be read.") : Error.NotFound());
        if (row is null || row.CurrentVersion is null) return (null, Error.Conflict("not_installed", "This app is not installed here."));
        if (row.Kind == "core") return (null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        if (row.Address is null) return (null, Error.Conflict("no_address", "This stack has no address yet."));
        if (machine.Current.At is null) await machine.RefreshAsync(ct);
        if (machine.Current.At is null) return (null, Error.Conflict("unreachable", "Docker could not be asked whether this app runs here."));
        if (!machine.Current.Stacks.Any(s => s.Name == app)) return (null, Error.Conflict("not_installed", "This app is not installed here."));
        if (!await caddy.ConnectedAsync(ct)) return (null, Error.Conflict("caddy_not_connected", "Caddy is not connected."));
        if (InstallRules.Reach(null, row.Reach, entry) == reach) return (null, Error.Conflict("nothing_to_do", "The stack is reached that way already."));
        if (reach == "home" && entry.Protected) return (null, Error.Conflict("protected_needs_internet", "This app is protected by the proxy's sign-in, which only an address on the internet has."));
        var job = New(actor, client, "address", app, new InstallRequest(app, row.Address, reach, null, false));
        return await RegisterAsync(job, RunAddressAsync);
    }

    private async Task RunAddressAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        long? whole = await jobHistory.BeginAsync(job.Actor, "app.address", job.App, null);
        try
        {
            var entry = catalog.Read().InstallOf(job.App) ?? await ForeignEntryAsync(job.App, stop) ?? throw new InstallFailure("not_found");
            // a route goes to what runs (decision 176): an app run under another service name than the catalog's (pages runs as "app") is routed to its own container
            var (running, real) = await FindRunningAsync(job.App, entry, stop);
            await AddressStepAsync(job, real, stop, UpstreamOf(job.App, real, running));
            if (job.Request.MoveFrom is { } old && job.AddressOutcome is "ok" or "ok_address_pending")
            {
                // the new route stands and is stored: the old one goes (a failure leaves it, named as a warning; the app is reached at the new one)
                var gone = await caddy.DeleteRouteAsync(old, stop);
                if (!gone.Ok) lock (job.Gate) job.Warnings.Add("old_route_left:" + old);
                await MoveSignInAsync(job, stop);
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
