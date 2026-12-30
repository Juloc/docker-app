using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// Ends one device of the person (AUTH-04): the row is deleted, so its cookie is worth nothing even if somebody kept it. Only the person's own sessions can be ended: another person's id is "not found", the same answer as an id that
/// does not exist. Ending the session of this very request signs the person out (the page clears the cookie). Execute: the logic owns the statement and writes the history.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class EndDevice : Service<Guid, None>
{
    private readonly AccountService _accounts;

    public EndDevice(AccountService accounts) => _accounts = accounts;

    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) =>
        await _accounts.EndSessionAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct) ? new None() : Error.NotFound();
}

/// <summary>
/// Forgets one device the person asked the sign-in to remember (AUTH-18): its cookie is worth nothing from now on, and the next sign-in from it asks the code. Only the person's own: another person's id is "not found", the same answer as an id that does not exist.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ForgetRememberedDevice(AccountService accounts) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) =>
        await accounts.ForgetRememberedDeviceAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct) ? new None() : Error.NotFound();
}

/// <summary>Forgets every remembered device of the person ("forget all", AUTH-18); the answer is how many there were.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ForgetRememberedDevices(AccountService accounts) : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<int>> Run(Call<None> c) => await accounts.ForgetRememberedDevicesAsync(CallerIdentity.Of(c), c.Client.Address, c.Ct);
}

/// <summary>Signs out every device of the person except this one; the answer is how many were ended (0 when there was no other).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class EndOtherDevices(AccountService accounts) : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<int>> Run(Call<None> c) =>
        await accounts.LogoutOthersAsync(CallerIdentity.Of(c), c.Client.Address, c.Ct);
}

/// <summary><see cref="EndOtherDevices"/>, and every key of the person ends with those devices, the tool door's too (the box "Also end all keys"). A service of its own, so that what runs the other one (a platform action) keeps its input.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class EndOtherDevicesAndKeys(AccountService accounts) : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<int>> Run(Call<None> c) =>
        await accounts.LogoutOthersAsync(CallerIdentity.Of(c), c.Client.Address, c.Ct, endAllKeys: true);
}
