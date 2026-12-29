using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// "Connect to the hub or another app" (CONTRACT-03, the asking half): the administrator types the address of the hub (JulOS) or of another app of the family, says which of the two it is (never guessed from an answer), ticks what to ask for and
/// presses Connect. A fresh proof of AUTH-15 is asked for and used up by the start: the key, and for the hub its sign-in, will point at another server. The person goes on to the consent page of the granter (<see cref="PageResult.GoOn"/>: a page that
/// moves on, not a 303, which the content policy refuses for the answer of a form); the key never passes through the browser (the way back, <see cref="ConnectBackPage"/>, exchanges a code server to server). Below the form, what this app is
/// connected to, each with a link to disconnect. How a connect ended stands in a notice from a fixed list of words (<see cref="ConnectOutcome"/>, in the language of the page), never as a text of the granter. Everything works without script (PAGE-01).
/// </summary>
[Page(ConnectAskPage.Address, BasePermissions.Settings, MaxBody = 8192)]
internal sealed class ConnectAskPage(ReadConnectAsk read, BeginConnectAsk begin, BaseAppOptions options, TextCatalog texts, AppId app, ShellInfo? shell = null) : Page
{
    public const string Address = "/settings/connect";

    private AskView _view = new([]);
    private string? _result;
    private bool _partitioned;
    private IReadOnlyList<string> _missing = [];

    private static readonly Choice[] Kinds = [new(ConnectionKind.Hub, "linkto.kind_hub"), new(ConnectionKind.App, "linkto.kind_app")];

    private static readonly Column<ConnectionRow>[] Columns =
    [
        new("linkto.col.name", static (ref Html h, ConnectionRow r) => h.Text(r.Name)),
        new("linkto.col.kind", static (ref Html h, ConnectionRow r) => h.T(r.Kind == ConnectionKind.Hub ? "linkto.kind_hub" : "linkto.kind_app")) { PhoneHide = true },
        new("linkto.col.scopes", static (ref Html h, ConnectionRow r) => h.Text(string.Join(", ", r.Scopes))) { PhoneHide = true },
        // where the sign-in and the AI really go: named, so the person sees it (the AI may live at an origin of its own)
        new("linkto.col.uses", static (ref Html h, ConnectionRow r) =>
        {
            if (r.SigninIssuer is not null) { h.Open(Tag.Div); h.T("linkto.uses_signin", ("host", AskRules.NameOf(r.SigninIssuer))); h.Close(Tag.Div); }
            if (r.AiBase is not null) { h.Open(Tag.Div); h.T("linkto.uses_ai", ("host", AskRules.NameOf(r.AiBase))); h.Close(Tag.Div); }
        }) { PhoneHide = true },
        new("linkto.col.linked", static (ref Html h, ConnectionRow r) => h.Stamp(r.LinkedAt)) { PhoneHide = true },
        new("linkto.col.action", static (ref Html h, ConnectionRow r) => { h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("danger-ink"u8); h.Set(Attr.Href, $"{Address}/{r.Id}/unlink"); h.T("linkto.unlink"); h.Close(Tag.A); }),
    ];

