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
    /// </summary>
    public async Task<(string? Id, Error? Error)> ConnectAsync(Actor actor, string? client, InstallRequest request, CancellationToken ct)
    {
        if (!StackNames.IsValid(request.App)) return (null, Error.Invalid("invalid", "That is not a stack name."));
        if (request.Host is not null && !InstallRules.IsHost(request.Host)) return (null, Error.Invalid("invalid", "That is not a host name."));
        if (request.Reach is not null and not ("home" or "internet")) return (null, Error.Invalid("invalid", "That is not a way to be reached."));
        if (request.Replace) return (null, Error.Invalid("invalid", "A connect is no reinstall."));
        if (request.Link is null) return (null, Error.Invalid("invalid_link", "A connect needs the link to the hub."));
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
        var host = row.Address ?? request.Host;
        if (host is null && await caddy.ConnectedAsync(ct) && (await caddy.ProposalAsync(request.App, ct)) is { Ok: true } proposal) host = proposal.Value.Host;
        if (InstallRules.LinkProblem(request.Link, host) is { } problem) return (null, Error.Invalid("invalid_link", "The link to the hub is not valid (" + problem + ")."));
        if (volumes.Dir is null) return (null, Error.Conflict("no_backup_dir", "This machine has no folder to hand the link over through."));
        var job = New(actor, client, "connect", request.App, request with { Host = host, AllowExceptions = false });
        return await RegisterAsync(job, RunConnectAsync);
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
            var link = job.Request.Link ?? throw new InstallFailure("invalid_link");
            job.Request = job.Request with { Link = null };               // the code leaves this job's memory at once
            job.Host = row.Address ?? job.Request.Host;

            await BeginAsync(job, InstallRules.LinkStep);
            var folder = await LinkFolderAsync(entry, version.Compose, stop);
            undo.LinkVolume = entry.DataVolume;
            undo.LinkFolder = folder;
            var put = await volumes.PutFileAsync(app, entry.DataVolume, folder, InstallRules.LinkFile, InstallRules.LinkText(link, job.Host!), entry.DataUser, stop);
            if (put != "ok") throw new InstallFailure(put == "copy_failed" ? "link_failed" : put);
            undo.LinkWritten = true;
            await EndAsync(job, InstallRules.LinkStep, "");

            await BeginAsync(job, "restart");
            var restarted = await deploy.RestartCurrentAsync(actor, job.Client, app, stop);
            if (!restarted.Ok) throw new InstallFailure(restarted.Error!.Code);
            await EndAsync(job, "restart", "v" + version.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

            if (row.Address is not null)
            {
                lock (job.Gate) job.Steps = [.. job.Steps.Select(s => s.Key == "address" ? s with { State = StepState.Skipped, Detail = row.Address } : s)];
                Tell(job);
            }
            else await AddressStepAsync(job, entry, stop);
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
}
