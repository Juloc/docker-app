namespace Base.Accounts;

/// <summary>
/// Is a sign-in through the hub offered: connected, complete and switched on (not: reachable right now, so a hub that is briefly down never reopens the setup). The hub settings (<c>Base.Web</c>) keep it up to date; the
/// first setup asks it (AUTH-09, decision 463): while it is on, an app without accounts is taken by the hub's administrator and asks for no setup code.
/// </summary>
public sealed class HubSignInOffer
{
    private volatile bool _on;
    public bool On { get => _on; set => _on = value; }
}
