using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The access tokens (1.3, TOOL-02, SEC-07), for every signed-in person (their own, with a link to take them back; making one needs the permission of the settings, decision 352): a token is the key of one person to the tool door (the next slice), made by the person themself or, for another person, by an administrator. The list shows the
/// name, the person, what the token may (read only or read and write), when it ends, when it was last used and its state, with a link to take it back. An administrator sees everybody's tokens, anyone else only their own. Never a token, not even its hash.
/// </summary>
[Page(AccessTokensPage.Address, Permissions.Session)]
internal sealed class AccessTokensPage(ListAccessTokens list) : Page
{
    public const string Address = "/settings/access-tokens";

    private AccessTokenList _tokens = new([], [], false);
    private bool _mayMake;

    private static string StateKind(string state) => state switch { AccessTokenState.Active => "ok", AccessTokenState.Revoked => "danger", _ => "accent" };

    private static readonly Column<AccessTokenRow>[] Columns =
    [
        new("tokens.col.name", static (ref Html h, AccessTokenRow t) => h.Text(t.Name)),
        new("tokens.col.person", static (ref Html h, AccessTokenRow t) => h.Text(t.PersonName)) { PhoneHide = true },
        new("tokens.col.access", static (ref Html h, AccessTokenRow t) => { if (t.ReadOnly) Badge.Write(ref h, "tokens.read_only", "accent"); else h.T("tokens.read_write"); }) { PhoneHide = true },
        new("tokens.col.expires", static (ref Html h, AccessTokenRow t) => h.Moment(t.ExpiresAt)) { PhoneHide = true },
        new("tokens.col.used", static (ref Html h, AccessTokenRow t) => { if (t.LastUsedAt is { } at) h.Moment(at); else h.T("tokens.never"); }) { From = ColumnFrom.M, PhoneHide = true },
        new("tokens.col.state", static (ref Html h, AccessTokenRow t) => Badge.Write(ref h, "tokens.state." + t.State, StateKind(t.State))),
        new("tokens.col.action", static (ref Html h, AccessTokenRow t) =>
        {
            if (t.State != AccessTokenState.Active) return;
            h.Open(Tag.A); h.SetUrl(Attr.Href, AccessTokensPage.Address + "/", t.Id, "/revoke"); h.T("tokens.revoke"); h.Close(Tag.A);
        }),
    ];

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(list, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _tokens = result.Value;
        _mayMake = c.Allows(BasePermissions.Settings);
    }

    public override void Define(PageBody page)
    {
        // anyone signed in sees their own tokens and may take them back; making one needs the permission of the settings (decision 352)
        page.Title("tokens.title").Sub("tokens.intro");
        if (_mayMake) page.Action(new LinkButton(AccessTokensPage.Address + "/new", "tokens.new", ButtonKind.Primary) { IconName = Ic.Plus });
        page.Add(new Table<AccessTokenRow>(_tokens.Tokens, Columns, "tokens.empty") { LabelKey = "tokens.title", Empty = new EmptyState(Ic.Key, "tokens.empty") });
    }
}