    public override async ValueTask Load(PageContext c)
    {
        var word = c.Query("r");
        _result = word is not null && ConnectOutcome.All.Contains(word) ? word : null;
        // the codes of what the connect could not give (decision 1057): words of a fixed shape only, and only beside "connected"; each known code has its sentence, every other one the general one
        _missing = _result == ConnectOutcome.Ok && c.Query("m") is { Length: <= 400 } codes ? [.. codes.Split(',').Where(ConnectRules.MissingCodeOk).Distinct(StringComparer.Ordinal).Take(ConnectOptions.MaxScopes)] : [];
        var view = await c.Run(read, default);
        if (!view.Ok) { c.Fail(view.Error!); return; }
        _view = view.Value;
        // the session of a frame of another site is its own (partitioned): a window has not got it, so the way on is this page in a tab
        _partitioned = Cookies.ReadSession(app, c.Request).Framed;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (form.Get("do") != "start") return PageResult.Fail(Error.Invalid("invalid", "This page takes no such step."));
        var kind = form.Get("kind");
        // messages (decision 404) bring the sign-in with them: the hub writes only to people who sign in through it, so the tick asks for both
        var notify = kind == ConnectionKind.Hub && form.Get("want_notify") == "1";
        // the app's declared extra rights of the hub (BaseAppOptions.HubScopes, decision 416) are ticks of their own; a tick for a name the app did not declare is not read, and one that is posted anyway is refused by the start
        string[] scopes = kind == ConnectionKind.Hub
            ? [.. new[] { form.Get("want_ai") == "1" ? "ai" : null, form.Get("want_signin") == "1" || notify ? "signin" : null, notify ? ConnectScope.NotifyKey : null }.OfType<string>(), .. AskRules.ExtraScopes(options).Where(s => form.Get("want_hub_" + s) == "1")]
            : AskRules.Split(form.Get("scopes"));
        var started = await c.Run(begin, new ConnectStartInput(form.Get("granter").Trim(), kind, scopes, c.Origin));
        if (!started.Ok)
        {
            // the connections are shown under the form again (a post keeps nothing of the visit)
            var view = await c.Run(read, default);
            if (view.Ok) _view = view.Value;
            return PageResult.Again(started.Error!);
        }
        // a connect started here ends here, whatever an abandoned "Allow" left; one that runs in a window of its own (a granter is never framed) comes back to the page that waits (decision 1145)
        if (form.Get("window") == "1") OutsideAllow.RememberConnect(c.Request.HttpContext, app); else OutsideAllow.Forget(c.Request.HttpContext, app);
        return PageResult.GoOn(started.Value.Url);
    }

    private IEnumerable<IComponent> FormParts()
    {
        yield return new FormSegmented("kind", "linkto.kind", Form, Kinds, ConnectionKind.Hub);
        yield return new FormControl("granter", "linkto.granter", Form, maxLength: 200).Hint("linkto.granter_hint").Hints("off").Raw();
        // what the centre gives (sign-in, AI, messages, extra rights) belongs to "Another app" never: the stylesheet hides this block while that kind is chosen, so no tick shows ticked there (2.0.1; the post ignores them for it anyway)
        var hub = new List<IComponent> { new El(Tag.P, new T("linkto.want_hub")).Class("muted"), new FormCheck("want_signin", "linkto.want_signin", Form, true), new FormCheck("want_ai", "linkto.want_ai", Form, true) };
        if (options.SendsHubMessages) hub.Add(new FormCheck("want_notify", "linkto.want_notify", Form, true));
        // one tick per extra right of the hub (BaseAppOptions.HubScopes, decision 416): the text linkto.want.<name> of the app when it has one (both languages), else the name itself
        // the Google client of the hub (decision 857) is ticked by default for an app that names the provider: the app needs it, and the hub's owner still grants it there (a strong right)
        foreach (var scope in AskRules.ExtraScopes(options))
        {
            var on = scope == OutsideHubClient.Scope && !options.HubScopes.Contains(scope, StringComparer.Ordinal);
            hub.Add(HasText("linkto.want." + scope) ? new FormCheck("want_hub_" + scope, "linkto.want." + scope, Form, on) : new FormCheck("want_hub_" + scope, "", Form, on) { PlainLabel = scope });
        }
        yield return new El(Tag.Div, [.. hub]).Class("stack").Class("only-hub");
        yield return new FormControl("scopes", "linkto.scopes", Form, maxLength: 400).Hint("linkto.scopes_hint").Hints("off").Raw();
        yield return new El(Tag.Div, new Button("linkto.connect", ButtonKind.Primary) { Name = "do", Value = "start", IconName = Ic.Check }).Class("form-actions").Class("reverse");
    }

    private bool HasText(string key) => texts.For("de").Has(key) && texts.For("en").Has(key);

