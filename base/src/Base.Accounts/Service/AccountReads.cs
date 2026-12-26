using Base.Core;
using Base.Data;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the page of the account shows: how many recovery codes are left (a number, never the codes, AUTH-07), the devices (this one marked), the newest entries of the security history, the passkeys (never the keys, AUTH-17) and whether the account is local (a person of the hub has no passkeys here).</summary>
public sealed record AccountView(int RecoveryLeft, IReadOnlyList<SessionListItem> Devices, IReadOnlyList<AuditEntry> History, IReadOnlyList<PasskeyRow> Passkeys, bool Local, IReadOnlyList<PushDevice> Push, IReadOnlyList<RememberedDevice> Remembered, bool NoAuthenticator = false, bool HasPassword = true, bool HubLinked = false, bool CanConnectHub = false, string? HubPerson = null);

/// <summary>
/// The one read of the page of the account (design 6, "one page read"): the recovery codes left, the devices, the passkeys and the newest entries of the person's own security history (AUTH-10) travel to the database as ONE batch, so the page is one call and,
/// with the trip of the caller, two trips. Only the person's own rows, by the statements themselves (DATA-03): the id and the name are the caller's, never an input. The limit of the history is the page's; the statement clamps it.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadAccount : Service<int, AccountView>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<AccountView>> Run(Call<int> c)
    {
        var current = c.Caller.SessionId;
        var batch = c.Sql.Batch();
        var recovery = batch.Add(UserStore.RecoveryLeftSql, static r => r.GetInt64(0), c.UserId);
        var devices = batch.Add(SessionStore.ListSql, r => SessionStore.ReadItem(r, current), c.UserId);
        var history = batch.Add(AuditStore.ListForUserSql, AuditStore.Read, c.UserId, Math.Clamp(c.In, 1, 200));
        var passkeys = batch.Add(PasskeyStore.ListSql, PasskeyStore.ReadRow, c.UserId);
        var local = batch.Add("select not outside, no_totp, password_hash <> '', hub_linked, hub_sub is null and oidc_sub is null, hub_name from users where id = $1", static r => (Local: r.GetBoolean(0), NoTotp: r.GetBoolean(1), HasPassword: r.GetBoolean(2), Linked: r.GetBoolean(3), CanConnect: r.GetBoolean(4), Person: r.TextOrNull(5)), c.UserId);
        var push = batch.Add(PushStore.ListSql, PushStore.ReadDevice, c.UserId);
        var remembered = batch.Add(RememberedDeviceStore.ListSql, RememberedDeviceStore.ReadRow, c.UserId);
        await batch.RunAsync(c.Ct);
        return new AccountView((int)recovery.Items[0], devices.Items, history.Items, passkeys.Items, local.Items is [{ Local: true }], push.Items, remembered.Items, local.Items is [{ NoTotp: true }], local.Items is not [{ HasPassword: false }], local.Items is [{ Linked: true }], local.Items is [{ CanConnect: true }], local.Items is [{ Person: var person }] ? person : null);
    }
}

/// <summary>
/// The devices of the person (AUTH-04): one row per session, the one of this request marked. Only the person's own sessions, by the statement itself (DATA-03): the id of the person is the caller's, never an input.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadDevices : Service<None, IReadOnlyList<SessionListItem>>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<IReadOnlyList<SessionListItem>>> Run(Call<None> c)
    {
        var current = c.Caller.SessionId;
        return await c.Sql.QueryAsync(SessionStore.ListSql, r => SessionStore.ReadItem(r, current), c.Ct, c.UserId);
    }
}
