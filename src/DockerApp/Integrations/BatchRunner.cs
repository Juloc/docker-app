using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Batches;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>
/// Does one thing to several (slice 3b, decision 70) as a chain of the ordinary jobs: one job for each target, one after the other, each with its own steps, its own lines of the security history and of the history (so a refusal of one is that one's
/// line, and the others go on). It waits while another action holds the one writing slot (up to two minutes for each target). The batch lives in memory for an hour, like a job; its page is told after every step. One batch at a time.
/// </summary>
public sealed class BatchRunner(ActionRunner runner, MachineSnapshot machine, LiveHub hub, TimeProvider time, ILogger<BatchRunner> log, IHostApplicationLifetime lifetime)
{
    private const int KeepBatches = 10, BusyTries = 120;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1), Poll = TimeSpan.FromMilliseconds(300);

    private sealed class Batch
    {
        public required string Id, Scope, Verb, Person;
        public required DateTimeOffset Started;
        public readonly object Gate = new();
        public required List<BatchItem> Items;
        public DateTimeOffset? Finished;

        public BatchView View() { lock (Gate) return new BatchView(Id, Scope, Verb, Person, [.. Items], Started, Finished); }
    }

    private readonly ConcurrentDictionary<string, Batch> _batches = new();
    private readonly object _start = new();

    public BatchView? Find(string id) => _batches.TryGetValue(id, out var batch) ? batch.View() : null;

    public BatchView? Running => _batches.Values.Select(b => b.View()).FirstOrDefault(v => !v.Done);

    /// <summary>Starts a batch: its id, or a fixed code (<c>bad_value</c>, <c>busy</c> when another batch runs).</summary>
    public (string? Id, string? Code) Start(Actor actor, string? address, string scope, string verb, IReadOnlyList<string> targets)
    {
        if (BulkRules.Check(scope, verb, targets) is { } bad) return (null, bad);
        var view = machine.Current;
        Batch batch;
        lock (_start)
        {
            if (Running is not null) return (null, "busy");
            batch = new Batch
            {
                Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Scope = scope, Verb = verb, Person = actor.Id, Started = time.GetUtcNow(),
                Items = [.. targets.Select(t => new BatchItem(t, BulkRules.Label(view, scope, t), StepState.Wait, null, null))],
            };
            _batches[batch.Id] = batch;
        }
        Forget();
        _ = Task.Run(() => RunAsync(batch, actor, address));
        _ = Task.Run(() => HeartbeatAsync(batch));
        return (batch.Id, null);
    }

    private static JobSpec SpecOf(string scope, string verb, string target) => new(scope, verb, target) { Batch = true };

    private async Task RunAsync(Batch batch, Actor actor, string? address)
    {
        var stop = lifetime.ApplicationStopping;
        try
        {
            for (var i = 0; i < batch.Items.Count; i++)
            {
                var item = batch.Items[i];
                Set(batch, i, item with { State = StepState.Run });
                string? jobId = null, code = null;
                for (var tries = 0; tries < BusyTries; tries++)
                {
                    (jobId, code) = await runner.StartAsync(actor, address, SpecOf(batch.Scope, batch.Verb, item.Target), stop);
                    if (code != "busy") break;
                    await Task.Delay(TimeSpan.FromSeconds(1), stop);
                }
                if (jobId is null) { Set(batch, i, item with { State = StepState.Failed, Code = ActionPlan.Word(code ?? "failed") }); continue; }
                Set(batch, i, item with { State = StepState.Run, JobId = jobId });
                ActionView? ended;
                while ((ended = runner.Find(jobId)) is { Done: false }) await Task.Delay(Poll, stop);
                var outcome = ended?.Outcome ?? "failed";
                Set(batch, i, item with { State = outcome == "ok" ? StepState.Done : StepState.Failed, Code = outcome == "ok" ? null : ActionPlan.Word(outcome), JobId = jobId });
            }
        }
        catch (OperationCanceledException)
        {
            lock (batch.Gate)
                for (var i = 0; i < batch.Items.Count; i++)
                    if (batch.Items[i].State is StepState.Wait or StepState.Run) batch.Items[i] = batch.Items[i] with { State = StepState.Failed, Code = "cancelled" };
        }
        catch (Exception e)
        {
            log.LogWarning(e, "A batch failed");
            lock (batch.Gate)
                for (var i = 0; i < batch.Items.Count; i++)
                    if (batch.Items[i].State is StepState.Wait or StepState.Run) batch.Items[i] = batch.Items[i] with { State = StepState.Failed, Code = "failed" };
        }
        lock (batch.Gate) batch.Finished = time.GetUtcNow();
        Tell(batch);
    }

    private void Set(Batch batch, int index, BatchItem item)
    {
        lock (batch.Gate) batch.Items[index] = item;
        Tell(batch);
    }

    /// <summary>A page that has just been opened may miss a step: it is told again every second while the batch runs and four times after it (as the page of a job is).</summary>
    private async Task HeartbeatAsync(Batch batch)
    {
        try
        {
            for (int beat = 0, after = 0; beat < 7200 && after < 4; beat++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), lifetime.ApplicationStopping);
                Tell(batch);
                if (batch.View().Done) after++;
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Tell(Batch batch) => hub.PublishRegion(LiveNames.BatchTopic(batch.Id), LiveNames.RegionBatch);

    private void Forget()
    {
        var old = _batches.Values.Where(b => b.Finished is not null && time.GetUtcNow() - b.Started > KeepFor).Select(b => b.Id).ToList();
        foreach (var id in old) _batches.TryRemove(id, out _);
        foreach (var id in _batches.Values.Where(b => b.Finished is not null).OrderByDescending(b => b.Started).Skip(KeepBatches).Select(b => b.Id).ToList()) _batches.TryRemove(id, out _);
    }
}
