using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The account of the signed-in person (0.x: the cards of <c>ui/account.js</c>): the password, the authenticator with the recovery codes left, the passkeys (<see cref="PasskeysCard"/>), the devices (this one marked; end one, end all others) and the history of the account as a
/// table. Every change is a page of its own with its own form (<c>/account/password</c>, <c>/account/authenticator</c>, the two device pages): this page only shows and leads there. A person who signed in through the hub has no password or
/// authenticator here, which the card says. Any signed-in person, whatever the role (<see cref="Permissions.Session"/>).
/// </summary>
/// <remarks>One page read: <see cref="ReadAccount"/> sends the recovery codes left, the devices and the history as ONE batch, so the page is one call and two trips (the caller, then the batch), inside the default budget.</remarks>
[Page("/account", Permissions.Session)]
internal sealed class AccountPage(ReadAccount read, Base.Web.Files.ReadFileUse readFiles, AppRoles roles, PasskeySite passkeySite, BaseAppOptions options, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env) : Page
{
    private int _recoveryLeft;
    private IReadOnlyList<SessionListItem> _devices = [];
    private IReadOnlyList<AuditEntry> _history = [];
    private IReadOnlyList<PasskeyRow> _passkeys = [];
    private IReadOnlyList<PushDevice> _push = [];
    private FileUse? _files;
    private string _name = "", _role = "";
    private bool _viaHub, _local;

    private static readonly Column<AuditEntry>[] HistoryColumns =
    [
        new("history.event", static (ref Html h, AuditEntry e) =>
        {
            var key = "history." + e.Event;
            if (e.Event == "login.failed") Badge.Write(ref h, key, "danger");
            else if (h.Texts.Has(key)) h.T(key);
            else h.Text(e.Event);       // an event the base has no words for stays readable as its code
        }),
        new("history.when", static (ref Html h, AuditEntry e) => h.Moment(e.At)) { PhoneHide = false },
        new("history.from", static (ref Html h, AuditEntry e) => { if (e.Ip is not null) h.Text(e.Ip); }) { From = ColumnFrom.M },
    ];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Caller!.Name;
        _role = c.Caller.Role;
        _viaHub = c.Caller.ViaHub;
        var account = await c.Run(read, 15);
        if (!account.Ok) { c.Fail(account.Error!); return; }
        _recoveryLeft = account.Value.RecoveryLeft;
        _devices = account.Value.Devices;
        _history = account.Value.History;
        _passkeys = account.Value.Passkeys;
        _push = account.Value.Push;
        _local = account.Value.Local;
        // the space of the file part (decision 407): one more read, only for an app that has it
        if (options.Files is not null)
        {
            var use = await c.Run(readFiles, default);
            if (use.Ok) _files = use.Value;
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("account.title");
        var rows = new List<IComponent> { new ListRow(new Initial(_name), new Text(_name), new RoleName(roles, _role)) };
        if (_viaHub)
            rows.Add(new El(Tag.Li, new El(Tag.Div, new Notice("", new T("account.via_hub"))).Class("row")));
        else
        {
            rows.Add(new ListRow(new Lead(Ic.Lock), new T("account.password"), new T("account.password_sub"), new LinkButton("/account/password", "common.change", ButtonKind.Outline)));
            rows.Add(new ListRow(new Lead(Ic.Shield), new T("account.totp"), new RecoveryLeft(_recoveryLeft), new LinkButton("/account/authenticator", "account.totp_replace", ButtonKind.Outline)));
        }
        page.Add(new HeadedCard("account.security", null, new RowList([.. rows])));
        // passkeys are for the accounts of this app: a person of the hub signs in and confirms there (AUTH-17)
        if (_local) page.Add(new PasskeysCard(_passkeys, passkeySite.Available));
        // the phone push is for every signed-in person, also one of the hub (decision 403): the subscription is of the person's id here
        var pushAvailable = PushAvailability.Of(passkeySite, options, env);
        if (PushCard.Shown(_push, pushAvailable)) page.Add(new PushCard(_push, pushAvailable, passkeySite.Available));

        if (_files is { } files) page.Add(new Base.Web.Files.FilesCard(files));

        var devices = _devices.Select(d => (IComponent)new DeviceRow(d)).ToArray();
        IComponent? others = _devices.Count > 1 ? new LinkButton("/account/devices/end-others", "devices.end_others", ButtonKind.Quiet) : null;
        page.Add(new HeadedCard("devices.title", others, new RowList(devices)));

        page.Add(new HeadedCard("history.title", null, new Table<AuditEntry>(_history, HistoryColumns, "history.empty") { LabelKey = "history.title" }));
    }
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
            if (d.Current) h.T("devices.now"); else h.T("devices.last_seen", ("when", h.When(d.LastSeen)));
            if (d.Ip is not null) { h.Text(" · "); h.Text(d.Ip); }
            h.Text(" · ");
            h.T("devices.since", ("date", h.When(d.CreatedAt)));
        }
    }

    public void Write(ref Html h)
    {
        IComponent end = d.Current ? new Badge("devices.this", "accent") : new LinkButton($"/account/devices/{d.Id}/end", "devices.end", ButtonKind.QuietDanger);
        new ListRow(new Lead(DeviceName.Of(d.UserAgent).Icon), new DeviceLabel(d.UserAgent), new Sub(d), end).Write(ref h);
    }
}
