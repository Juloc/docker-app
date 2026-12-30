using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The account of the signed-in person (0.x: the cards of <c>ui/account.js</c>): the password, the authenticator with the recovery codes left, the passkeys (<see cref="PasskeysCard"/>), the devices (this one marked; end one, end all others) and the history of the account as a
/// table. Every change is a page of its own with its own form (<c>/account/password</c>, <c>/account/authenticator</c>, the two device pages): this page only shows and leads there. A person who signed in through the hub has no password or
/// authenticator here, which the card says; an account that was joined to the hub has them and says that they are changed after signing in with the password. Any signed-in person, whatever the role (<see cref="Permissions.Session"/>).
/// </summary>
/// <remarks>One page read: <see cref="ReadAccount"/> sends the recovery codes left, the devices and the history as ONE batch, so the page is one call and two trips (the caller, then the batch), inside the default budget.</remarks>
[Page("/account", Permissions.Session)]
internal sealed class AccountPage(ReadAccount read, Base.Web.Files.ReadFileUse readFiles, AppRoles roles, PasskeySite passkeySite, BaseAppOptions options, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env, HubSettingsStore hubSettings) : Page
{
    private int _recoveryLeft;
    private IReadOnlyList<SessionListItem> _devices = [];
    private IReadOnlyList<AuditEntry> _history = [];
    private IReadOnlyList<PasskeyRow> _passkeys = [];
    private IReadOnlyList<PushDevice> _push = [];
    private IReadOnlyList<RememberedDevice> _remembered = [];
    private FileUse? _files;
    private string _name = "", _role = "";
    private bool _viaHub, _viaOidc, _local, _noAuthenticator, _hasPassword = true, _hubLinked, _canConnect;
    private string _hub = "", _hubPerson = "";

