using Base.Core;
using Base.Service;
using DockerApp.Stacks;
using DockerApp.Deploy;

namespace DockerApp.Install;

// Taking a running, hand-installed stack into the store (decision 117). The person's side: the question page reads the plan, the click starts the job. Neither is a tool for a model: the job takes a running app down and replaces its containers.

/// <summary>
/// What the question page before a take-over shows: what the catalog and the machine say of the app (the refusal, if there is one), the volumes that stay, the containers that are replaced and the exceptions, networks among them, that the yes grants.
/// A call to Compose (it renders the store's block), but it changes nothing: a read, for a person's question page and for a model that looks before it takes a stack in (slice 4b).
/// </summary>
[Tool]
public sealed class ReadTakeInPlan(InstallDesk desk) : Service<AppName, TakeInPlan>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(AppName input) => InstallChecks.App(input.App);

    protected override async ValueTask<Result<TakeInPlan>> Run(Call<AppName> c) => await desk.PlanAsync(c.In.App, c.Ct);
}

/// <summary>
/// A person takes a running stack into the store with its volumes, in one confirmed job. Without <see cref="TakeInInput.Confirmed"/> the answer is <c>confirm_take_over</c> (the caller shows the question page and asks again with the yes); the core's
/// stacks need that same one yes; the app's own stack is never taken. Only a person in the browser: a token, a tool or a schedule is refused (<c>person_only</c>). The job is the install desk's (decision 117) and its page shows the steps.
/// </summary>
[NoTool("a person's click after one question (decision 117); a model has take_over_stack, which takes the same job and is Dangerous")]
public sealed class TakeIntoStore(InstallDesk desk) : Service<TakeInInput, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(TakeInInput input) => InstallChecks.App(input.App) ?? InstallChecks.Host(input.Host);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<TakeInInput> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("person_only", "Only a person can take a stack into the store.");
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, error) = await desk.StartTakeOverAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, host, c.In.Confirmed, c.Ct);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

/// <summary>
/// A tool takes a running, hand-made stack into the store with its volumes (decision 117), with no question: the call is the yes. The core's stacks and the docker app stay a person's (<c>protected</c>); a take-over that has to grant exceptions
/// (a network, a mount) is <c>exceptions_need_person</c>, because no tool widens what a stack may do. DANGEROUS (slice 4b): the running app is taken down and replaced, so the door asks the owner once per call. Answers the job id; ask install_status.
/// </summary>
[Tool(Main = true)]
public sealed class TakeOverStack(InstallDesk desk, DeployDesk deploy) : Service<TakeOverStackInput, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };

    protected override Error? Validate(TakeOverStackInput input) => InstallChecks.App(input.Stack) ?? InstallChecks.Host(input.Host);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<TakeOverStackInput> c)
    {
        if (deploy.TakeBudget() is { } over) return over;
        var host = string.IsNullOrEmpty(c.In.Host) ? null : c.In.Host;
        var (id, error) = await desk.StartTakeOverAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, host, true, c.Ct, byPerson: false);
        return id is not null ? new InstallStarted(id) : error!;
    }
}