/// <summary>
/// Makes a token: a name, how long it lives, whether it is read only (ticked at first: the least a token can do) and, for an administrator, the person it is for. The post makes it, asks the person to confirm who they are first (AUTH-15, the proof is used up
/// and the post is run again after it, so Make is pressed once) and answers with the page that shows the token ONCE: it is the answer to the post, never the answer to a visit and never after a redirect, so nothing keeps it and a reload asks to send the form again,
/// which makes another token.
/// </summary>
[Page(AccessTokensPage.Address + "/new", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class AccessTokenNewPage(ListAccessTokens list, CreateAccessToken create) : Page
{
    private static readonly int[] Days = [30, 90, 180, 365];

    private AccessTokenList _people = new([], [], false);
    private AccessTokenCreated? _made;
    private Guid _self;

    public override async ValueTask Load(PageContext c)
    {
        _self = c.Caller!.UserId;
        var result = await c.Run(list, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _people = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var person = Guid.TryParse(form.Get("person"), out var chosen) ? chosen : (Guid?)null;
        var result = await c.Run(create, new NewAccessToken(form.Get("name"), int.TryParse(form.Get("days"), out var days) ? days : 0, form.Get("read_only") == "1", person));
        if (!result.Ok) return PageResult.Again(result.Error!);
        _made = result.Value;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("tokens.new");
        if (_made is { } made)
        {
            page.AddDialog(new DialogCard("tokens.made_title", AccessTokensPage.Address,
                [
                    new Notice("warn", new T("tokens.once")),
                    new Muted(new SayAt("tokens.made_text", "date", made.ExpiresAt, ("name", made.Name), ("person", made.PersonName))),
                    new El(Tag.Div, new CopyText(made.Token, "tokens.copy")).Class("line"),
                ],
                [], [new LinkButton(AccessTokensPage.Address, "tokens.done", ButtonKind.Primary)]));
            return;
        }
        const string id = "new-token-form";
        var fields = new List<IComponent>
        {
            new FormControl("name", "tokens.name", Form, maxLength: 60).Hint("tokens.name_hint").Hints("off").Required().Autofocus(),
            new FormSelect("days", "tokens.days", Form, [.. Days.Select(d => new Choice(d.ToString(System.Globalization.CultureInfo.InvariantCulture), "tokens.days." + d))], "90"),
        };
        if (_people.MayChoosePerson && _people.People.Count > 1)
            fields.Add(new FormSelect("person", "tokens.person", Form, [.. _people.People.Select(p => new Choice(p.Id.ToString(), "", Text: p.Name))], _self.ToString()));
        fields.Add(new FormSwitch("read_only", "tokens.read_only_label", Form, start: true, hintKey: "tokens.read_only_hint"));
        page.AddDialog(new DialogCard("tokens.new", AccessTokensPage.Address,
            [new ProblemNotice(Form.Problem), new Form(AccessTokensPage.Address + "/new", [.. fields]) { Id = id }],
            [], [new LinkButton(AccessTokensPage.Address, "common.cancel", ButtonKind.Quiet), new Button("tokens.make") { FormId = id, IconName = Ic.Key }]));
    }
}

/// <summary>
/// The question before a token is taken back (DIALOG-01): the token stops at once and stays in the list as revoked. A dangerous step (AUTH-15): the proof is asked for at the post and used up by the call. A token that is not there, is already taken back
/// or belongs to somebody else (for a person who is not an administrator) is a 404.
/// </summary>
[Page(AccessTokensPage.Address + "/{id:guid}/revoke", Permissions.Session, MaxBody = 4096)]
internal sealed class AccessTokenRevokePage(ListAccessTokens list, RevokeAccessToken revoke) : Page
{
    private AccessTokenRow? _token;

    private static Guid IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var all = await c.Run(list, default);
        if (!all.Ok) { c.Fail(all.Error!); return; }
        var id = IdOf(c);
        if (all.Value.Tokens.FirstOrDefault(t => t.Id == id && t.State == AccessTokenState.Active) is not { } found) { c.Fail(Error.NotFound("token.unknown", "This token is not there (anymore).")); return; }
        _token = found;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(revoke, IdOf(c));
        return done.Ok ? PageResult.Redirect(AccessTokensPage.Address, "tokens.revoked") : done.Error!.Kind == ErrorKind.NotFound ? PageResult.Redirect(AccessTokensPage.Address) : PageResult.Again(done.Error);
    }

    public override void Define(PageBody page)
    {
        var t = _token;
        page.Title("tokens.revoke_title").AddDialog(new ConfirmDialog("tokens.revoke_title",
            [new Muted(new El(Tag.Strong, new Text(t?.Name ?? ""))), new Muted(new Text(t?.PersonName ?? "")), new Muted("tokens.revoke_text")],
            "tokens.revoke", $"{AccessTokensPage.Address}/{t?.Id}/revoke", AccessTokensPage.Address, problem: Form.Problem));
    }
}