    private static readonly Column<AuditEntry>[] HistoryColumns =
    [
        new("history.event", static (ref Html h, AuditEntry e) =>
        {
            var key = "history." + e.Event;
            if (e.Event == "login.failed") Badge.Write(ref h, key, BadgeKind.Danger);
            else if (h.Texts.Has(key)) h.T(key);
            else h.T("history.other");       // an event without words (a line carried over from an older install) is said in general words, never as its code
        }),
        new("history.when", static (ref Html h, AuditEntry e) => h.Stamp(e.At)) { PhoneHide = false },
        new("history.from", static (ref Html h, AuditEntry e) => { if (e.Ip is not null) h.Text(e.Ip); }) { From = ColumnFrom.M },
    ];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Caller!.Name;
        _role = c.Caller.Role;
        _viaHub = c.Caller.ViaHub;
        _viaOidc = c.Caller.ViaOidc;
        var account = await c.Run(read, 15);
        if (!account.Ok) { c.Fail(account.Error!); return; }
        _recoveryLeft = account.Value.RecoveryLeft;
        _devices = account.Value.Devices;
        _history = account.Value.History;
        _passkeys = account.Value.Passkeys;
        _push = account.Value.Push;
        _remembered = account.Value.Remembered;
        _local = account.Value.Local;
        _noAuthenticator = account.Value.NoAuthenticator;
        _hasPassword = account.Value.HasPassword;
        _hubLinked = account.Value.HubLinked;
        _canConnect = account.Value.CanConnectHub;
        _hubPerson = account.Value.HubPerson ?? "";
        _hub = hubSettings.ActiveName ?? "";          // kept in memory while the hub is on: no read, no service call
        // the space of the file part (decision 407): one more read, only for an app that has it
        if (options.Files is not null)
        {
            var use = await c.Run(readFiles, default);
            if (use.Ok) _files = use.Value;
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("account.title").Layout("narrow stack");
        var rows = new List<IComponent> { new ListRow(new Initial(_name), new Text(_name), new RoleName(roles, _role)) };
        // an account of the app that was joined to the hub keeps its password and authenticator; they are changed in a session of its own, not in one the hub made
        if (_viaHub || _viaOidc)
            rows.Add(new El(Tag.Li, new El(Tag.Div, Notice.Info(_viaOidc ? new T("account.via_oidc") : _hubLinked ? new HubSay("account.via_hub_linked", _hub) : new T("account.via_hub"))).Class("row")));
        else
        {
            // a person who made the account with a passkey has no password: they may add one (decision 788), and an authenticator needs the password to be asked for
            if (_hasPassword) rows.Add(new ListRow(new Lead(Ic.Lock), new T("account.password"), new T("account.password_sub"), new LinkButton("/account/password", "common.change", ButtonKind.Outline)));
            else rows.Add(new ListRow(new Lead(Ic.Lock), new T("account.password"), new T("account.password_none"), new LinkButton("/account/password", "account.password_add", ButtonKind.Outline)));
            // a person without an authenticator (an optional second factor, decisions 769 and 789) can add one; one who has it can replace it and, while it is optional, take it away; a person without a password adds the password first
            if (!_hasPassword)
                rows.Add(new ListRow(new Lead(Ic.Shield), new T("account.totp"), new T("account.totp_needs_password")));
            else if (_noAuthenticator)
                rows.Add(new ListRow(new Lead(Ic.Shield), new T("account.totp"), new T("account.totp_none"), new LinkButton("/account/authenticator", "account.totp_add", ButtonKind.Outline)));
            else if (options.SecondFactorOptional)
                rows.Add(new ListRow(new Lead(Ic.Shield), new T("account.totp"), new RecoveryLeft(_recoveryLeft), new RowKeys(null,
                    MenuItem.Link("account.totp_replace", "/account/authenticator", Ic.Refresh),
                    MenuItem.Link("account.totp_remove", "/account/authenticator?remove=1", Ic.Trash, danger: true)) { NameKey = "account.totp" }));
            else
                rows.Add(new ListRow(new Lead(Ic.Shield), new T("account.totp"), new RecoveryLeft(_recoveryLeft), new LinkButton("/account/authenticator", "account.totp_replace", ButtonKind.Outline)));
        }
        // the hub: connected (and the way to disconnect), or the way to connect while the hub is on (docs/SIGN-IN-WITH-HUB.md)
        if (_hubLinked)
            rows.Add(new ListRow(new Lead(Ic.Globe), new HubSay("hub.link_row", _hub), _hubPerson.Length > 0 ? new Say("hub.linked_to", ("person", _hubPerson)) : null, new LinkButton("/account/hub", "hub.unlink", ButtonKind.Outline)));
        else if (_canConnect && _hub.Length > 0)
            rows.Add(new ListRow(new Lead(Ic.Globe), new Text(_hub), new T("hub.link_none"), new LinkButton("/account/hub", "hub.link", ButtonKind.Outline)));
        // an administrator whose password is all there is: a notice, never a block (decision 789)
        if (_local && !_viaHub && AdminHint.Applies([_role], _hasPassword, _passkeys.Count > 0, !_noAuthenticator))
            page.Add(new Card(null, Notice.Warn("account.admin_hint"), new LinkButton("#passkeys", "account.admin_hint_add", ButtonKind.Outline) { IconName = Ic.Key }));
        page.Add(new HeadedCard("account.security", null, new RowList([.. rows])));
        // passkeys are for the accounts of this app: a person of the hub signs in and confirms there (AUTH-17)
        if (_local) page.Add(new PasskeysCard(_passkeys, passkeySite.Available, options.BaseApp.HasFlag(BasePageSet.Settings), canAdd: !_viaHub));
        // the phone push is for every signed-in person, also one of the hub (decision 403): the subscription is of the person's id here
        var pushAvailable = PushAvailability.Of(passkeySite, options, env);
        if (PushCard.Shown(_push, pushAvailable)) page.Add(new PushCard(_push, pushAvailable, passkeySite.Available));

        if (_files is { } files) page.Add(new Base.Web.Files.FilesCard(files));

        var devices = _devices.Select(d => (IComponent)new DeviceRow(d)).ToArray();
        IComponent? others = _devices.Count > 1 ? new LinkButton("/account/devices/end-others", "devices.end_others", ButtonKind.Quiet) : null;
        page.Add(new HeadedCard("devices.title", others, new RowList(devices)));
        // the devices the sign-in remembers for 30 days (AUTH-18, decision 419): shown while there are any, each with its own button and one for all
        if (_remembered.Count > 0)
            page.Add(new HeadedCard("remembered.title", new LinkButton("/account/remembered/forget-all", "remembered.forget_all", ButtonKind.Quiet), new RowList([.. _remembered.Select(d => (IComponent)new RememberedRow(d))])));

        // a phone has no person menu: the account page ends with a way out of this device (decision 477)
        // several accounts (decision 1156): the same way for a phone, whose desk shows this page in a window: the switch is a whole page of its own
        var leave = new List<IComponent>();
        if (options.SeveralAccounts) leave.Add(new ListRow(new Lead(Ic.Users), new T("accounts.switch"), null, new LinkButton("/account-switch", "accounts.use", ButtonKind.Outline) { IconName = Ic.Right, WholePage = true }));
        leave.Add(new ListRow(new Lead(Ic.Logout), new T("account.sign_out_here"), null, new PostButton("/sign-out", "shell.sign_out") { Kind = ButtonKind.Outline }));
        page.Add(new HeadedCard("account.sign_out_card", null, new RowList([.. leave])));
        page.Add(new HeadedCard("history.title", null, new Table<AuditEntry>(_history, HistoryColumns, "history.empty") { LabelKey = "history.title" }));
    }
}

