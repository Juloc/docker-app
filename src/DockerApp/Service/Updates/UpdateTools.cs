using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Updates;

// The tools an AI updates apps with (decisions 235 and 236): two reads that hold fixed words only, update_apps (no question: the newest version of the same source) and update_unproven (the person is asked every time, for one app where "newer" cannot be told).

/// <summary>Which apps have an update, from the last check: app, running and new version in a fixed form, state as a fixed word. No notes, no registry error, no free text.</summary>
[Tool(Main = true)]
public sealed class ReadUpdateList(UpdateScanner scanner, StackStore stacks, MachineSnapshot machine, CatalogFile catalog, TimeProvider time) : Service<None, UpdateListView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false };

    protected override async ValueTask<Result<UpdateListView>> Run(Call<None> c)
    {
        var scan = scanner.Current;
        var composes = scan.Candidates.Count > 0 ? await stacks.CurrentComposesAsync(c.Sql, c.Ct) : [];
        var candidates = UpdateRules.Fitting(scan.Candidates, composes);
        var data = catalog.Read();
        var names = candidates.Select(x => x.Stack).Concat(scan.Others.Select(r => r.Candidate.Stack)).Concat(scan.Problems.Select(p => p.Stack)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var rows = new List<UpdateListRow>();
        foreach (var stack in names)
        {
            var boxes = machine.Current.Stacks.FirstOrDefault(s => s.Name == stack)?.Containers ?? [];
            IReadOnlyList<RunningImage> Running(string service) => [.. boxes.Where(b => b.Service == service && b.Running).Select(b => new RunningImage(b.Service, b.Image, b.Fingerprints))];
            var verdict = UpdatePlanner.Verdict(stack, scan, candidates, Running, data.Versions, scanner.Failures, time.GetUtcNow(), asked: false);
            if (candidates.FirstOrDefault(x => x.Stack == stack) is { } first)
            {
                var runs = first.Source == "catalog" ? first.From : ImageRef.Parse(Running(first.Service).FirstOrDefault()?.Image)?.Tag;
                rows.Add(new UpdateListRow(stack, UpdateJudge.VersionForm(runs), UpdateJudge.VersionForm(first.To.Split(' ')[0]), first.Core ? "core" : verdict.Word));
            }
            else if (scan.Others.FirstOrDefault(r => r.Candidate.Stack == stack) is { } other)
                rows.Add(new UpdateListRow(stack, UpdateJudge.VersionForm(other.State == "runs_other" ? other.Candidate.To : other.Candidate.From), null, verdict.Word));
            else rows.Add(new UpdateListRow(stack, null, null, verdict.Word));
        }
        return new UpdateListView(scan.Made ? scan.At : null, rows);
    }
}

/// <summary>How the run of updates that goes on (else the last one) stands: per app a state, a step and a result, all fixed words.</summary>
[Tool(Main = true)]
public sealed class ReadUpdateStatus(UpdateRunner runner) : Service<None, UpdateStatusView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false };

    protected override ValueTask<Result<UpdateStatusView>> Run(Call<None> c)
    {
        if (runner.Latest is not { } run) return ValueTask.FromResult<Result<UpdateStatusView>>(new UpdateStatusView(null, false, []));
        var rows = run.Items.Select(i => new UpdateStatusRow(i.Stack,
            i.State switch { StepState.Run => "running", StepState.Done => "done", StepState.Failed => "failed", _ => "waiting" },
            i.Steps.LastOrDefault(s => s.State != StepState.Wait)?.Key,
            i.Code is null ? i.State == StepState.Done ? "ok" : null : Word(i.Code))).ToList();
        return ValueTask.FromResult<Result<UpdateStatusView>>(new UpdateStatusView(run.Id, !run.Done, rows));
    }

    private static string Word(string code) => code.Length is > 0 and <= 40 && code.All(ch => ch is >= 'a' and <= 'z' or '_') ? code : "failed";
}

