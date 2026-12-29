using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// "Connect with the hub" and "Disconnect" from the person's own settings (docs/SIGN-IN-WITH-HUB.md): the question, then the press. Connecting starts the flow of the hub for THIS account only; the question that names both accounts follows after the
/// hub (<see cref="Door.HubJoinPage"/>). Disconnecting needs another way in and ends the sessions made through the hub. In a frame of the hub's desk the connect opens in a window of its own that closes when it is done (the hub is never framed, decision 1145).
/// </summary>
[Page(Address, Permissions.Session, MaxBody = 4096)]
internal sealed class HubLinkPage(ReadHubLink read, DisconnectHub disconnect, ReadHubOffer hubOffer, HubSignIn hub, AppId app) : Page
{
    public const string Address = "/account/hub";

    private HubLinkState _state = new(false, false);
    private string _hub = "";
    private string? _problem;
    private bool _framed;
    private bool _partitioned;
    /// <summary>Where the flow of a window that was opened from a frame ends: that window tells the waiting page and closes (decision 1145).</summary>
    private const string FromWindow = Base.Ui.HubWindow.DonePath + "?next=%2Faccount";

    public override async ValueTask Load(PageContext c)
    {
        var found = await c.Run(read, default);
        if (!found.Ok) { c.Fail(found.Error!); return; }
        _state = found.Value;
        if (await c.Run(hubOffer, default) is { Ok: true } offer) _hub = offer.Value;
        if (!_state.Linked && (!_state.CanConnect || _hub.Length == 0)) { c.Redirect("/account"); return; }
        _problem = c.Query("hub_error") is { } code && HubSignIn.IsShown(code) ? code : null;
        _framed = c.Request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe";
        _partitioned = _framed && Cookies.ReadSession(app, c.Request).Framed;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (form.Get("do") == "unlink")
        {
            var done = await c.Run(disconnect, default);
            if (!done.Ok) return PageResult.Again(done.Error!);
            // the sessions made through the hub are gone, also this one when it is one of them
            return c.Caller!.ViaHub ? PageResult.SignedOut("/sign-in") : PageResult.Redirect("/account", "hub.unlinked");
        }
        var state = await c.Run(read, default);
        if (form.Get("do") != "link" || state is not { Ok: true, Value.CanConnect: true }) return PageResult.Redirect("/account");
        var begun = await hub.BeginAsync(c.Request.HttpContext, form.Get("next") == FromWindow ? FromWindow : "/account", join: c.Caller!.UserId);
        return begun.Ok && PageContext.CanSendAway(begun.Value) ? PageResult.GoOn(begun.Value) : PageResult.Again(begun.Ok ? Error.Invalid("hub.failed", "The hub cannot be reached from here.") : begun.Error!);
    }

    public override void Define(PageBody page)
    {
        var problem = Form.Problem ?? (_problem is null ? null : new Error(ErrorKind.Invalid, _problem, ""));
        if (_state.Linked)
        {
            var said = new List<IComponent>();
            if (_state.Person is { Length: > 0 } person) said.Add(new Muted(new Say("hub.linked_to", ("person", person))));
            said.Add(new Muted(new HubSay("hub.unlink_text", _hub)));
            page.Title("hub.unlink_title").AddDialog(new ConfirmDialog("hub.unlink_title", [.. said], "hub.unlink", Address, "/account", problem: problem)
            { Fields = [new HiddenField("do", "unlink")] });
            return;
        }
        page.Title("account.title").Layout("narrow stack");
        if (_framed)
        {
            // the hub is never framed: the flow runs in a window of its own and comes back here (decision 1145); a frame of another site has a session of its own that a window has not got, so there a tab
            page.Add(new Card(null, new Muted(new HubSay("hub.link_text", _hub)), _partitioned
                ? new LinkButton(Address, "hub.new_tab", ButtonKind.Primary) { NewTab = true }
                : new HubWindow(new Form(Address, new HiddenField("do", "link"), new HiddenField("next", "/account"), new Button("hub.link", ButtonKind.Primary) { IconName = Ic.Link })) { Framed = true }));
            return;
        }
        page.AddDialog(new ConfirmDialog("hub.link_title", [new Muted(new HubSay("hub.link_text", _hub))], "hub.link", Address, "/account", danger: false, icon: Ic.Link, problem: problem)
        { Fields = [new HiddenField("do", "link")], TitleValues = [("name", _hub)] });
    }
}
