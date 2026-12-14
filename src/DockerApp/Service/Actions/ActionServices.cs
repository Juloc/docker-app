using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Actions;

/// <summary>What to do (<c>start</c>, <c>stop</c>, <c>restart</c>, and for a container <c>pause</c> or <c>unpause</c>) to what (<c>container</c> or <c>project</c>, by name). <c>Confirmed</c> is the answer yes to the question of the guard for a core stack (decision 100).</summary>
public sealed record StartActionInput(string Scope, string Verb, string Target, bool Confirmed = false);

/// <summary>The id of a job.</summary>
public sealed record ActionId(string Id);

/// <summary>
/// Starts, stops or restarts one container or a whole Compose project. One click, no step-up (DECISIONS 52, 53, 67): the person's own session is the proof, and a stop or a restart is asked once on a page of its own before it is posted. The
/// input is checked first, the work last. The security history gets a line before anything is sent (who, what) and one when it ends (TOOL-05). The work is a background job (<see cref="ActionRunner"/>); the answer is its id, and the page of the job shows the steps. Permission
/// <c>docker.write</c>. Not a tool: a model has start_container, stop_container and restart_container (slice 8).
/// </summary>
[NoTool("it changes what runs on the machine; a model has the single tools start_container, stop_container and restart_container")]
public sealed class StartAction(ActionRunner runner) : Service<StartActionInput, ActionId>
{
    /// <summary>The event words of the security history (so a test and the page speak of the same things).</summary>
    public const string Purpose = "docker.action";

    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(StartActionInput input)
    {
        var v = new Validator();
        if (!ActionPlan.Scopes.Contains(input.Scope ?? "")) v.Fail("scope", Validator.NotValid);
        if (!ActionPlan.Verbs.Contains(input.Verb ?? "") || ActionPlan.IsPause(input.Verb ?? "") && input.Scope != "container") v.Fail("verb", Validator.NotValid);
        if (!EngineNames.IsPlain(input.Target)) v.Fail("target", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ActionId>> Run(Call<StartActionInput> c)
    {
        var (id, code) = await runner.StartAsync(new Actor("person", c.Caller.Name, null), c.Client.Address, new JobSpec(c.In.Scope, c.In.Verb, c.In.Target) { Confirmed = c.In.Confirmed }, c.Ct);
        return id is not null ? new ActionId(id) : code switch
        {
            "busy" => Error.Conflict("action_busy", "Another action is running."),
            "not_found" => Error.NotFound(),
            "confirm_core" => Error.Conflict("confirm_core", "This is part of the core of the machine: it needs a yes first."),
            "confirm_down" => Error.Conflict("confirm_down", "Taking a stack down removes its containers: it needs a yes first."),
            "audit" => Error.Conflict("action_audit", "The note of this action could not be written, so it did not start."),
            _ => Error.Invalid("invalid", "That cannot be done."),
        };
    }
}

/// <summary>An action as the page of its job shows it. From memory; nothing here asks Docker.</summary>
[NoTool("it only feeds the page of an action")]
public sealed class ReadAction(ActionRunner runner, DockerApp.Deploy.DeployDesk deploy) : Service<ActionId, ActionView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(ActionId input) => input.Id is { Length: 32 } id && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();

    protected override ValueTask<Result<ActionView>> Run(Call<ActionId> c) =>
        ValueTask.FromResult<Result<ActionView>>(runner.Find(c.In.Id) is { } view ? view : deploy.View(c.In.Id) is { } deployJob ? deployJob : Error.NotFound());   // a deploy job (decision 159) has its page here too
}
