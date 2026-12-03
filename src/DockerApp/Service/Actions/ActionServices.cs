using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Machine;

namespace DockerApp.Actions;

/// <summary>What to do (<c>start</c>, <c>stop</c> or <c>restart</c>) to what (<c>container</c> or <c>project</c>, by name).</summary>
public sealed record StartActionInput(string Scope, string Verb, string Target);

/// <summary>The id of a job.</summary>
public sealed record ActionId(string Id);

/// <summary>
/// Starts, stops or restarts one container or a whole Compose project. It changes what runs on the machine, so it asks for a fresh proof of the person (AUTH-15, <c>docker.action</c>): the input is checked first, the proof second, the work
/// last. The security history gets a line before anything is sent (who, what) and one when it ends. The work is a background job (<see cref="ActionRunner"/>); the answer is its id, and the page of the job shows the steps. Permission
/// <c>docker.write</c>. Never a tool for a model (TOOL-03, TOOL-04).
/// </summary>
[NoTool("it changes what runs on the machine (step-up)")]
public sealed class StartAction(ActionRunner runner) : Service<StartActionInput, ActionId>
{
    /// <summary>The purpose of the proof, and the event words of the security history (so a test and the page speak of the same things).</summary>
    public const string Purpose = "docker.action";

    public override ServiceInfo Info => new(Op.Execute, "docker.write") { StepUp = Purpose };

    protected override Error? Validate(StartActionInput input)
    {
        var v = new Validator();
        if (!ActionPlan.Scopes.Contains(input.Scope ?? "")) v.Fail("scope", Validator.NotValid);
        if (!ActionPlan.Verbs.Contains(input.Verb ?? "")) v.Fail("verb", Validator.NotValid);
        if (!FilterClient.NamePattern().IsMatch(input.Target ?? "")) v.Fail("target", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ActionId>> Run(Call<StartActionInput> c)
    {
        var (id, code) = await runner.StartAsync(c.Caller.Name, c.Client.Address, c.In.Scope, c.In.Verb, c.In.Target, c.Ct);
        return id is not null ? new ActionId(id) : code switch
        {
            "busy" => Error.Conflict("action_busy", "Another action is running."),
            "not_found" => Error.NotFound(),
            "audit" => Error.Conflict("action_audit", "The note of this action could not be written, so it did not start."),
            _ => Error.Invalid("invalid", "That cannot be done."),
        };
    }
}

/// <summary>An action as the page of its job shows it. From memory; nothing here asks Docker.</summary>
[NoTool("it only feeds the page of an action")]
public sealed class ReadAction(ActionRunner runner) : Service<ActionId, ActionView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(ActionId input) => input.Id is { Length: 32 } id && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();

    protected override ValueTask<Result<ActionView>> Run(Call<ActionId> c) =>
        ValueTask.FromResult<Result<ActionView>>(runner.Find(c.In.Id) is { } view ? view : Error.NotFound());
}
