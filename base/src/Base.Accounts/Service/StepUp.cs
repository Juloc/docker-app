using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>Whether a confirmation of the last five minutes stands (AUTH-15), until when, and the way the person would have had to confirm before decision 418 (only the hub's own door still looks at it).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadStepUp(AccountService accounts) : Service<None, StepUpState>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<StepUpState>> Run(Call<None> c) =>
        await accounts.StepUpStateAsync(CallerIdentity.Of(c), c.Ct) is { } state ? state : Error.Unauthorized();
}

/// <summary>What the confirm page sends: what the confirmation is for (a short key of the app, written to the history). No proof: a press is the confirmation (decision 418).</summary>
public sealed record ConfirmInput(string Purpose);

/// <summary>
/// "Confirm it is you" (AUTH-15, decision 418): the person presses the one button of <c>/confirm</c>; the confirmation then stands for this session for five minutes. It asks for no password, no code and no passkey. The press is written to the history with
/// the purpose, never more. It is a service of a page with a session only (<see cref="Permissions.Session"/>) and never a tool (TOOL-04): the AI cannot press it. Execute: the logic owns its statements.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ConfirmIdentity(AccountService accounts) : Service<ConfirmInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<ConfirmInput> c)
    {
        var done = await accounts.ConfirmAsync(CallerIdentity.Of(c), c.Client.Address, c.In.Purpose, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}
