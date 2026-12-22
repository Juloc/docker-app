using System.Globalization;
using Base.Core;
using Base.Data;
using Base.Ui;
using Base.Web;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.History;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Images;

/// <summary>
/// Builds images on this machine (decision 208): one at a time, the others wait in order. A build is a job with four steps (<c>fetch</c>, <c>read</c>, <c>build</c>, <c>save</c>), runs on the engine's classic builder under the limits of <see cref="BuildLimits"/>
/// and is tagged only at the end, after the tag rules were asked again. A build that does not end well leaves no container and no image of its own.
/// </summary>
public sealed class BuildDesk(DockerEngine engine, DockerAccess docker, BuildStore store, StackStore stacks, DeployDesk deploy, BuildContext context, BuildLimits limits, JobRuns runs, JobHistory history, LiveHub hub, TimeProvider time,
    NpgsqlDataSource db, IConfiguration configuration, IHostApplicationLifetime lifetime, ILogger<BuildDesk> log)
{
    public const string JobKind = "image-build", HistoryAction = "image.build";
    public static readonly JobStepDef[] JobSteps = [new(BuildWords.StepFetch, 1), new(BuildWords.StepRead, 1), new(BuildWords.StepBuild, 10), new(BuildWords.StepSave, 1)];

    private sealed class Item
    {
        public required RecipeRow Recipe;
        public required long Build, Job;
        public required Actor Actor;
        public required BuildLog Log;
        // never disposed: a stop may come while the build ends, and a source without a timer holds nothing
        public readonly CancellationTokenSource Stop = new();
        public bool Stopped;
        public string Step = BuildWords.StepFetch;
    }

    /// <summary>A failure with a fixed code (the build's <c>code</c>; the job's outcome is <c>ib_&lt;code&gt;</c>).</summary>
    private sealed class Fail(string code) : Exception(code);

    private readonly SemaphoreSlim _start = new(1, 1);
    private readonly object _gate = new();
    private readonly List<Item> _waiting = [];
    private Item? _current;
    private bool _pumping;
    private Task _pump = Task.CompletedTask;

    /// <summary>The work that is going (the tests wait for it).</summary>
    public Task Idle { get { lock (_gate) return _pump; } }

    private string Folder => Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data", "builds");

    // ---- the tag rules

    /// <summary>
    /// Why this recipe's name and tag may not be written now, or null: <c>tag_protected</c> (the app's own image), <c>tag_in_use</c> (a running container, or a kept or core stack, uses the tag and the image there did not come from this recipe),
    /// <c>build_engine</c> (Docker does not answer: nothing is guessed).
    /// </summary>
    public async Task<string?> TagRefusalAsync(RecipeRow recipe, CancellationToken ct)
    {
        var last = recipe.Name[(recipe.Name.LastIndexOf('/') + 1)..];
        if (last == ComposeContext.SelfStack || last.StartsWith(ComposeContext.SelfStack + "-", StringComparison.Ordinal) || last.StartsWith(ComposeContext.SelfStack + "_", StringComparison.Ordinal)) return "tag_protected";
        var wanted = BuildRules.Canonical(recipe.Image);
        var containers = await engine.ContainerImagesAsync(ct);
        var found = await engine.FindImageAsync(recipe.Image, ct);
        if (!containers.Ok || !found.Ok && found.Code != "not_found") return "build_engine";
        var existing = found.Ok ? found.Value!.Id : null;

        List<StackRow> kept;
        Dictionary<string, string> composes;
        List<(string Image, string Id)> built;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            kept = await stacks.WithCurrentVersionAsync(tx, ct);
            composes = await stacks.CurrentComposesAsync(tx, ct);
            built = await store.BuiltAsync(tx, recipe.Id, ct);
        }
        var self = docker.OwnContainerId;
        foreach (var c in containers.Value!)
            if ((c.Project == ComposeContext.SelfStack || self is not null && c.Id.StartsWith(self, StringComparison.Ordinal)) && (BuildRules.Canonical(c.Image) == wanted || existing is not null && c.ImageId == existing)) return "tag_protected";
        if (existing is null ? built.Any(b => BuildRules.Canonical(b.Image) == wanted) : built.Any(b => b.Id == existing)) return null;
        var names = kept.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var used = containers.Value!.Any(c => (c.State == "running" || c.Project is { } p && (names.Contains(p) || deploy.IsCore(p))) && BuildRules.Canonical(c.Image) == wanted)
            || composes.Values.Any(text => BuildRules.ComposeUses(text, recipe.Name, recipe.Tag));
        return used ? "tag_in_use" : null;
    }

    // ---- start and stop

    public async Task<Result<BuildStarted>> StartAsync(Actor actor, Guid person, Guid id, string? revision, CancellationToken ct)
    {
        RecipeRow? recipe;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) recipe = await store.FindAsync(tx, id, ct);
        if (recipe is null) return Error.NotFound();
        if (BuildRules.Revision(recipe) != revision) return Error.Conflict("recipe_changed", "The recipe is not the one that was looked at. Read it again.");
        if (recipe.Place != BuildWords.Machine) return Error.Conflict("build_place_not_yet", "Only building on this machine works yet.");
        var machine = await engine.LimitsAsync(ct);
        if (!machine.Ok) return Error.Conflict("build_engine", "Docker does not answer.");
        if (!machine.Value!.CanLimitMemory) return Error.Conflict("build_no_limits", "This machine cannot hold a memory limit, so nothing is built on it.");
        if (await TagRefusalAsync(recipe, ct) is { } refused) return Error.Conflict(refused, "This name and tag may not be built now.");

        await _start.WaitAsync(ct);
        try
        {
            lock (_gate)
            {
                if (_current?.Recipe.Id == id || _waiting.Any(w => w.Recipe.Id == id)) return Error.Conflict("build_running", "This recipe is being built or waits already.");
                if (_waiting.Count >= limits.QueueLength) return Error.Conflict("build_queue_full", "Too many builds are waiting.");
            }
            long build, job;
            await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
            {
                build = await store.QueueAsync(tx, id, recipe.Image, actor.Kind, actor.Id, CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            job = await runs.StartAsync(JobKind, "Build " + recipe.Image, JobSteps, id.ToString(), person.ToString(), CancellationToken.None);
            await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
            {
                await store.SetJobAsync(tx, build, job, CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            string state;
            lock (_gate)
            {
                state = _current is null && _waiting.Count == 0 ? BuildWords.Running : BuildWords.Queued;
                var topic = LiveNames.ImageBuildTopic(build.ToString(CultureInfo.InvariantCulture));
                _waiting.Add(new Item { Recipe = recipe, Build = build, Job = job, Actor = actor, Log = new BuildLog(time) { Added = l => hub.PublishLog(topic, l.Text, l.At, l.Error ? "error" : "info") } });
                if (!_pumping)
                {
                    _pumping = true;
                    _pump = Task.Run(PumpAsync, CancellationToken.None);
                }
            }
            return new BuildStarted(id, build, job, recipe.Image, state);
        }
        finally { _start.Release(); }
    }

    /// <summary>Stops the recipe's build: a waiting one is taken out, a running one is cancelled and cleaned up.</summary>
    public async Task<Result<BuildStopped>> StopAsync(Guid id, CancellationToken ct)
    {
        Item? waiting;
        lock (_gate)
        {
            waiting = _waiting.FirstOrDefault(w => w.Recipe.Id == id);
            if (waiting is not null) _waiting.Remove(waiting);
            else if (_current is { } now && now.Recipe.Id == id)
            {
                now.Stopped = true;
                now.Stop.Cancel();
                return new BuildStopped(id, now.Build, "stopping");
            }
        }
        if (waiting is null) return Error.Conflict("build_not_running", "No build of this recipe is running or waiting.");
        await CloseAsync(waiting, BuildWords.Stopped, null, null, null, null);
        return new BuildStopped(id, waiting.Build, BuildWords.Stopped);
    }

    /// <summary>The log and step of a build that runs now, else null.</summary>
    public BuildLog? Live(long build)
    {
        lock (_gate) return _current?.Build == build ? _current.Log : null;
    }

    // ---- the work

    private async Task PumpAsync()
    {
        while (true)
        {
            Item item;
            lock (_gate)
            {
                _current = null;
                if (_waiting.Count == 0 || lifetime.ApplicationStopping.IsCancellationRequested) { _pumping = false; return; }
                item = _waiting[0];
                _waiting.RemoveAt(0);
                _current = item;
            }
            try { await RunAsync(item); }
            catch (Exception e) { log.LogError(e, "A build could not be closed"); }
        }
    }

    private async Task RunAsync(Item item)
    {
        var recipe = item.Recipe;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(item.Stop.Token, lifetime.ApplicationStopping);
        cancel.CancelAfter(limits.Time);
        var ct = cancel.Token;
        var line = await history.BeginAsync(item.Actor, HistoryAction, null, recipe.Image);
        var tar = Path.Combine(Folder, item.Build.ToString(CultureInfo.InvariantCulture) + ".tar");
        var state = BuildWords.Failed;
        string? code = null, imageId = null;
        long? size = null;
        try
        {
            await using (var tx = await SqlTx.BeginAsync(db, ct))
            {
                await store.RunningAsync(tx, item.Build, time.GetUtcNow(), ct);
                await tx.CommitAsync(ct);
            }

            await StepAsync(item, BuildWords.StepFetch, ct);
            byte[]? archive = null;
            if (recipe.Source == BuildWords.GitHub)
            {
                item.Log.Add("Fetching " + recipe.Url + " (branch " + recipe.Branch + (recipe.Folder!.Length > 0 ? ", folder " + recipe.Folder : "") + ")");
                (archive, var error) = await context.ArchiveAsync(recipe.Url!, recipe.Branch!, ct);
                if (archive is null) { item.Log.Add("Fetch failed: " + error, true); throw new Fail("fetch_failed"); }
            }
            await runs.StepAsync(item.Job, BuildWords.StepFetch, "done", ct);

            await StepAsync(item, BuildWords.StepRead, ct);
            var text = recipe.Dockerfile;
            if (archive is not null)
            {
                (text, var error) = BuildContext.ReadDockerfile(archive, recipe.Folder!);
                if (text is null) throw new Fail(error!);
            }
            var label = string.Create(CultureInfo.InvariantCulture, $"LABEL {BuildRules.BuildLabel}=\"{item.Build}\" {BuildRules.RecipeLabel}=\"{recipe.Id}\"");
            var read = BuildRules.Read(text!, label);
            if (read.Error is { } no) throw new Fail(no);
            item.Log.Of(read, text!);
            Directory.CreateDirectory(Folder);
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.ReadWrite };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using var file = new FileStream(tar, options);
            if (context.WriteTar(file, read.Text, archive, recipe.Folder ?? "") is { } bad) throw new Fail(bad);
            file.Position = 0;
            await runs.StepAsync(item.Job, BuildWords.StepRead, "done", ct);

            await StepAsync(item, BuildWords.StepBuild, ct);
            if (await TagRefusalAsync(recipe, ct) is { } refused) throw new Fail(refused);
            var machine = await engine.LimitsAsync(ct);
            if (!machine.Ok) throw new Fail("build_engine");
            if (!machine.Value!.CanLimitMemory) throw new Fail("build_no_limits");
            var layers = new Dictionary<string, string>(StringComparer.Ordinal);
            var built = await engine.BuildImageAsync(file, BuildLimits.Memory(machine.Value.Memory), limits.CpuShares, async m =>
            {
                if (m.ImageId is { } made) imageId = made;
                if (m.Error is { } error) item.Log.Add(error.TrimEnd(), true);
                else if (m.Stream is { } piece)
                {
                    if (item.Log.Feed(piece) && item.Log is { Step: { } n, Steps: { } of }) await runs.ProgressAsync(item.Job, BuildWords.StepBuild, n - 1, of, null, ct);
                }
                // the pull of a base image: one line when a layer says something new, never the progress bars
                else if (m is { Status: { } status, Layer: { Length: <= 64 } layer } && layers.GetValueOrDefault(layer) != status && layers.Count < 200)
                {
                    layers[layer] = status;
                    item.Log.Add(status + " " + layer);
                }
            }, ct);
            item.Log.Flush();
            ct.ThrowIfCancellationRequested();
            if (!built.Ok || imageId is null) throw new Fail(built.Code == "unreachable" ? "build_engine" : "build_failed");
            await runs.StepAsync(item.Job, BuildWords.StepBuild, "done", ct);

            await StepAsync(item, BuildWords.StepSave, ct);
            if (await TagRefusalAsync(recipe, ct) is { } taken) throw new Fail(taken);
            if (!(await engine.TagImageAsync(imageId, recipe.Name, recipe.Tag, ct)).Ok) throw new Fail("save_failed");
            size = (await engine.FindImageAsync(recipe.Image, ct)).Value?.Size;
            await runs.StepAsync(item.Job, BuildWords.StepSave, "done", ct);
            state = BuildWords.Ok;
            await RemoveOlderAsync(recipe.Id, imageId);
        }
        catch (Fail e) { code = e.Message; }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
            (state, code) = item.Stopped ? (BuildWords.Stopped, null) : lifetime.ApplicationStopping.IsCancellationRequested ? (BuildWords.Interrupted, "interrupted") : (BuildWords.Failed, "timeout");
        }
        catch (Exception e)
        {
            log.LogError(e, "A build failed");
            code = "failed";
        }
        finally
        {
            item.Log.Flush();
            try { File.Delete(tar); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The file of a build's context could not be removed"); }
            try
            {
                using var sweep = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                await engine.SweepBuildAsync(item.Build, state == BuildWords.Ok ? imageId : null, sweep.Token);
            }
            catch (OperationCanceledException) { log.LogWarning("The leftovers of a build could not all be removed in time"); }
            await CloseAsync(item, state, code, state == BuildWords.Ok ? imageId : null, size, line);
        }
    }

    /// <summary>The images of the recipe's earlier builds that have no name any more go, when nothing uses them (Docker refuses one that a container or another image needs; a stack pinned to one by its id keeps it).</summary>
    private async Task RemoveOlderAsync(Guid recipe, string made)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            List<(string Image, string Id)> built;
            Dictionary<string, string> composes;
            await using (var tx = await SqlTx.BeginAsync(db, limit.Token))
            {
                built = await store.BuiltAsync(tx, recipe, limit.Token);
                composes = await stacks.CurrentComposesAsync(tx, limit.Token);
            }
            foreach (var id in built.Select(b => b.Id).Distinct(StringComparer.Ordinal).Where(id => id != made))
                if (!composes.Values.Any(text => text.Contains(id, StringComparison.Ordinal))) await engine.RemoveUntaggedAsync(id, limit.Token);
        }
        // the build is done: what could not be tidied up stays for the clean-up
        catch (Exception e) when (e is OperationCanceledException or NpgsqlException or InvalidOperationException) { log.LogWarning("An older image of a build could not be removed"); }
    }

    private async Task StepAsync(Item item, string step, CancellationToken ct)
    {
        item.Step = step;
        await runs.StepAsync(item.Job, step, "running", ct);
    }

    private async Task CloseAsync(Item item, string state, string? code, string? imageId, long? size, long? historyLine)
    {
        await using (var tx = await SqlTx.BeginAsync(db, CancellationToken.None))
        {
            await store.EndAsync(tx, item.Build, state, time.GetUtcNow(), size, imageId, state == BuildWords.Ok ? null : item.Step, code, item.Log.Snapshot().Lines, CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        if (state == BuildWords.Failed) await runs.StepAsync(item.Job, item.Step, "failed", CancellationToken.None);
        await runs.EndAsync(item.Job, state switch { BuildWords.Ok => "ok", BuildWords.Stopped => "cancelled", BuildWords.Interrupted => "interrupted", _ => "ib_" + code }, CancellationToken.None);
        await history.EndAsync(historyLine, state switch { BuildWords.Ok => "ok", BuildWords.Stopped => "cancelled", BuildWords.Interrupted => "interrupted", _ => code == "timeout" ? "timeout" : "failed:" + code });
    }

    // ---- at the start

    /// <summary>For the start of the app: every build left waiting or running is <c>interrupted</c>. Returns their ids, whose leftovers <see cref="SweepAsync"/> removes.</summary>
    public async Task<IReadOnlyList<long>> MarkInterruptedAsync(CancellationToken ct)
    {
        List<long> ids;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            ids = await store.InterruptAsync(tx, time.GetUtcNow(), ct);
            await tx.CommitAsync(ct);
        }
        foreach (var (job, _) in await db.QueryAsync("select id, 1 from job_runs where kind = $1 and state = 'running'", r => (r.GetInt64(0), 0), ct, JobKind))
            await runs.EndAsync(job, "interrupted", ct);
        return ids;
    }

    public async Task SweepAsync(IReadOnlyList<long> builds, CancellationToken ct)
    {
        foreach (var build in builds)
        {
            try { File.Delete(Path.Combine(Folder, build.ToString(CultureInfo.InvariantCulture) + ".tar")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            await engine.SweepBuildAsync(build, null, ct);
        }
    }
}
