using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>The own account and the hub: joined (and to whom: the name of the hub's person), or one that could be.</summary>
public sealed record HubLinkState(bool Linked, bool CanConnect, string? Person = null);

/// <summary>For the page of the connection in the account settings. Only the caller's own row.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadHubLink(HubAccounts accounts) : Service<None, HubLinkState>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<HubLinkState>> Run(Call<None> c)
    {
        var (linked, canConnect, person) = await accounts.LinkAsync(c.UserId, c.Ct);
        return new HubLinkState(linked, canConnect, person);
    }
}

/// <summary>Disconnects the own account from the hub (<see cref="HubAccounts.DisconnectAsync"/>): only while another way in stays.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class DisconnectHub(HubAccounts accounts, PasskeySite passkeys) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        var done = await accounts.DisconnectAsync(c.UserId, passkeys.Available, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}