/// <summary>The label is "Firefox · Linux" (fixed words of the server, <see cref="DeviceLabels"/>): shown in the words of the person's language like a device of the list above ("Firefox on Linux").</summary>
internal sealed class RememberedName(string label) : IComponent
{
    public void Write(ref Html h)
    {
        if (label.Split(" · ") is [var browser, var os]) h.T("devices.on", ("browser", browser), ("os", os));
        else if (label.Length > 0) h.Text(label);
        else h.T("devices.unknown");
    }
}

/// <summary>One remembered device (AUTH-18): its short name, since when and until when it skips the code, and the way to forget it. The name is a fixed word list of the server, never a piece of what the browser said.</summary>
internal sealed class RememberedRow(RememberedDevice d) : IComponent
{
    private sealed class Sub(RememberedDevice d) : IComponent
    {
        public void Write(ref Html h) => h.T("remembered.sub", ("since", h.StampText(d.CreatedAt)), ("until", h.StampText(d.ExpiresAt)));
    }

    public void Write(ref Html h) =>
        new ListRow(new Lead(d.Label.EndsWith("Android", StringComparison.Ordinal) || d.Label.EndsWith("iOS", StringComparison.Ordinal) ? Ic.Phone : Ic.Laptop), new RememberedName(d.Label), new Sub(d),
            new RowKeys(d.Label, MenuItem.Link("remembered.forget", $"/account/remembered/{d.Id}/forget", Ic.Trash, danger: true))).Write(ref h);
}

/// <summary>"3 recovery codes left": the number, never the codes (AUTH-07).</summary>
internal sealed class RecoveryLeft(int n) : IComponent
{
    public void Write(ref Html h)
    {
        if (n == 1) h.T("account.recovery_left_one", ("n", n));
        else h.T("account.recovery_left", ("n", n));
    }
}

/// <summary>One device of the list: its icon, its name, when it was last seen and since when it is signed in, and "This device" or the way to end it.</summary>
internal sealed class DeviceRow(SessionListItem d) : IComponent
{
    private sealed class Sub(SessionListItem d) : IComponent
    {
        public void Write(ref Html h)
        {
            if (d.Current) h.T("devices.now"); else h.T("devices.last_seen", ("when", h.StampText(d.LastSeen)));
            if (d.Ip is not null) { h.Text(" · "); h.Text(d.Ip); }
            h.Text(" · ");
            h.T("devices.since", ("date", h.StampText(d.CreatedAt)));
            if (d.Framed) { h.Text(" · "); h.T("devices.framed"); }
        }
    }

    public void Write(ref Html h)
    {
        IComponent end = d.Current ? Badge.Wait("devices.this") : new RowKeys(null, MenuItem.Link("devices.end", $"/account/devices/{d.Id}/end", Ic.Logout, danger: true));
        new ListRow(new Lead(DeviceName.Of(d.UserAgent).Icon), new DeviceLabel(d.UserAgent), new Sub(d), end).Write(ref h);
    }
}