    public override void Define(PageBody page)
    {
        page.Title("linkto.title").Sub("linkto.intro").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        if (_result is not null)
        {
            var kind = _result is ConnectOutcome.Ok or ConnectOutcome.Unlinked or ConnectOutcome.Forgotten ? NoticeKind.Ok : NoticeKind.Warn;
            page.Add(new Notice(kind, new T("linkto.r." + _result)));
            if (_missing.Count > 0)
            {
                var lines = _missing.Select(code => code is "no_ai" or "no_address" ? "linkto.missing." + code : "linkto.missing.other").Distinct(StringComparer.Ordinal);
                page.Add(Notice.Info(new El(Tag.Span, [new T("linkto.missing"), .. lines.SelectMany(key => new IComponent[] { new Text(" "), new T(key) }), new Text(" "), new T("linkto.missing.rest")])));
            }
            // the AI may live at another origin than the hub (the system app): say where its traffic goes now
            if (_result == ConnectOutcome.Ok && _view.Connections.FirstOrDefault(r => r.AiBase is not null) is { } withAi)
                page.Add(Notice.Info(new Say("linkto.r.ok_ai", ("host", AskRules.NameOf(withAi.AiBase!)))));
        }
        page.Add(new Card("linkto.start",
            new Muted("linkto.start_hint"),
            new ProblemNotice(Form.Problem),
            _partitioned
                ? new LinkButton(Address, "outside.new_tab", ButtonKind.Primary) { NewTab = true, Wide = true }
                : new OutsideWindow(OutsideAllow.Connect, new Form(Address, [.. FormParts()]) { Confirms = "connect.ask" })));
        page.Add(new Card("linkto.list", new Table<ConnectionRow>(_view.Connections, Columns, "linkto.empty") { LabelKey = "linkto.list", Empty = new EmptyState(Ic.Globe, "linkto.empty") }));
    }
}

/// <summary>
/// The way back of a connect (<c>GET /connect/back</c>, CONTRACT-03): the granter sends the person here with <c>code</c>, <c>state</c> and <c>iss</c> (or <c>error=access_denied</c>). A visit from another site arrives without the session cookie
/// (<c>SameSite=Strict</c>), so it is bounced once to the same address (<see cref="PageAttribute.BounceCrossSite"/>). The page does the work of <see cref="FinishConnectAsk"/> and then goes on to the connect page with the one word that says how it ended
/// (a reload shows the same word again and never uses a code twice). A value given twice counts as not given.
/// </summary>
// Budget: the exchange is a call to another server and the stores own their statements (the ask, the settings, the history), PERF-02.
[Budget(Calls = 3, Trips = 3)]
[Page(ConnectBackPage.Address, BasePermissions.Settings, BounceCrossSite = true)]
internal sealed class ConnectBackPage(FinishConnectAsk finish, OutsideRegistry outside, AppId app, BaseAppOptions options) : Page
{
    public const string Address = "/connect/back";

    public override async ValueTask Load(PageContext c)
    {
        string? One(string name) => c.QueryOnce(name);
        var done = await c.Run(finish, new ConnectBackInput(One("code"), One("state"), One("iss"), One("error"), c.Origin));
        // a connect that was started to allow Google (decision 1054) or the AI (decision 1059) at the hub goes back to that provider's landing page, when it worked and nothing is missing
        var missing = done.Ok ? done.Value.Missing : null;
        var back = OutsideAllow.Take(c.Request.HttpContext, app, outside, options.BaseApp.HasFlag(BasePageSet.Ai));
        if (back is { Provider: { } provider } && done.Ok && missing is null) { c.Redirect(OutsideDoors.End(provider, "allowed", back.Value.Window)); return; }
        // the connect page's own window (decision 1145) closes on a clean end only; anything that has something to say stays in it, where it can be read
        var word = done.Ok && missing is null ? "ready" : !done.Ok && ConnectOutcome.Of(done.Error!) == ConnectOutcome.Denied ? "denied" : null;
        if (back is { Provider: null } && word is not null) { c.Redirect(ConnectRules.WithQuery(OutsideWindow.DonePath, ("outside", OutsideAllow.Connect), ("result", word))); return; }
        c.Redirect(ConnectAskPage.Address + "?r=" + (done.Ok ? ConnectOutcome.Ok : ConnectOutcome.Of(done.Error!))
            + (missing is null ? "" : "&m=" + string.Join(',', missing.Select(m => m.Code).Distinct(StringComparer.Ordinal))));
    }

    public override void Define(PageBody page) { }
}