internal static class UpdateToolErrors
{
    public static Error Of(string code) => code switch
    {
        "update_busy" => Error.Conflict("update_busy", "An update run goes on already."),
        "check_busy" => Error.Conflict("check_busy", "A check is already running, or the stacks cannot be read."),
        "unreachable" => Error.Conflict("unreachable", "Docker could not be asked."),
        _ => Error.Conflict("update_refused", "The update did not start."),
    };
}

/// <summary>Brings the named apps, or all, to the newest version of the same source (decision 235). It refuses what is not provably newer, so it asks nobody.</summary>
[Tool(Main = true)]
public sealed class UpdateApps(UpdatePlanner planner) : Service<UpdateAppsInput, UpdateAppsAnswer>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(UpdateAppsInput input) =>
        input.All == true ? input.Apps is null ? null : Error.Invalid("invalid", "Name apps or say all, not both.")
        : input.Apps is { Count: > 0 and <= UpdatePlanner.MaxRun } apps && apps.All(StackNames.IsValid) && apps.Distinct(StringComparer.Ordinal).Count() == apps.Count ? null : Error.Invalid("invalid", "Name the apps, or say all.");

    protected override async ValueTask<Result<UpdateAppsAnswer>> Run(Call<UpdateAppsInput> c)
    {
        var (answer, error) = await planner.RunAsync(Actor.Of(c.Caller), c.Client.Address, c.In.All == true ? null : c.In.Apps, false, c.Ct);
        return answer is not null ? answer : UpdateToolErrors.Of(error!);
    }
}

/// <summary>One app where "newer" cannot be told (a tag that moved, a running image nobody knows): the person is asked each time. An older image and another source stay refused.</summary>
[Tool(Main = true)]
public sealed class UpdateUnproven(UpdatePlanner planner) : Service<UpdateUnprovenInput, UpdateAppsAnswer>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Preview = typeof(PreviewUpdateUnproven) };

    protected override Error? Validate(UpdateUnprovenInput input) => StackNames.IsValid(input.App) ? null : Error.Invalid("invalid", "That is not an app.");

    protected override async ValueTask<Result<UpdateAppsAnswer>> Run(Call<UpdateUnprovenInput> c)
    {
        var (answer, error) = await planner.RunAsync(Actor.Of(c.Caller), c.Client.Address, [c.In.App], true, c.Ct);
        return answer is not null ? answer : UpdateToolErrors.Of(error!);
    }
}

/// <summary>What <see cref="UpdateUnproven"/> would do and what cannot be told, from the last check: the words of the question.</summary>
[NoTool("it only says what the question of update_unproven is about")]
public sealed class PreviewUpdateUnproven(UpdateScanner scanner, StackStore stacks, MachineSnapshot machine, CatalogFile catalog, TimeProvider time) : Service<UpdateUnprovenInput, UpdateAppResult>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(UpdateUnprovenInput input) => StackNames.IsValid(input.App) ? null : Error.Invalid("invalid", "That is not an app.");

    protected override async ValueTask<Result<UpdateAppResult>> Run(Call<UpdateUnprovenInput> c)
    {
        var scan = scanner.Current;
        var candidates = UpdateRules.Fitting(scan.Candidates, await stacks.CurrentComposesAsync(c.Sql, c.Ct));
        var boxes = machine.Current.Stacks.FirstOrDefault(s => s.Name == c.In.App)?.Containers ?? [];
        var verdict = UpdatePlanner.Verdict(c.In.App, scan, candidates, service => [.. boxes.Where(b => b.Service == service && b.Running).Select(b => new RunningImage(b.Service, b.Image, b.Fingerprints))], catalog.Read().Versions,
            scanner.Failures, time.GetUtcNow(), asked: true);
        return new UpdateAppResult(c.In.App, verdict.Word, verdict.Unknown);
    }
}
