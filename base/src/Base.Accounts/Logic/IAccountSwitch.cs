namespace Base.Accounts;

/// <summary>An account that leaves the active place of a browser (decision 1156). <paramref name="Browser"/> is the browser's mark (no secret).</summary>
public sealed record AccountLeft(Guid SessionId, Guid UserId, string Browser);

/// <summary>
/// The hook of an app with several accounts (<c>BaseAppOptions.SeveralAccounts</c>): called when an account leaves the active place (switch, "another account", sign-out), after its session is already kept aside and answers nothing. The session itself stays; the app ends here
/// what the session gave to others (the hub: the sign-in of the apps). It must not throw for an ordinary failure and must not wait long: the person waits. The base's own does nothing.
/// </summary>
public interface IAccountSwitch
{
    ValueTask LeavingAsync(AccountLeft left, CancellationToken ct);
}

internal sealed class NoAccountSwitch : IAccountSwitch
{
    public ValueTask LeavingAsync(AccountLeft left, CancellationToken ct) => ValueTask.CompletedTask;
}
