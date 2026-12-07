using Base.Core;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Batches;

/// <summary>
/// Does one verb to several things, one after the other (slice 3b, decision 70): the answer is the id of the batch, whose page shows each target. Every target is a job of its own with the rules of its own action (a protected one is refused, one
/// that uses an image keeps it), so a refusal of one never stops the others. Permission <c>docker.write</c>; not a tool.
/// </summary>
[NoTool("it is the form of a list's several rows; a model calls the single actions")]
public sealed class StartBatch(BatchRunner batches) : Service<BatchInput, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(BatchInput input)
    {
        var v = new Validator();
        if (!BulkRules.Allowed(input.Scope, input.Verb)) { v.Fail("verb", Validator.NotValid); return v.Error; }
        if (input.Targets is not { Count: > 0 and <= BulkRules.Max } || input.Targets.Any(t => !BulkRules.IsTarget(input.Scope, t)) || input.Targets.Distinct().Count() != input.Targets.Count) v.Fail("targets", Validator.NotValid);
        return v.Error;
    }

    protected override ValueTask<Result<ActionId>> Run(Call<BatchInput> c)
    {
        var (id, code) = batches.Start(Actor.Of(c.Caller), c.Client.Address, c.In.Scope, c.In.Verb, c.In.Targets);
        return ValueTask.FromResult<Result<ActionId>>(id is not null ? new ActionId(id) : Jobs.Refused(code));
    }
}

/// <summary>A batch as its page shows it. From memory; nothing here asks Docker.</summary>
[NoTool("it only feeds the page of a batch")]
public sealed class ReadBatch(BatchRunner batches) : Service<ActionId, BatchView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(ActionId input) => input.Id is { Length: 32 } id && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();

    protected override ValueTask<Result<BatchView>> Run(Call<ActionId> c) => ValueTask.FromResult<Result<BatchView>>(batches.Find(c.In.Id) is { } view ? view : Error.NotFound());
}

/// <summary>
/// What the question before a batch shows: every target with its words, its size and, where it cannot be done, why. From the last look at the machine and the stored settings; each target is checked again when its turn comes.
/// </summary>
[NoTool("it only feeds the question page")]
public sealed class ReadBulkAsk(MachineSnapshot machine, DockerAccess docker, VolumeCopies copies, SettingRules rules) : Service<BatchInput, BulkAsk>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(BatchInput input) =>
        BulkRules.Check(input.Scope, input.Verb, input.Targets) is null ? null : Error.Invalid("invalid", "That is not a list of things to act on.");

    protected override async ValueTask<Result<BulkAsk>> Run(Call<BatchInput> c)
    {
        var view = machine.Current;
        var shielded = docker.Shielded(view);
        var targets = c.In.Targets.Select(t => new BulkTarget(t, BulkRules.Label(view, c.In.Scope, t), BulkRules.Refusal(view, shielded, c.In.Scope, c.In.Verb, t), BulkRules.SizeOf(view, c.In.Scope, t))).ToList();
        var days = c.In.Verb == "copy" ? CopyRules.KeepDays(await c.Sql.InstanceAsync(rules, c.Ct)) : 0;
        return new BulkAsk(c.In.Scope, c.In.Verb, targets, copies.Space(), days);
    }
}
