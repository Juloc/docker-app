using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// Is registration open now, and in which mode (decision 401, AUTH-11)? Public: the page and the sign-in page ask before there is a session. Execute: the answer is the setting in memory and one cached question about the first setup.
/// </summary>
public sealed class ReadRegistration(RegistrationService registration) : Service<None, RegistrationState>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<RegistrationState>> Run(Call<None> c) => await registration.StateAsync(c.Ct);
}

/// <summary>The name and the password a stranger chose, and the word the app's page carried with the link (the hook's hint; the base gives it no meaning).</summary>
public sealed record BeginRegistrationInput(string User, string Password, string? Hint);

/// <summary>
/// Step 1 of a registration: like the first setup, the account is made but not confirmed, and the key and the recovery codes come back to be shown once. Public, limited per address with its own key (AUTH-05). Execute: the password is hashed here (AUTH-01).
/// </summary>
public sealed class BeginRegistration(RegistrationService registration) : Service<BeginRegistrationInput, SetupStart>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(BeginRegistrationInput input)
    {
        var v = new Validator();
        v.Text("user", input.User, 100);
        DoorInput.Password(v, "password", input.Password);
        return v.Error;
    }

    protected override async ValueTask<Result<SetupStart>> Run(Call<BeginRegistrationInput> c) =>
        await registration.BeginAsync(c.In.User, c.In.Password, c.In.Hint, c.Client.Address, c.Ct);
}

/// <summary>The name of step 1 again, the first code of the authenticator and the hint again.</summary>
public sealed record FinishRegistrationInput(string User, string Code, string? Hint);

/// <summary>Step 2: the first code confirms the person. In mode 4 they are signed in (the token goes to the page); in mode 3 they wait for an administrator and cannot sign in yet. The app's hook runs inside this step's transaction.</summary>
public sealed class FinishRegistration(RegistrationService registration) : Service<FinishRegistrationInput, Registered>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishRegistrationInput input)
    {
        var v = new Validator();
        v.Text("user", input.User, 100);
        v.Text("totp", input.Code, 40);
        return v.Error;
    }

    protected override async ValueTask<Result<Registered>> Run(Call<FinishRegistrationInput> c) =>
        await registration.FinishAsync(c.In.User, c.In.Code, c.In.Hint, c.Client.Address, c.Client.UserAgent, c.Ct);
}

/// <summary>A signed-in person invites somebody (mode 2 and up): the name only, the role is the one the app named for people who come in by themselves. The link is shown once.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class InviteByMember(RegistrationService registration) : Service<string, PersonCreated>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override Error? Validate(string input)
    {
        var v = new Validator();
        v.Text("name", input, 100);
        return v.Error;
    }

    protected override async ValueTask<Result<PersonCreated>> Run(Call<string> c) =>
        await registration.InviteAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct);
}

/// <summary>An administrator lets a waiting person in (mode 3): the person is active, the app's hook runs in the same transaction, the history says who approved.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ApprovePerson(RegistrationService registration) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var done = await registration.ApproveAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

/// <summary>An administrator turns a waiting person away: the account that never signed in is removed, the history says who refused.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RefusePerson(RegistrationService registration) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var done = await registration.RefuseAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}