/// <summary>
/// The question before this app unlinks from a granter: the granter is told (<c>DELETE /api/connect/me</c> with the key) and then the key, and what the connect made at the hub (the sign-in client, the AI connection), is forgotten here. A dangerous step
/// (AUTH-15): the proof is asked for and used up. When the granter cannot be told, nothing is forgotten and the question offers to forget on purpose (<see cref="ConnectForgetPage"/>).
/// </summary>
// Budget: telling the granter is a call to another server and the stores own their statements (PERF-02).
[Budget(Calls = 4, Trips = 4)]
[Page(ConnectAskPage.Address + "/{id:guid}/unlink", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class ConnectUnlinkPage(ReadConnectAsk read, UnlinkConnection unlink) : Page
{
    private ConnectionRow? _row;
    private Error? _problem;

    private static Guid IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var all = await c.Run(read, default);
        if (!all.Ok) { c.Fail(all.Error!); return; }
        var id = IdOf(c);
        if (all.Value.Connections.FirstOrDefault(r => r.Id == id) is not { } found) { c.Fail(Error.NotFound("connect.unknown", "This connection is not there (anymore).")); return; }
        _row = found;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = IdOf(c);
        var told = await c.Run(unlink, id);
        if (!told.Ok)
        {
            if (told.Error!.Code == "connect.unknown") return PageResult.Redirect(ConnectAskPage.Address);
            // the granter could not be told: nothing was forgotten; the page shows why and offers to forget on purpose
            _problem = told.Error;
            var all = await c.Run(read, default);
            if (all.Ok) _row = all.Value.Connections.FirstOrDefault(r => r.Id == id);
            return PageResult.Again(told.Error);
        }
        return PageResult.Redirect(ConnectAskPage.Address, "linkto.r.unlinked");
    }

    public override void Define(PageBody page)
    {
        var row = _row;
        var question = new List<IComponent>();
        if (row is not null)
        {
            question.Add(new Muted(new El(Tag.Strong, new Text(row.Name))));
            question.Add(new Muted(new Text(row.Origin)));
        }
        question.Add(new Muted("linkto.unlink_text"));
        if (row?.SigninIssuer is not null) question.Add(Notice.Warn("linkto.unlink_signin"));
        if (_problem is not null && row is not null)
        {
            question.Add(new Muted("linkto.unlink_unreachable"));
            question.Add(new LinkButton($"{ConnectAskPage.Address}/{row.Id}/forget", "linkto.forget", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        }
        page.Title("linkto.unlink_title").AddDialog(new ConfirmDialog("linkto.unlink_title", [.. question], "linkto.unlink", row is null ? ConnectAskPage.Address : $"{ConnectAskPage.Address}/{row.Id}/unlink", ConnectAskPage.Address, problem: Form.Problem) { Confirms = ConnectionForgetter.Purpose });
    }
}

/// <summary>The question before this app forgets a connection WITHOUT telling the granter (it could not be reached, or the person wants it so): the key stops being used here, and the granter keeps its entry until it is taken back there. A dangerous step (AUTH-15), the proof is used up.</summary>
[Page(ConnectAskPage.Address + "/{id:guid}/forget", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class ConnectForgetPage(ReadConnectAsk read, ForgetConnection forget) : Page
{
    private ConnectionRow? _row;

    private static Guid IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var all = await c.Run(read, default);
        if (!all.Ok) { c.Fail(all.Error!); return; }
        var id = IdOf(c);
        if (all.Value.Connections.FirstOrDefault(r => r.Id == id) is not { } found) { c.Fail(Error.NotFound("connect.unknown", "This connection is not there (anymore).")); return; }
        _row = found;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(forget, IdOf(c));
        return done.Ok ? PageResult.Redirect(ConnectAskPage.Address, "linkto.r.forgotten") : done.Error!.Code == "connect.unknown" ? PageResult.Redirect(ConnectAskPage.Address) : PageResult.Again(done.Error);
    }

    public override void Define(PageBody page) =>
        page.Title("linkto.forget_title").AddDialog(new ConfirmDialog("linkto.forget_title",
            [new Muted(new El(Tag.Strong, new Text(_row?.Name ?? ""))), new Muted(new Text(_row?.Origin ?? "")), new Muted("linkto.forget_text"), .. (_row?.SigninIssuer is not null ? new IComponent[] { Notice.Warn("linkto.unlink_signin") } : [])],
            "linkto.forget", $"{ConnectAskPage.Address}/{IdOf2()}/forget", ConnectAskPage.Address, problem: Form.Problem) { Confirms = ConnectionForgetter.Purpose });

    private Guid IdOf2() => _row?.Id ?? Guid.Empty;
}
