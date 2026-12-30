using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Caddy;
using DockerApp.Databases;
using DockerApp.Docker;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;
using DockerApp.Deploy;
using DockerApp.History;
using DockerApp.Copies;
using DockerApp.Adopt;

namespace DockerApp.Install;

/// <summary>
/// The install job (slice 5, decision 73): installs an app of the catalog or a foreign program, or takes one away again. One job at a time, kept in memory for an hour for its page (like <see cref="ActionRunner"/>); every step of it is a line of the history
/// and the end of it a line of the security history. The steps of a catalog app: read the entry, make the user and database on the shared server, write the stack as version 1 (the settings sealed, the generated password in no log and on no page), check the
/// file (<see cref="ComposeCheck"/>, with the exceptions of the entry only when a person said yes), roll it out with <see cref="DeployDesk"/> (it waits until the containers run), and ask Caddy for the address. A job that fails before the app runs takes back
/// what it made: the containers, the database when it holds no table (otherwise it stays and the page says so), the stack's row and files. What an install finds out about a question (the exceptions, the address) it asks on its page and waits for a person.
/// Nothing here is a tool: the person or the store starts it, never a model (decision 73).
/// </summary>
public sealed partial class InstallDesk(CatalogFile catalog, SharedDb shared, DatabaseSnapshot databases, DeployDesk deploy, ComposeCli compose, StackFiles files, StackStore stacks, ExceptionStore exceptions, DockerAccess docker, AdoptDesk adopt, StorageDesk storage,
    JobHistory jobHistory, NpgsqlDataSource db, CaddyClient caddy, InstallTiming timing, MachineSnapshot machine, VolumeCopies volumes, AuditStore audit, LiveHub hub, TimeProvider time, ILogger<InstallDesk> log, IHostApplicationLifetime lifetime, SourceStore sources, HubStoreClient hubClient, HubKeyStore hubKeys, DriftDesk drift, Base.Ui.TextCatalog texts)
{
    public const int KeepJobs = 20;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);
    public const string StartEvent = "docker.install.start", DoneEvent = "docker.install.done", FailedEvent = "docker.install.failed";

    /// <summary>A step went wrong: the code is the fixed word of the reason; the step that was running is marked failed.</summary>
    /// <summary>The refusal of an uninstall or a reinstall of a system app (decision 106).</summary>
    private const string SystemText = "A system app can only be updated, not removed or installed again.";

    private sealed class InstallFailure(string code) : Exception(code) { public string Code { get; } = code; }

    private sealed class Job
    {
        public required string Id, Kind, App, Person;
        public required Actor Actor;
        public string? Client;
        public required InstallRequest Request;
        public required DateTimeOffset Started;
        public readonly object Gate = new();
        public IReadOnlyList<StepView> Steps = [];
        public DateTimeOffset? Finished;
        public string? Outcome, Host, AddressState, Reach, AddressOutcome;
        public bool? Protected;
        public bool Adopted;                    // Caddy took the owner's hand route on this host (decision 172)
        public bool AllowExceptions;
        public StoredEntry? Entry;              // the entry of a source that this job installs (decision 184)
        public readonly List<string> Kept = [], Warnings = [];
        public InstallQuestion? Question;
        public TaskCompletionSource<bool>? Answer;
        public bool Unanswerable;                // the access of who started it ended: every question ends as nobody had answered
        public AddressProposal? Proposal;
        public Task<bool>? AddressAnswer;
        public string? CurrentStep;
        /// <summary>How the work ended and when; made public (<see cref="Outcome"/>, <see cref="Finished"/>) only after the closing work, so whoever sees an outcome sees the new state.</summary>
        public (string Outcome, DateTimeOffset At)? Ending;

        /// <summary>How far the roll-out of this app is while the step <c>start</c> runs; null when none runs.</summary>
        public Func<double?>? Rolling;
        private int _shown;

        public InstallView View()
        {
            var rolling = Rolling?.Invoke();          // asked before the lock: the deploy has locks of its own
            lock (Gate)
            {
                var view = new InstallView(Id, Kind, App, Person, Steps, Started, Finished, Outcome, Host, AddressState, [.. Kept], [.. Warnings], Question, Request.Foreign is not null, Request.Replace, Entry is not null);
                var percent = InstallPercent.Of(Steps, view.Done, view.Succeeded, rolling, _shown);
                _shown = percent ?? _shown;
                return view with { Percent = percent };
            }
        }
    }

    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly object _start = new();

    public InstallView? Find(string id) => _jobs.TryGetValue(id, out var job) ? Told(job.View()) : null;

    /// <summary>The view with the sentence of its reason, in the two languages of the store.</summary>
    private InstallView Told(InstallView view) => FailureReason.IsPlain(view.Outcome)
        ? view with { Reason = new LocalText(null, Sentence("de", view.Outcome!), Sentence("en", view.Outcome!)) }
        : view;

    private string Sentence(string language, string code) => System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(texts.For(language).Get("err." + code)));

    public InstallView? Running => _jobs.Values.Select(j => j.View()).FirstOrDefault(v => !v.Done);

    // ---- what the pages and the door read

    /// <summary>The apps of the catalog that have an install block, with the version an install would take and what stops one now.</summary>
    public CatalogList List(IReadOnlySet<string> installed, bool caddyConnected, IReadOnlyDictionary<string, string>? addresses = null, IReadOnlyList<ForeignEntry>? foreign = null, IReadOnlyDictionary<string, string>? sourced = null, IReadOnlyDictionary<string, string>? composes = null, IReadOnlyList<CatalogAssetInfo>? pictures = null, IReadOnlyDictionary<string, string>? skipped = null)
    {
        var data = catalog.Read();
        var now = time.GetUtcNow();
        var dbOk = shared.Source is not null;
        // a Compose project of the app's name that runs here but is not kept (installed by hand) counts as installed too (decision 105): an install would take over its containers
        var live = machine.Current.Stacks.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        // an installed stack's route goes out as an origin (decision 166): JulOS binds a connect code to it
        // a kept row whose stack has no container on a machine that WAS read is a leftover and counts as not installed; an unread machine guesses nothing
        var read = machine.Current.At is not null;
        bool Left(string app) => read && installed.Contains(app) && !live.Contains(app);
        bool Has(string app) => !Left(app) && (installed.Contains(app) || live.Contains(app));
        // the entries of the sources of apps from elsewhere (decision 182): listed with foreign and the source's name, never installed for now; an id of our own catalog is never theirs
        var own = data.Installs.Select(i => i.AppId).ToHashSet(StringComparer.Ordinal);
        // an entry that is installed shows so, with the address it got (decision 184); one whose source was removed or whose entry is gone still shows while it runs here
        var listed = (foreign ?? []).Where(f => !own.Contains(f.AppId)).ToList();
        var gone = (sourced ?? new Dictionary<string, string>()).Where(x => !own.Contains(x.Key) && listed.All(f => f.AppId != x.Key)).Select(x => new ForeignEntry(x.Key, x.Key, x.Value, null, null, false));
        var others = listed.Concat(gone).Select(f => new CatalogApp(f.AppId, f.Label, null, installed.Contains(f.AppId) && sourced is not null && sourced.ContainsKey(f.AppId), false, "home", false, 0, null, false, SummaryOf(f), null, null, null,
            installed.Contains(f.AppId) && addresses is not null && addresses.TryGetValue(f.AppId, out var at) ? "https://" + at : null, true, f.Source, DockerAccess: f.DockerAccess == true ? true : null,
            IconUrl: f.HasIcon ? StoreDoor.IconPath(f.AppId) : null, Screenshots: f.Shots is { Count: > 0 } ? [.. f.Shots.Take(DockerApp.Install.SourceImages.MaxShots).Select(x => new CatalogShot(StoreDoor.ShotPath(f.AppId, x.Index), x.Caption))] : null,
            Category: f.Category, Homepage: f.Homepage, Path: f.StartPath, SourceUrl: f.SourceUrl,
            Description: f.Description is { } about && StoreInfo.Clean(about.Length > StoreInfo.MaxText ? about[..StoreInfo.MaxText] : about, StoreInfo.MaxText, true) is { } clean ? new LocalText(clean) : null));
        CatalogApp WithPage(CatalogApp app)
        {
            var mine = (pictures ?? []).Where(p => p.App == app.Id).ToList();
            var shots = mine.Where(p => p.Kind == SourceImages.Shot).OrderBy(p => p.Index).Take(SourceImages.MaxShots).Select(p => new CatalogShot(StoreDoor.ShotPath(app.Id, p.Index), p.Caption)).ToList();
            var page = data.PageOf(app.Id);
            return app with
            {
                IconUrl = mine.Any(p => p.Kind == SourceImages.Icon) ? StoreDoor.IconPath(app.Id) : null, Screenshots = shots.Count > 0 ? shots : null,
                Category = page?.Info.Category, Homepage = page?.Info.Homepage, Description = page?.Info.Description, ReleaseNotes = page?.Info.ReleaseNotes, Labels = page?.Info.Labels, Features = page?.Info.Features, AddedAt = page?.AddedAt, UpdatedAt = page?.UpdatedAt,
            };
        }
        // (decision 227) what runs is read from the containers that run; a version that is not newer than it is offered to nobody, and so is any while what runs cannot be told
        (string? Offered, string? Running) Versions(CatalogInstall i)
        {
            if (!Has(i.AppId)) return (data.FirstInstall(i.AppId, now)?.Version, null);
            var images = (machine.Current.Stacks.FirstOrDefault(s => s.Name == i.AppId)?.Containers ?? []).Where(c => c.Running).Select(c => new RunningImage(c.Service, c.Image, c.Fingerprints)).ToList();
            var stored = installed.Contains(i.AppId) && composes is not null && composes.TryGetValue(i.AppId, out var compose) ? DockerApp.Apps.DoorReadState.MainImage(i.AppId, compose).Image : null;
            var (runs, running) = RunningApp.Of(data, i.AppId, i, images, stored);
            // (decision 253) a held version is not offered; the one that runs stays, so that it can be repaired
            var offered = data.InstallVersion(i.AppId, now, running)?.Version;
            if (runs && running is null || running is not null && offered is not null && RunningApp.Older(offered, running)) offered = null;
            return (offered, running);
        }
        CatalogApp Entry(CatalogInstall i, CatalogApp app) { var (offered, running) = Versions(i); return app with { Version = offered, RunningVersion = running }; }
        // the last look at what a renewal would be refused with (decision 252): nothing is asked here
        CatalogApp Renewal(CatalogApp app) => app.Installed && _renewals.TryGetValue(app.Id, out var last) ? app with { RenewBlocked = last.Code, RenewCheckedAt = last.At } : app;
        CatalogApp Skip(CatalogApp app) => skipped is not null && skipped.TryGetValue(app.Id, out var version) ? app with { Skipped = version } : app;
        return new CatalogList([.. data.Installs.Select(i => WithPage(Entry(i, new CatalogApp(i.AppId, i.Label, null, Has(i.AppId), i.Database, i.Reach, i.Protected, i.Exceptions.Count,
            InstallRules.Blocker(data, i, Has(i.AppId), dbOk, now), data.IsMarked(i.AppId), i.Summary, i.Symbol, i.HubScopes, Left(i.AppId) ? true : null,
            Has(i.AppId) && addresses is not null && addresses.TryGetValue(i.AppId, out var host) ? "https://" + host : null, DockerAccess: i.Exceptions.Any(e => e.Kind == "socket") ? true : null)))).Concat(others).Select(Renewal).Select(Skip).OrderBy(a => a.Id, StringComparer.Ordinal)], data.State.ToString().ToLowerInvariant(), caddyConnected, dbOk);
    }

    /// <summary>
    /// A reinstall or a take-over that would take a version older than the one that runs is refused with <c>not_newer</c>, before anything is written (decision 227); the same version is a repair and goes on. What runs is asked of Docker now, after the drift
    /// check has taken over what was brought up beside the app.
    /// </summary>
    private async Task<string?> RefuseOlderAsync(CatalogData data, CatalogInstall entry, string app, string version, CancellationToken ct)
    {
        var runs = await RunningOfAsync(data, entry, app, ct);
        if (runs is not null && RunningApp.Older(version, runs)) throw new InstallFailure("not_newer");
        return runs;
    }

    /// <summary>The version of the app that runs now (the stored file's when nothing runs); null when it cannot be told.</summary>
    private async Task<string?> RunningOfAsync(CatalogData data, CatalogInstall entry, string app, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) throw new InstallFailure("unreachable");
        var images = all.Value!.Where(c => c.Stack == app && c.Running).Select(c => new RunningImage(c.Service, c.Image, c.Fingerprints)).ToList();
        string? stored = null;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
            if (await stacks.FindAsync(tx, app, ct) is { CurrentVersion: { } current } row && await stacks.VersionAsync(tx, row.Id, current, ct) is { } now) stored = DockerApp.Apps.DoorReadState.MainImage(app, now.Compose).Image;
        return RunningApp.Of(data, app, entry, images, stored).Version;
    }

    /// <summary>The store's one-sentence tile text of a foreign entry: its tagline, else the start of its description (at most 120 characters, one line).</summary>
    private static IReadOnlyDictionary<string, string>? SummaryOf(ForeignEntry f)
    {
        var text = (f.Tagline ?? f.Description)?.Split('\n')[0].Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > 120) text = text[..117].TrimEnd() + "...";
        return new Dictionary<string, string> { ["de"] = text, ["en"] = text };
    }

    /// <summary>Caddy's proposal for an app's address with the catalog's defaults for it (decision 79). Without a key for Caddy there is no proposal and no guess: <c>caddy_not_connected</c>.</summary>
    public async Task<Result<AddressChoice>> ProposalAsync(string app, CancellationToken ct)
    {
        var data = catalog.Read();
        var entry = data.State == CatalogState.Ok ? data.InstallOf(app) : null;
        if (entry is null)
        {
            // an entry of a source an administrator added (decisions 182, 195): its defaults come from the stored entry; one without a page has no address to propose
            StoredEntry? stored;
            await using (var look = await SqlTx.BeginAsync(db, ct)) stored = await sources.EntryAsync(look, app, ct);
            if (stored is null) return data.State != CatalogState.Ok ? Error.Conflict("catalog_unavailable", "The catalog cannot be read.") : Error.NotFound();
            if (StoreEntryRules.Read(stored.FieldsJson) is not { UiService: not null, UiPort: not null } fields) return Error.Conflict("no_page", "This app has no page, so it gets no address.");
            entry = Synthetic(app, stored, fields);
        }
        if (!await caddy.ConnectedAsync(ct)) return Error.Conflict("caddy_not_connected", "Caddy is not connected.");
        var proposal = await caddy.ProposalAsync(app, ct);
        if (!proposal.Ok) return proposal.Error!;
        return new AddressChoice(proposal.Value.Host, proposal.Value.Label, proposal.Value.Domain, entry.Reach, InstallRules.IsProtected(null, entry.Reach, entry));
    }

    // ---- starting

    /// <summary>
    /// Starts an install. Everything that can be refused before anything is made is refused here, with a fixed code: no such app, no version that may run, the stack exists, no shared database server, a name that is not allowed, another job running. The id of
    /// the job comes back; the work goes on in the background. <paramref name="fromBrowser"/> says whether a person's click started it: only then does <c>AllowExceptions</c> count.
    /// </summary>
    public async Task<(string? Id, Error? Error)> StartAsync(Actor actor, string? client, InstallRequest request, bool fromBrowser, CancellationToken ct, bool byPerson = false)
    {
        var foreign = request.Foreign;
        if (deploy.Refuse(request.App) is { } refused) return (null, refused);
        if (request.Host is not null && !InstallRules.IsHost(request.Host)) return (null, Error.Invalid("invalid", "That is not a host name."));
        if (request.Reach is not null and not ("home" or "internet")) return (null, Error.Invalid("invalid", "That is not a way to be reached."));
        if (request.Replace && foreign is null && catalog.Read().IsSystem(request.App)) return (null, Error.Conflict("system_app", SystemText));
        StoredEntry? stored = null;
        if (foreign is null && catalog.Read() is { State: CatalogState.Ok } open && open.InstallOf(request.App) is null)
            await using (var look = await SqlTx.BeginAsync(db, ct)) stored = await sources.EntryAsync(look, request.App, ct);
        if (stored is not null)
        {
            if (request.Link is not null) return (null, Error.Invalid("invalid", "An app of another source has no link to the hub of its own: the install gives it a sign-in client."));
        }
        else if (request.Link is not null || request.Replace)
        {
            if (foreign is not null) return (null, Error.Invalid("invalid", "A foreign program has neither a link to the hub nor a reinstall."));
            if (request.Replace && request.Link is not null) return (null, Error.Invalid("invalid_link", "A reinstall keeps the app's link to the hub: it takes no new one."));
            if (InstallRules.LinkProblem(request.Link, request.Host) is { } problem) return (null, Error.Invalid("invalid_link", "The link to the hub is not valid (" + problem + ")."));
            if (request.Link is not null && volumes.Dir is null) return (null, Error.Conflict("no_backup_dir", "This machine has no folder to hand the link over through."));
        }
        if (stored is not null)
        {
            if (!request.Replace && await SourceStartProblemAsync(stored, request, ct) is { } problem) return (null, problem);
        }
        else if (foreign is null)
        {
            var data = catalog.Read();
            if (data.State != CatalogState.Ok) return (null, Error.Conflict("catalog_unavailable", "The catalog cannot be read."));
            if (data.InstallOf(request.App) is not { } entry) return (null, Error.NotFound());
            // a reinstall is judged in its job, which knows what runs (a repair of that version stays possible)
            if (!request.Replace && data.FirstInstall(request.App, time.GetUtcNow()) is null)
                return (null, data.NoneBecause(request.App, time.GetUtcNow()) == "not_released" ? Error.Conflict("not_released", "This version is not released yet.") : Error.Conflict("no_version", "No version of this app may run yet."));
            if (entry.Database && shared.Source is null) return (null, Error.Conflict("db_not_configured", "This machine has no shared database server set up."));
        }
        else if (new NewVersion(foreign.Compose, foreign.Env, "", "person", "x").Check() is { } invalid) return (null, invalid);
        StackRow? present;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) present = await stacks.FindAsync(tx, request.App, ct);
        if (request.Replace)
        {
            // a reinstall only where there is something to renew, and never a stack that is not a family app's (decision 79)
            if (present is null) return (null, Error.Conflict("not_installed", "No stack of this app exists, so there is nothing to reinstall."));
            if (stored is not null)
            {
                await using var from = await SqlTx.BeginAsync(db, ct);
                if (present.CurrentVersion is null || await stacks.SourceOfAsync(from, request.App, ct) is null) return (null, Error.Conflict("protected", "This stack was not installed from a source."));
            }
            else if (present.Kind != "family" || present.CurrentVersion is null) return (null, Error.Conflict("protected", "This stack was not installed from the catalog."));
        }
        else if (present is not null)
        {
            // a kept row without any container (a leftover) is replaced by a person's catalog install; every other kept row is "exists" (a tool never replaces one)
            if (!byPerson || foreign is not null) return (null, Error.Conflict("exists", "A stack of this name exists already."));
            if (machine.Current.At is null) await machine.RefreshAsync(ct);
            if (machine.Current.At is null || machine.Current.Stacks.Any(s => s.Name == request.App)) return (null, Error.Conflict("exists", "A stack of this name exists already."));
            var may = await deploy.ReplaceLeftoverAsync(actor, client, request.App, true, ct);       // Docker is asked live, the guard is the forget's own
            if (!may.Ok) return (null, may.Error!.Code == "has_containers" ? Error.Conflict("exists", "A stack of this name exists already.") : may.Error);
            request = request with { TakeLeftover = true };
        }
        else
        {
            // a Compose project of this name that the app does not keep (installed by hand) would be taken over by the install's "up" (decision 105); an unread machine is read first
            if (machine.Current.At is null) await machine.RefreshAsync(ct);
            if (machine.Current.At is null) return (null, Error.Conflict("unreachable", "Docker could not be asked whether this app runs here already."));
            if (machine.Current.Stacks.Any(s => s.Name == request.App)) return (null, Error.Conflict("exists", "A stack of this name exists already."));
        }
        var job = New(actor, client, "install", request.App, request with { AllowExceptions = request.AllowExceptions && fromBrowser }, stored is not null);
        if (stored is not null)
        {
            job.Entry = stored;
            return await RegisterAsync(job, request.Replace ? RunSourceReinstallAsync : RunSourceInstallAsync);
        }
        return await RegisterAsync(job, request.Replace ? RunReinstallAsync : RunInstallAsync);
    }

    /// <summary>Starts taking an installed app away: the address, the containers, then the stack's row and files. Its data stays (the database, the volumes).</summary>
    public async Task<(string? Id, Error? Error)> UninstallAsync(Actor actor, string? client, string stack, CancellationToken ct, bool deleteData = false)
    {
        if (deploy.Refuse(stack) is { } refused) return (null, refused);
        if (catalog.Read().IsSystem(stack)) return (null, Error.Conflict("system_app", SystemText));
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { } row) return (null, Error.NotFound());
            if (row.Kind == "core") return (null, Error.Conflict("protected", "This stack is protected: no tool changes it."));
        }
        var job = New(actor, client, "uninstall", stack, new InstallRequest(stack, null, null, null, false, DeleteData: deleteData));
        if (deleteData) job.Steps = [.. job.Steps, new StepView("data", StepState.Wait, "")];
        return await RegisterAsync(job, RunUninstallAsync);
    }

    private Job New(Actor actor, string? client, string kind, string app, InstallRequest request, bool sourced = false) => new()
    {
        Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Kind = kind, App = app, Person = actor.Id, Actor = actor, Client = client, Request = request, Started = time.GetUtcNow(),
        Steps = InstallRules.NewSteps(kind, request.Foreign is not null, request.Link is not null, request.Replace, sourced), Host = request.Host, Reach = request.Reach, Protected = request.Protected, AllowExceptions = request.AllowExceptions, Rolling = () => deploy.ProgressOf(app),
    };

    private async Task<(string? Id, Error? Error)> RegisterAsync(Job job, Func<Job, Task> run)
    {
        lock (_start)
        {
            if (Running is not null) return (null, Error.Conflict("install_busy", "Another install is running."));
            _jobs[job.Id] = job;                         // taken before the line is written, so a second press finds it busy
        }
        try { await audit.AddAsync(job.Person, StartEvent, job.Client, job.Kind + " " + job.App, CancellationToken.None); }
        catch (Exception e)
        {
            log.LogError(e, "The line of the security history for an install could not be written, so it did not start");
            _jobs.TryRemove(job.Id, out _);
            return (null, Error.Conflict("install_audit", "The note of this install could not be written, so it did not start."));
        }
        Forget();
        _ = Task.Run(() => run(job));
        _ = Task.Run(() => HeartbeatAsync(job));
        return (job.Id, null);
    }

    // ---- the person's answers

    /// <summary>
    /// A person answers the question the install waits for. <c>exceptions</c>: yes allows what the entry lists (no ends the install, nothing is made yet); <c>address</c>: the host (the proposal when left out), how it is reached and whether Caddy's sign-in guards it;
    /// <c>Reach = "none"</c> says no address. Only a person in the browser may call this (the service says so), never the door.
    /// </summary>
    public Error? Answer(string id, InstallAnswer a, bool byPerson = true)
    {
        if (!_jobs.TryGetValue(id, out var job)) return Error.NotFound();
        lock (job.Gate)
        {
            if (job.Question is not { } q || job.Answer is not { } waiting) return Error.Conflict("no_question", "The install asks nothing now.");
            var goOn = true;
            if (q.Key == "exceptions") { job.AllowExceptions = a.AllowExceptions; goOn = a.AllowExceptions; }
            else if (a.Reach == "none") { job.Reach = "none"; }
            else
            {
                var host = string.IsNullOrEmpty(a.Host) ? q.Host : a.Host;
                if (!InstallRules.IsHost(host)) return Error.Invalid("invalid", "That is not a host name.");
                if (a.Reach is not null and not ("home" or "internet")) return Error.Invalid("invalid", "That is not a way to be reached.");
                (job.Host, job.Reach, job.Protected) = (host, a.Reach, a.Protected);
                if (byPerson) job.Request = job.Request with { HomeOnly = false };       // the person's answer wins over what the tool that started the job may do
            }
            job.Question = null;
            waiting.TrySetResult(goOn);
        }
        Tell(job);
        return null;
    }

    /// <summary>The person's access ended (C-32): what waits for a yes in a job they started gets none, now or later.</summary>
    public void DropQuestionsOf(string person)
    {
        foreach (var job in _jobs.Values.Where(j => j.Actor.Id == person))
        {
            TaskCompletionSource<bool>? waiting;
            lock (job.Gate) { job.Unanswerable = true; waiting = job.Answer; job.Question = null; }
            waiting?.TrySetResult(false);
            if (waiting is not null) Tell(job);
        }
    }

    /// <summary>Puts a question on the job's page; the answer completes the task. The job goes on and waits for it where it needs it (<see cref="WaitAsync"/>).</summary>
    private Task<bool> Open(Job job, InstallQuestion q)
    {
        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (job.Gate)
        {
            if (job.Unanswerable) waiting.TrySetResult(false);
            else { job.Question = q; job.Answer = waiting; }
        }
        Tell(job);
        return waiting.Task;
    }

    private async Task<bool> WaitAsync(Job job, Task<bool> answer, CancellationToken stop)
    {
        try { return await answer.WaitAsync(timing.QuestionWait, time, stop); }
        catch (TimeoutException) { return false; }
        finally { Close(job); }
    }

    private void Close(Job job)
    {
        lock (job.Gate) { job.Question = null; job.Answer = null; }
        Tell(job);
    }

    // ---- an install

    private async Task RunInstallAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var (app, actor, foreign) = (job.App, job.Actor, job.Request.Foreign);
        var undo = new Undo();
        long? whole = await jobHistory.BeginAsync(actor, "app.install", app, null);
        try
        {
            if (job.Request.TakeLeftover)
            {
                // the old row without containers goes first, as a forget does it (inside the deploy gate); its volumes stay
                var dropped = await deploy.ReplaceLeftoverAsync(actor, job.Client, app, false, stop);
                if (!dropped.Ok) throw new InstallFailure(dropped.Error!.Code == "has_containers" ? "exists" : dropped.Error.Code);
            }
            string composeText, env;
            var trustAdded = false;
            CatalogInstall? entry = null;
            string version = "";
            if (foreign is null)
            {
                await BeginAsync(job, "catalog");
                var data = catalog.Read();
                entry = data.InstallOf(app) ?? throw new InstallFailure("not_found");
                var chosen = data.FirstInstall(app, time.GetUtcNow()) ?? throw new InstallFailure(data.NoneBecause(app, time.GetUtcNow()));
                version = chosen.Version;
                if (entry.Database && shared.Source is null) throw new InstallFailure("db_not_configured");
                // what only the machine knows (a further image's fingerprint, the numbers of a network) is read now, before the question and before anything is made
                if (InstallRules.UnpinnedImage(entry, chosen) is not null) throw new InstallFailure("unpinned");
                var (netValues, netCode) = await NetValuesAsync(app, entry, stop);
                if (netCode is not null) throw new InstallFailure(netCode);
                if (await caddy.ConnectedAsync(stop) && job.Host is null)
                {
                    var proposal = await caddy.ProposalAsync(app, stop, InstallRules.Upstream(app, entry), SameAs(app, entry));
                    if (proposal.Ok) job.Proposal = proposal.Value;
                    else lock (job.Gate) job.Warnings.Add(proposal.Error!.Code);
                }
                await EndAsync(job, "catalog", entry.Label + " " + version);
                if (entry.Exceptions.Count > 0 && !job.AllowExceptions && !await WaitAsync(job, Open(job, new InstallQuestion("exceptions", null, null, entry.Exceptions)), stop)) throw new InstallFailure("not_confirmed");
                if (job.Proposal is { } open && job.Host is null)
                {
                    if (job.Request.AutoAddress && job.Reach != "none") job.Host = open.Host;                 // a tool takes Caddy's proposal without asking
                    else job.AddressAnswer = Open(job, new InstallQuestion("address", open.Host, open.Label, []));
                }

                await BeginAsync(job, "database");
                string password = "";
                var limits = DbLimits.Default;
                (string Host, int Port)? server = null;
                if (entry.Database)
                {
                    server = shared.Server() ?? throw new InstallFailure("db_not_configured");
                    password = DatabaseAdmin.NewPassword();
                    undo.Password = password; undo.Server = server;
                    // MakeAsync takes back what it made when it fails (and "exists" made nothing), so only a success is something this job made
                    var made = await DatabaseAdmin.MakeAsync(shared.Source!, app, limits, password, stop, log);
                    if (!made.Ok) throw new InstallFailure(made.Error!.Code);
                    undo.DatabaseMade = true;
                    _ = databases.RefreshAsync(CancellationToken.None);
                    await EndAsync(job, "database", DbNames.Database(app));
                }
                else await EndAsync(job, "database", "");
                composeText = InstallRules.Render(entry, chosen.Fingerprint, chosen.Images, netValues);
                trustAdded = InstallRules.ProxyTrustedAdded(null, entry.Compose, composeText, entry.Service);
                env = entry.Database ? InstallRules.EnvText(server!.Value.Host, server.Value.Port, DbNames.Database(app), DbNames.Role(app), password, limits.PoolSize) : "";
            }
            else (composeText, env) = (foreign.Compose, foreign.Env);

            await BeginAsync(job, "stack");
            await WriteStackAsync(job, entry, composeText, env, version, undo);
            await EndAsync(job, "stack", "v1");

            await BeginAsync(job, "check");
            var check = await deploy.CheckTextAsync(app, composeText, env, stop);
            if (!check.Ok) throw new InstallFailure(check.Error!.Code);
            var (result, _) = check.Value;
            var seen = foreign is null ? Unmade(result.Warnings, env) : [.. result.Warnings];
            lock (job.Gate) job.Warnings.AddRange(seen.Take(10).Select(w => w.Code));
            if (!result.Ok) throw new InstallFailure("unsafe_compose");
            await EndAsync(job, "check", seen.Count == 0 ? "" : seen.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

            if (job.Request.Link is { } link)
            {
                // the code of the hub goes into the app's data folder before its first start, and nowhere else; it leaves this job's memory at once
                await BeginAsync(job, InstallRules.LinkStep);
                job.Request = job.Request with { Link = null };
                // where the base will look: found out by reading only (the compose text, the image), before anything is written
                var linked = entry!;
                var folder = await LinkFolderAsync(linked, composeText, stop);
                var volumeKey = linked.DataVolume;
                undo.LinkVolume = volumeKey;
                undo.LinkFolder = folder;
                var put = await volumes.PutFileAsync(app, volumeKey, folder, InstallRules.LinkFile, InstallRules.LinkText(link, job.Host!), linked.DataUser, stop);
                if (put != "ok") throw new InstallFailure(put == "copy_failed" ? "link_failed" : put);
                undo.LinkWritten = true;
                await EndAsync(job, InstallRules.LinkStep, "");
            }

            await BeginAsync(job, "start");
            undo.Started = true;
            var rolled = await deploy.UpdateAsync(actor, job.Client, app, 1, false, stop, wait: true, install: true);
            if (!rolled.Ok) throw new InstallFailure(rolled.Error!.Code);
            await EndAsync(job, "start", "");
            if (trustAdded) await NoteProxyTrustedAsync(actor, app);

            if (entry is not null) await AddressStepAsync(job, entry, stop);
            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailAsync(job, "unreachable", undo); }
        catch (InstallFailure f) { await FailAsync(job, f.Code, undo); }
        catch (Exception e)
        {
            log.LogWarning(e, "An install failed");
            await FailAsync(job, "failed", undo);
        }
        finally { await Closing(job, whole); }
    }

    /// <summary>
    /// The folder of the entry's data volume that the base reads <c>install.json</c> from (decision 152): the place the service mounts the volume (from the compose text), and <c>BASE_DATA</c> (from the service's environment there, else the image's own, which is pulled
    /// first when it is not here yet, else <c>data</c> under the image's working folder). No mount of the volume, or a <c>BASE_DATA</c> outside it, is <c>link_no_place</c>; an image that cannot be read is <c>link_failed</c>. Nothing is written here.
    /// </summary>
    private async Task<string> LinkFolderAsync(CatalogInstall entry, string composeText, CancellationToken ct)
    {
        var model = ComposeModel.Parse(composeText).Model ?? throw new InstallFailure("link_no_place");
        var mount = model.Mounts(entry.Service).FirstOrDefault(m => m.Source == entry.DataVolume) ?? throw new InstallFailure("link_no_place");
        var service = model.Services.FirstOrDefault(s => s.Name == entry.Service) ?? throw new InstallFailure("link_no_place");
        var value = service.Environment.Value.FirstOrDefault(e => e.Name == "BASE_DATA")?.Value;
        string? workingDir = null;
        if (string.IsNullOrEmpty(value) || !value.StartsWith('/'))
        {
            var config = await docker.ImageConfigAsync(service.Image.Value, ct);
            if (!config.Ok) throw new InstallFailure("link_failed");
            workingDir = config.Value!.WorkingDir;
            value = string.IsNullOrEmpty(value) ? InstallRules.EnvValue(config.Value.Env, "BASE_DATA") : value;
        }
        return InstallRules.LinkFolder(mount.Target, mount.Subpath, InstallRules.BaseDataPath(value, workingDir)) ?? throw new InstallFailure("link_no_place");
    }

    private async Task<StackVersion?> RunningVersionAsync(StackRow row, CancellationToken ct)
    {
        if (row.CurrentVersion is not { } current) return null;
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return await stacks.VersionAsync(tx, row.Id, current, ct);
    }

    /// <summary>
    /// The new files with what is the person's own in them (decision 226, <see cref="OwnChanges"/>): the environment entries go in and are named; any other change of the running files ends the job with <c>own_changes</c>, before anything is written, and the
    /// job's warnings say what and where. Names only, never a value.
    /// </summary>
    private async Task<(FileSet Files, List<KeptEntry> Kept)> KeepOwnAsync(Job job, StackRow row, StackVersion running, FileSet recipe, CancellationToken ct, bool say = true)
    {
        var (merged, compared, own) = await OwnOfAsync(row, running, recipe, ct);
        if (merged is null)
        {
            lock (job.Gate) job.Warnings.AddRange(own.Take(20).Select(o => "own:" + o));
            await BeginAsync(job, "stack");
            throw new InstallFailure("own_changes");
        }
        if (say) lock (job.Gate) job.Warnings.AddRange(compared.Kept.Where(k => k.OverRecipe).Take(20).Select(k => "own_value_kept:" + k.Words));
        return (merged, [.. compared.Kept]);
    }

    /// <summary>The new files with the person's own settings carried into them, or, when the running files changed something else, no files and what that is (decision 226). Writes nothing.</summary>
    private async Task<(FileSet? Merged, Compared Compared, IReadOnlyList<string> Own)> OwnOfAsync(StackRow row, StackVersion running, FileSet recipe, CancellationToken ct)
    {
        StackVersion? basis;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) basis = await stacks.InstalledAsync(tx, row.Id, row.Name, ct);
        var mine = new FileSet(running.Compose, running.Env);
        var compared = OwnChanges.Compare(row.Name, basis is null ? null : new FileSet(basis.Compose, basis.Env), mine, recipe);
        IReadOnlyList<string> own = [.. compared.Own, .. await ChangedBesideAsync(row, running, ct)];
        var merged = own.Count == 0 ? OwnChanges.Carry(recipe, mine, compared.Kept) : null;
        if (merged is null && own.Count == 0) own = [.. compared.Kept.Select(k => k.Words)];          // the recipe's file cannot take them
        return (merged, compared, own);
    }

    /// <summary>
    /// What a file on disk that no version holds changed against the running version: it was written beside the app (a script), and where the drift check could not take it over, writing the recipe would lose it without a word (decision 226).
    /// </summary>
    private async Task<IReadOnlyList<string>> ChangedBesideAsync(StackRow row, StackVersion running, CancellationToken ct)
    {
        var folder = files.FolderOf(row.Name);
        var (composePath, envPath) = (Path.Combine(folder, "compose.yml"), Path.Combine(folder, ".env"));
        FileSet disk;
        try
        {
            if (!File.Exists(composePath)) return [];
            disk = new FileSet(await File.ReadAllTextAsync(composePath, ct), File.Exists(envPath) ? await File.ReadAllTextAsync(envPath, ct) : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ["the file on disk (it cannot be read)"]; }
        await using (var sql = new SqlScope(db))
            if ((await stacks.WithVersionsAsync(sql, row.Name, ct)).Versions.Any(v => v.Compose == disk.Compose && v.Env == disk.Env)) return [];
        var now = new FileSet(running.Compose, running.Env);
        var compared = OwnChanges.Compare(row.Name, now, disk, now);
        return [.. compared.Own.Concat(compared.Kept.Select(k => k.Words)).Select(w => w + " (in the file on disk)")];
    }

    private static string StackDetail(int version, IReadOnlyList<KeptEntry> kept)
    {
        var detail = "v" + version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return kept.Count == 0 ? detail : detail + " · " + string.Join(", ", kept.Select(k => k.Words));
    }

    private async Task NoteProxyTrustedAsync(Actor actor, string app) =>
        await jobHistory.EndAsync(await jobHistory.BeginAsync(actor, "stack.proxy_trusted", app, InstallRules.ProxyTrustedName), "ok");

    // ---- a reinstall (decision 79)

    /// <summary>
    /// Renews an installed family app from the catalog's current entry: the next version of its stack (the history stays) with the entry's file and the settings of the version that runs, so the database and every volume stay as they are, checked and rolled out by
    /// <see cref="DeployDesk.SaveAsync"/> (under the guard when the stack has a health row). Nothing is made that a failure would have to take back, and nothing is ever deleted: a failed roll-out leaves the new version saved and says why.
    /// </summary>
    private async Task RunReinstallAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var (app, actor) = (job.App, job.Actor);
        long? whole = await jobHistory.BeginAsync(actor, "app.install", app, null);
        try
        {
            await BeginAsync(job, "catalog");
            var data = catalog.Read();
            var entry = data.InstallOf(app) ?? throw new InstallFailure("not_found");
            var chosen = data.InstallVersion(app, time.GetUtcNow(), await RunningOfAsync(data, entry, app, stop)) ?? throw new InstallFailure(data.NoneBecause(app, time.GetUtcNow()));
            if (InstallRules.UnpinnedImage(entry, chosen) is not null) throw new InstallFailure("unpinned");
            var (netValues, netCode) = await NetValuesAsync(app, entry, stop);
            if (netCode is not null) throw new InstallFailure(netCode);
            var drifted = await drift.CheckAsync(actor, app, stop);  // one truth (decision 185): the reinstall starts from what runs
            var runs = await RefuseOlderAsync(data, entry, app, chosen.Version, stop);
            StackRow row;
            IReadOnlyList<StackException> granted;
            await using (var tx = await SqlTx.BeginAsync(db, stop))
            {
                row = await stacks.FindAsync(tx, app, stop) ?? throw new InstallFailure("not_installed");
                granted = await exceptions.GrantsAsync(tx, app, stop);
            }
            var given = entry.Exceptions.SelectMany(x => x.For(ImageRepo.OfCompose(InstallRules.Render(entry, chosen.Fingerprint, chosen.Images, netValues)))).ToList();   // an exception is given for the images of the file (decision 180)
            var missing = given.Where(x => !granted.Contains(x)).ToList();
            await EndAsync(job, "catalog", entry.Label + " " + chosen.Version);
            await JudgeRunsAsync(job, drifted, runs == chosen.Version);

            // the new file, and what a person or a tool changed in the running one (decision 226): known before anything is written. A reinstall of the catalog keeps the running settings as they are
            var running = await RunningVersionAsync(row, stop);
            var before = running?.Compose;                                  // a value the running file has for the proxy setting stays
            var made = InstallRules.Render(entry, chosen.Fingerprint, chosen.Images, netValues, before is null ? null : InstallRules.ProxyTrustedOf(before, entry.Service));
            var kept = new List<KeptEntry>();
            if (running is not null)
            {
                var (merged, changed) = await KeepOwnAsync(job, row, running, new FileSet(made, running.Env), stop);
                (made, kept) = (merged.Compose, changed);
            }
            string? newEnv = null;                                  // null keeps the env of the running version
            if (running is not null && entry.Database && InstallRules.LacksPoolSize(running.Env))
            {
                // the pool follows the role's real limit (a person may have changed it), the default's when the role cannot be read
                var real = shared.Source is { } source ? await DatabaseAdmin.ConnectionLimitAsync(source, app, stop) : null;
                newEnv = InstallRules.WithPoolSize(running.Env, DbLimits.PoolFor(real));
            }
            if (missing.Count > 0 && !job.AllowExceptions && !await WaitAsync(job, Open(job, new InstallQuestion("exceptions", null, null, missing)), stop)) throw new InstallFailure("not_confirmed");

            await BeginAsync(job, "stack");
            if (missing.Count > 0)
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                foreach (var x in missing) await exceptions.AddAsync(tx, Ids.New(), app, x, actor.Id.Length > 64 ? actor.Id[..64] : actor.Id, time.GetUtcNow(), "install", CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
            {
                await stacks.SetOwnNetworksAsync(tx, row.Id, entry.OwnsNetworks, CancellationToken.None);           // what the entry says now, before the check of the new file reads it
                await stacks.SetSharedDbAsync(tx, row.Id, entry.Database, CancellationToken.None);                 // a reinstall sets it for a stack that was installed before decision 153
                await tx.CommitAsync(CancellationToken.None);
            }
            var saved = await deploy.SaveAsync(actor, job.Client, app, made, newEnv, "reinstall " + chosen.Version, row.CurrentVersion, false, "app.reinstall", stop, wait: true, again: true);
            if (!saved.Ok) throw new InstallFailure(saved.Error!.Code);
            await EndAsync(job, "stack", StackDetail(saved.Value.Version, kept));
            await BeginAsync(job, "start");
            if (saved.Value.DeployError is { } failure) { await PutBackAsync(job, row, saved.Value.Version, failure, stop); throw new InstallFailure(failure); }
            await EndAsync(job, "start", "");
            if (InstallRules.ProxyTrustedAdded(before, entry.Compose, made, entry.Service)) await NoteProxyTrustedAsync(actor, app);

            job.Host = job.Request.Host ?? row.Address;
            if (job.Host is null)
            {
                // no address yet (the first install got none): ask like the first install does, a person's earlier "no" is not stored and must not be overridden
                if (await caddy.ConnectedAsync(stop))
                {
                    var proposal = await caddy.ProposalAsync(app, stop, InstallRules.Upstream(app, entry), SameAs(app, entry));
                    if (proposal.Ok && job.Request.AutoAddress) { job.Proposal = proposal.Value; job.Host = proposal.Value.Host; }
                    else if (proposal.Ok) { job.Proposal = proposal.Value; job.AddressAnswer = Open(job, new InstallQuestion("address", proposal.Value.Host, proposal.Value.Label, [])); }
                    else lock (job.Gate) job.Warnings.Add(proposal.Error!.Code);
                }
                if (job.AddressAnswer is null && job.Host is null) job.Reach = "none";
            }
            await AddressStepAsync(job, entry, stop);
            Finish(job, job.AddressOutcome ?? "ok");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailAsync(job, "unreachable", new Undo()); }
        catch (InstallFailure f) { await FailAsync(job, f.Code, new Undo()); }
        catch (Exception e)
        {
            log.LogWarning(e, "A reinstall failed");
            await FailAsync(job, "failed", new Undo());
        }
        finally { await Closing(job, whole); }
    }

    /// <summary>
    /// A renewal whose new version did not come up is put back to the version that ran, as an update is (decision 252): the version before is rolled out the way back (its data comes back where the roll-out took a copy). A stack with a health row is put
    /// back by its guard.
    /// </summary>
    private async Task PutBackAsync(Job job, StackRow row, int saved, string failure, CancellationToken stop)
    {
        if (deploy.HasHealthRow(row.Name) || failure is not ("not_running" or "tool_failed") || row.CurrentVersion is not { } before || before == saved) return;
        var back = await deploy.RestoreAsync(job.Actor, job.Client, row.Name, before, false, stop, wait: true, stepBack: true, wayBack: true);
        lock (job.Gate) job.Warnings.Add(back.Ok && back.Value!.DeployError is null ? "put_back" : "put_back_failed");
    }

    /// <summary>
    /// The values of the <c>{{net:...}}</c> words of an entry, read from Docker now (<see cref="InstallRules.FillNet"/>): null and no code when the entry has none. The code is <c>net_unknown</c> when a network or a value is missing (the reason goes to the log, never to a page)
    /// and <c>docker_unavailable</c> when Docker does not answer.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, string>? Values, string? Code)> NetValuesAsync(string app, CatalogInstall entry, CancellationToken ct)
    {
        var needs = InstallRules.NetNeeds(entry.Compose);
        if (needs.Count == 0) return (null, null);
        var nets = await docker.NetworksAsync(ct);
        var boxes = nets.Ok ? await docker.ContainersAsync(ct) : null;
        if (!nets.Ok || boxes is not { Ok: true }) return (null, "docker_unavailable");
        var fill = InstallRules.FillNet(needs, nets.Value!, boxes.Value!, app);
        if (fill.Reason is { } why) { log.LogInformation("Install of {App} refused (net_unknown): {Why}", app, why); return (null, "net_unknown"); }
        return (fill.Values, null);
    }

    /// <summary>What an install has made so far, so a failure takes back exactly that (<see cref="InstallRules.Undo"/>).</summary>
    private sealed class Undo { public bool Started, StackMade, DatabaseMade, LinkWritten, OidcMade; public string? LinkVolume, LinkFolder; public string Password = ""; public (string Host, int Port)? Server; }

    private async Task WriteStackAsync(Job job, CatalogInstall? entry, string composeText, string env, string version, Undo undo)
    {
        var actor = job.Actor;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            var id = await stacks.CreateAsync(tx, new NewStack(job.App, job.Request.Foreign is null ? "family" : "foreign", null, entry is { Database: true } ? DbNames.Database(job.App) : null), CancellationToken.None);
            await stacks.AddVersionAsync(tx, id, new NewVersion(composeText, env, job.Request.Foreign is null ? "install " + version : "foreign program", "person", actor.Id.Length > 64 ? actor.Id[..64] : actor.Id, actor.Chat), CancellationToken.None);
            if (entry is not null) { await stacks.SetOwnNetworksAsync(tx, id, entry.OwnsNetworks, CancellationToken.None); await stacks.SetSharedDbAsync(tx, id, entry.Database, CancellationToken.None); }   // before the check of the file reads them
            if (entry is not null && job.AllowExceptions)
                foreach (var x in entry.Exceptions.SelectMany(x => x.For(ImageRepo.OfCompose(composeText)))) await exceptions.AddAsync(tx, Ids.New(), job.App, x, actor.Id.Length > 64 ? actor.Id[..64] : actor.Id, time.GetUtcNow(), "install", CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
            undo.StackMade = true;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { throw new InstallFailure("exists"); }
    }

    /// <summary>
    /// The address step: Caddy is asked for the route and looked at until it is live. It is the last step and the app already runs, so no failure here takes the app back: the outcome says what happened (<c>ok_no_address</c> without a connection to Caddy or a
    /// choice, <c>ok_address_pending</c> while the certificate is not ready, <c>address_failed</c> when Caddy refuses or cannot be reached).
    /// </summary>
    private async Task AddressStepAsync(Job job, CatalogInstall entry, CancellationToken stop, string? upstreamOverride = null)
    {
        await BeginAsync(job, "address");
        if (!await caddy.ConnectedAsync(stop)) { job.AddressOutcome = "ok_no_address"; await EndAsync(job, "address", ""); return; }
        if (job.Host is null)
        {
            if (job.AddressAnswer is { } answer) await WaitAsync(job, answer, stop);
        }
        if (job.Reach == "none" || job.Host is null) { job.AddressOutcome = "ok_no_address"; await EndAsync(job, "address", ""); return; }
        string? kept;
        await using (var look = await SqlTx.BeginAsync(db, CancellationToken.None)) kept = (await stacks.FindAsync(look, job.App, CancellationToken.None))?.Reach;
        var reach = job.Request.HomeOnly ? "home" : InstallRules.Reach(job.Reach, kept, entry);      // a job that asked nobody never publishes (decision 209)
        var guarded = InstallRules.IsProtected(job.Protected, reach, entry);
        var upstream = upstreamOverride ?? InstallRules.Upstream(job.App, entry);
        await machine.RefreshAsync(stop);                                // the containers that were just started publish their ports now
        var sameAs = SameAs(job.App, entry);
        var adopt = false;
        // a fresh proposal with the real upstream and published port: only when it says adopt does the route carry adopt (an older Caddy may refuse a field it does not know)
        var fresh = await caddy.ProposalAsync(job.App, stop, upstream, sameAs);
        if (fresh.Ok && fresh.Value.Adopt)
        {
            if (job.Request.Host is null && job.Proposal is { } first && job.Host == first.Host) { job.Host = fresh.Value.Host; adopt = true; }       // Caddy's own name, now the plain one
            else if (fresh.Value.Host == job.Host && (job.Request.Host is null || sameAs is not null)) adopt = true;                                  // a host that was given needs a known port
        }
        // a connect with a host the caller typed (decision 194): the app runs already and the route goes to its real container, so the route always carries adopt and Caddy decides; it takes an owner's hand route on that host only when it points at this very container (same upstream), else it refuses as before
        if (!adopt && job.Kind == "connect" && job.Request.Host is not null && upstreamOverride is not null) adopt = true;
        var put = await caddy.PutRouteAsync(job.Host, upstream, reach, guarded, stop, adopt, adopt ? sameAs : null);
        if (!put.Ok) { job.AddressOutcome = "address_failed"; await FailStepAsync(job, "address", put.Error!.Code); return; }
        var state = put.Value;
        if (state.Adopted) lock (job.Gate) job.Adopted = true;
        var end = time.GetUtcNow() + timing.AddressWait;
        while (state.State is "asked" or "cert_pending" && time.GetUtcNow() < end)
        {
            await Task.Delay(timing.AddressPoll, time, stop);
            var look = await caddy.GetRouteAsync(job.Host, stop);
            if (look.Ok) state = look.Value;
            else if (look.Error!.Kind != ErrorKind.NotFound) { job.AddressOutcome = "address_failed"; await FailStepAsync(job, "address", look.Error.Code); return; }
        }
        lock (job.Gate) job.AddressState = state.State == "refused" ? "refused:" + state.Reason : state.State;
        if (state.State == "refused")
        {
            lock (job.Gate) job.Warnings.Add("caddy:" + (state.Reason ?? "refused"));        // Caddy's code, shown as data
            job.AddressOutcome = "address_failed"; await FailStepAsync(job, "address", "caddy_refused" + (state.Why is { } why ? ":" + why : "")); return;
        }
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            if (await stacks.FindAsync(tx, job.App, CancellationToken.None) is { } row)
            {
                await stacks.SetAddressAsync(tx, row.Id, job.Host, CancellationToken.None);
                if (job.Reach is "home" or "internet") await stacks.SetReachAsync(tx, row.Id, job.Reach, CancellationToken.None);       // an asked reach is kept (decision 190)
            }
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogWarning(e, "The address of an installed stack could not be written"); }
        job.AddressOutcome = state.State == "active" ? "ok" : "ok_address_pending";
        await EndAsync(job, "address", job.Adopted ? job.Host + " adopted" : job.Host);
    }

    /// <summary>
    /// The host port that the stack's app container publishes for the catalog port, as Caddy's <c>same_as</c> (":8090"); null when none is published (decision 172). A private address of this machine is Caddy's to judge.
    /// </summary>
    internal string? SameAs(string app, CatalogInstall entry)
    {
        var stack = machine.Current.Stacks.FirstOrDefault(s => s.Name == app);
        var map = stack?.Containers.Where(c => c.Service == entry.Service).SelectMany(c => c.Ports ?? [])
            .FirstOrDefault(p => p.Port == entry.Port && p.Proto == "tcp" && p.HostPort > 0);
        return map is null ? null : ":" + map.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // ---- taking back what a failed install made

    private async Task FailAsync(Job job, string code, Undo undo)
    {
        await FailStepAsync(job, job.CurrentStep, code);
        var plan = InstallRules.Undo(undo.Started, undo.StackMade, undo.DatabaseMade);
        try
        {
            if (plan.Down)
            {
                var folder = files.FolderOf(job.App);
                var down = await compose.DownAsync(job.App, Path.Combine(folder, "compose.yml"), Path.Combine(folder, ".env"), null, CancellationToken.None);
                if (!down.Ok) lock (job.Gate) job.Kept.Add("containers");
            }
            if (undo.LinkWritten && undo.LinkVolume is { } key && await volumes.DeleteFileAsync(job.App, key, undo.LinkFolder ?? "", InstallRules.LinkFile, CancellationToken.None) != "ok") lock (job.Gate) job.Kept.Add("link");
            if (plan.RemoveDatabase)
            {
                var removed = false;
                if (undo.Server is { } server && shared.Source is { } source && InstallRules.MayDropDatabase(undo.Started ? await DatabaseAdmin.CountRelationsAsync(server.Host, server.Port, job.App, undo.Password, CancellationToken.None) : null, undo.Started))
                {
                    removed = (await DatabaseAdmin.RemoveAsync(source, job.App, CancellationToken.None, log)).Ok;
                    if (!removed)
                    {
                        // a connection of the stopped app closes a moment later, and a busy server may refuse one step: one more try, as the uninstall does (decision 167)
                        await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None);
                        removed = (await DatabaseAdmin.RemoveAsync(source, job.App, CancellationToken.None, log)).Ok;
                    }
                }
                if (!removed) lock (job.Gate) job.Kept.Add("database");
                _ = databases.RefreshAsync(CancellationToken.None);
            }
            if (plan.Forget) await ForgetStackAsync(job.App);
            if (undo.OidcMade && !(await hubClient.DeleteOidcClientAsync(job.App, CancellationToken.None)).Ok) lock (job.Gate) job.Kept.Add("oidc");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Taking back a failed install did not go through");
            lock (job.Gate) { if (!job.Kept.Contains("stack")) job.Kept.Add("stack"); }
        }
        Finish(job, code);
    }

    private async Task ForgetStackAsync(string app)
    {
        await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
        {
            if (await stacks.FindAsync(tx, app, CancellationToken.None) is { } row) await stacks.DeleteAsync(tx, row.Id, CancellationToken.None);
            await exceptions.RemoveOfStackAsync(tx, app, CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        files.Remove(app);
    }

    // ---- an uninstall

    private async Task RunUninstallAsync(Job job)
    {
        var stop = lifetime.ApplicationStopping;
        var app = job.App;
        long? whole = await jobHistory.BeginAsync(job.Actor, "app.uninstall", app, null);
        try
        {
            StackRow row;
            (Guid Id, string Name)? sourced;
            var hadClient = false;
            await using (var tx = await SqlTx.BeginAsync(db, stop))
            {
                row = await stacks.FindAsync(tx, app, stop) ?? throw new InstallFailure("not_found");
                sourced = await stacks.SourceOfAsync(tx, app, stop);
                if (sourced is not null && row.CurrentVersion is { } now && await stacks.VersionAsync(tx, row.Id, now, stop) is { } running) hadClient = EnvFile.Parse(running.Env).Vars.Any(v => v.Name == StoreEntryRules.ClientIdName);
            }

            await BeginAsync(job, "address");
            if (row.Address is { } host && await caddy.ConnectedAsync(stop))
            {
                var gone = await caddy.DeleteRouteAsync(host, stop);
                if (gone.Ok) await EndAsync(job, "address", host);
                else { lock (job.Gate) job.Warnings.Add("address_kept"); await FailStepAsync(job, "address", gone.Error!.Code); }
            }
            else await EndAsync(job, "address", row.Address is null ? "" : "caddy_not_connected");

            var dataVolumes = job.Request.DeleteData ? await StackVolumesAsync(app, stop) : [];       // read while the containers still say which volumes they use
            await BeginAsync(job, "stop");
            var folder = files.FolderOf(app);
            if (row.CurrentVersion is { } current)
            {
                StackVersion? v;
                await using (var tx = await SqlTx.BeginAsync(db, stop)) v = await stacks.VersionAsync(tx, row.Id, current, stop);
                var paths = v is null ? null : files.Write(app, v.Compose, v.Env);
                var down = await compose.DownAsync(app, paths?.Compose ?? Path.Combine(folder, "compose.yml"), paths?.Env ?? Path.Combine(folder, ".env"), null, stop);
                if (!down.Ok) throw new InstallFailure(down.Code == "unavailable" ? "compose_unavailable" : "tool_failed");
            }
            await EndAsync(job, "stop", "");

            await BeginAsync(job, "forget");
            if (sourced is not null && hadClient && !(await hubClient.DeleteOidcClientAsync(app, stop)).Ok) lock (job.Gate) job.Warnings.Add("oidc_kept");     // the hub is not asked twice and not waited for: the app is going either way
            await ForgetStackAsync(app);
            await EndAsync(job, "forget", "");
            var dataLeft = false;
            if (job.Request.DeleteData) dataLeft = !await DeleteDataAsync(job, row, dataVolumes, stop);
            else lock (job.Gate) { job.Kept.Add("volumes"); if (row.Database is not null) job.Kept.Add("database"); }
            Finish(job, dataLeft ? "data_left" : "ok");                      // the app is gone either way; data_left says a part of its data is still there (Kept names it)
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { await FailStepAsync(job, job.CurrentStep, "unreachable"); Finish(job, "unreachable"); }
        catch (InstallFailure f) { await FailStepAsync(job, job.CurrentStep, f.Code); Finish(job, f.Code); }
        catch (Exception e)
        {
            log.LogWarning(e, "An uninstall failed");
            await FailStepAsync(job, job.CurrentStep, "failed"); Finish(job, "failed");
        }
        finally { await Closing(job, whole); }
    }

    /// <summary>
    /// The step <c>data</c> of an uninstall that was asked to delete the data (confirmed by the caller): every volume of the app goes with a copy made first (a volume without a copy is never deleted here), then the database and its user. What cannot go stays
    /// and is named in <see cref="Job.Kept"/>; the step then says why. The app is gone already, so a failure here changes nothing else.
    /// </summary>
    private async Task<bool> DeleteDataAsync(Job job, StackRow row, IReadOnlyList<string> volumeNames, CancellationToken stop)
    {
        await BeginAsync(job, "data");
        string? failure = null;
        var keepVolumes = false;
        foreach (var name in volumeNames)
        {
            var done = await storage.DeleteVolumeAsync(name, true, Guid.NewGuid(), _ => { }, stop);
            if (!done.Ok && done.Code != "not_found") { keepVolumes = true; failure ??= done.Code; }          // a volume that is gone already is what was asked
        }
        var keepDatabase = false;
        if (row.Database is not null)
        {
            Result<None> removed = shared.Source is { } source ? await DatabaseAdmin.RemoveAsync(source, job.App, stop, log) : Error.Conflict("db_not_configured", "No shared database server.");
            if (!removed.Ok && removed.Error!.Code is "db_left" or "db_failed" or "db_in_use" && shared.Source is { } again)
            {
                // the app's last connections close a moment after its containers stop, and a busy server may refuse one step: one more try (what is gone stays gone)
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
                removed = await DatabaseAdmin.RemoveAsync(again, job.App, stop, log);
            }
            if (!removed.Ok) { keepDatabase = true; failure ??= removed.Error!.Code; }
            _ = databases.RefreshAsync(CancellationToken.None);
        }
        lock (job.Gate) { if (keepVolumes) job.Kept.Add("volumes"); if (keepDatabase) job.Kept.Add("database"); }
        if (failure is null) await EndAsync(job, "data", "");
        else await FailStepAsync(job, "data", failure);
        return failure is null;
    }

    // ---- steps, history, the end

    private readonly ConcurrentDictionary<string, long?> _lines = new();

    private async Task BeginAsync(Job job, string key)
    {
        lock (job.Gate) { job.CurrentStep = key; job.Steps = [.. job.Steps.Select(s => s.Key == key ? s with { State = StepState.Run } : s)]; }
        _lines[job.Id + ":" + key] = await jobHistory.BeginAsync(job.Actor, "install.step." + key, job.App, null);
        Tell(job);
    }

    private async Task EndAsync(Job job, string key, string detail)
    {
        lock (job.Gate) { job.CurrentStep = null; job.Steps = [.. job.Steps.Select(s => s.Key == key ? s with { State = StepState.Done, Detail = detail } : s)]; }
        if (_lines.TryRemove(job.Id + ":" + key, out var line)) await jobHistory.EndAsync(line, "ok");
        Tell(job);
    }

    private async Task FailStepAsync(Job job, string? key, string code)
    {
        if (key is null) return;
        lock (job.Gate) job.Steps = [.. job.Steps.Select(s => s.Key == key && s.State == StepState.Run ? s with { State = StepState.Failed, Detail = code } : s)];
        if (_lines.TryRemove(job.Id + ":" + key, out var line)) await jobHistory.EndAsync(line, HistoryWord(code));
        Tell(job);
    }

    /// <summary>The words of a failure that the history page knows; a success stays "ok", the rest is "failed" (the step's detail on the job's page has the exact code).</summary>
    private static string HistoryWord(string code) => code == "ok" ? "ok" : DockerApp.History.HistoryRules.Failures.Contains(code.Split(':')[0]) ? code.Split(':')[0] : "failed";

    /// <summary>Records how the work ended; a later ending (a failure while taking back) replaces the outcome and keeps the time. It is published by <see cref="Closing"/>.</summary>
    private void Finish(Job job, string outcome)
    {
        lock (job.Gate) job.Ending = (outcome, job.Ending?.At ?? time.GetUtcNow());
    }

    private async Task Closing(Job job, long? whole)
    {
        Close(job);
        lock (job.Gate) job.Ending ??= ("failed", time.GetUtcNow());   // an install that ended in no other way
        var (outcome, ended) = job.Ending!.Value;
        var ok = outcome is "ok" or "ok_no_address" or "ok_address_pending" or "address_failed";
        try
        {
            try { await audit.AddAsync(job.Person, ok ? DoneEvent : FailedEvent, job.Client, job.Kind + " " + job.App + ": " + outcome + (job.Adopted ? " (adopted)" : "") + (job.Kept.Count > 0 ? " (kept " + string.Join(", ", job.Kept) + ")" : ""), CancellationToken.None); }
            catch (Exception e) { log.LogError(e, "The line of the security history for the end of an install could not be written"); }
            await jobHistory.EndAsync(whole, HistoryWord(outcome == "address_failed" || outcome.StartsWith("ok", StringComparison.Ordinal) ? "ok" : outcome));
            try { await machine.RefreshAsync(CancellationToken.None); }
            catch (Exception e) { log.LogWarning(e, "Looking at the machine after an install failed"); }
            if (job.Kind == "install" && _renewals.ContainsKey(job.App)) await LookRenewalAsync(job.App, CancellationToken.None);       // (decision 252) what stopped a renewal may be gone now
        }
        finally { Publish(job, outcome, ended); }                  // whatever the closing work did, the job does not stay running
    }

    private void Publish(Job job, string outcome, DateTimeOffset ended)
    {
        lock (job.Gate) { job.Finished = ended; job.Outcome = outcome; }
        Tell(job);
    }

    private void Tell(Job job) => hub.PublishRegion(LiveNames.InstallTopic(job.Id), LiveNames.RegionInstall);

    /// <summary>A page that has just been opened has not joined the live stream yet: it is told again every second while the job runs and four times after (as the action runner does).</summary>
    private async Task HeartbeatAsync(Job job)
    {
        try
        {
            for (int beat = 0, after = 0; beat < 2000 && after < 4; beat++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), lifetime.ApplicationStopping);
                Tell(job);
                if (job.View().Done) after++;
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Forget()
    {
        var old = _jobs.Values.Where(j => j.Outcome is not null && time.GetUtcNow() - j.Started > KeepFor).Select(j => j.Id).ToList();
        foreach (var id in old) _jobs.TryRemove(id, out _);
        foreach (var id in _jobs.Values.Where(j => j.Outcome is not null).OrderByDescending(j => j.Started).Skip(KeepJobs).Select(j => j.Id).ToList()) _jobs.TryRemove(id, out _);
    }
}
