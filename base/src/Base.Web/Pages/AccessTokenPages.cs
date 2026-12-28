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
internal sealed class AccessTokensPage(ListAccessTokens list, BaseAppOptions options, TokenScopes scopes) : Page
{
    public const string Address = "/settings/access-tokens";

    private AccessTokenList _tokens = new([], [], false);
    private bool _mayMake;
    private readonly TokenScopes _scopes = scopes;

    private static BadgeKind StateKind(string state) => state switch { AccessTokenState.Active => BadgeKind.Ok, AccessTokenState.Revoked => BadgeKind.No, _ => BadgeKind.Gone };

    /// <summary>One token: a key tile (red when it was taken back, amber when it ended), the name, the second line (the person, what it may, when it ends and was last used), its state as a tag and, while it is valid, the way to take it back.</summary>
    private sealed class TokenRow(AccessTokenRow t, TokenScopes scopes) : IComponent
    {
        private sealed class Sub(AccessTokenRow t, TokenScopes scopes) : IComponent
        {
            public void Write(ref Html h)
            {
                h.Text(t.PersonName); h.Text(" · ");
                // the scope as a small word; a scope the app no longer declares shows its stored name
                if (t.Scope == TokenScope.Tools) h.T("tokens.scope.tools");
                else if (scopes.Find(t.Scope) is { } scope) h.T(scope.TextKey);
                else h.Text(t.Scope);
                h.Text(" · ");
                h.T(t.ReadOnly ? "tokens.read_only" : "tokens.read_write"); h.Text(" · ");
                h.T("tokens.row_ends", ("date", h.StampText(t.ExpiresAt))); h.Text(" · ");
                if (t.LastUsedAt is { } at) h.T("tokens.row_used", ("date", h.StampText(at))); else h.T("tokens.row_never");
            }
        }

        public void Write(ref Html h)
        {
            var lead = new Lead(Ic.Key, t.State == AccessTokenState.Revoked ? "d" : t.State == AccessTokenState.Active ? null : "f");
            // a valid token shows the way to take it back at the right (that says it is valid); one that ended or was taken back shows its tag
            IComponent end = t.State == AccessTokenState.Active ? new ChipLink(AccessTokensPage.Address + "/" + t.Id.ToString() + "/revoke", "tokens.revoke") : new Badge("tokens.state." + t.State, StateKind(t.State));
            new FlatRow(null, lead, new Text(t.Name), new Sub(t, scopes), end).Write(ref h);
        }
    }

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
        page.Title("tokens.title").Sub("tokens.intro").Layout("narrow stack");
        page.Add(AiTabs.Bar(options, Address));
        if (_tokens.Tokens.Count == 0) { page.Add(new Card(null, _mayMake ? new EmptyState(Ic.Key, "tokens.empty", null, AccessTokensPage.Address + "/new", "tokens.new") : new EmptyState(Ic.Key, "tokens.empty")) { Flush = true }); return; }
        // making a token is the row at the end of the list, as the reference adds an entry (addrow)
        var rows = _tokens.Tokens.Select(t => (IComponent)new TokenRow(t, _scopes)).ToList();
        if (_mayMake) rows.Add(new El(Tag.Li, new El(Tag.A, new El(Tag.Span, new Icon(Ic.Plus) { Small = true }).Class("dot"), new T("tokens.new")).Class("addrow").Set(Attr.Href, AccessTokensPage.Address + "/new")));
        page.Add(new Card(null, new RowList([.. rows])) { Flush = true });
    }
}

/// <summary>
/// Makes a token: a name, how long it lives, whether it is read only (ticked at first: the least a token can do) and, for an administrator, the person it is for. The post makes it (AUTH-15: the button of the form is the press that confirms it, decision 465, so Make is pressed once; nobody is asked to sign in again, decision 762) and answers with the page that shows the token ONCE: it is the answer to the post, never the answer to a visit and never after a redirect, so nothing keeps it and a reload asks to send the form again,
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
                    Notice.Warn("tokens.once"),
                    new Values(("tokens.col.name", new Text(made.Name)), ("tokens.col.person", new Text(made.PersonName)), ("tokens.fact.ends", new Inline<DateTimeOffset>(static (ref Html h, DateTimeOffset at) => h.Stamp(at), made.ExpiresAt))),
                    new El(Tag.Div, new CopyText(made.Token, "tokens.copy")).Class("line"),
                ],
                [], [new LinkButton(AccessTokensPage.Address, "tokens.done", ButtonKind.Primary) { IconName = Ic.Check }]));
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
            [new ProblemNotice(Form.Problem), new Form(AccessTokensPage.Address + "/new", [.. fields]) { Id = id, Confirms = CreateAccessToken.Purpose }],
            [], [new LinkButton(AccessTokensPage.Address, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("tokens.make", ButtonKind.Primary) { FormId = id, IconName = Ic.Key }]));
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
            [new Values(("tokens.col.name", new Text(t?.Name ?? "")), ("tokens.col.person", new Text(t?.PersonName ?? "")), ("tokens.fact.ends", new Inline<DateTimeOffset>(static (ref Html h, DateTimeOffset at) => h.Stamp(at), t?.ExpiresAt ?? default))), new Muted("tokens.revoke_text")],
            "tokens.revoke", $"{AccessTokensPage.Address}/{t?.Id}/revoke", AccessTokensPage.Address, problem: Form.Problem) { Confirms = RevokeAccessToken.Purpose });
    }
}

/// <summary>A box of values to check (the name at the left, the value at the right), as the reference shows what an AI asks for: names and values in a tinted block.</summary>
internal sealed class Values(params (string KeyText, IComponent Value)[] facts) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("block"u8); h.Class("vals"u8);
        foreach (var (k, v) in facts)
        {
            h.Open(Tag.Div); h.Class("kv"u8);
            h.Open(Tag.Span); h.Class("k"u8); h.T(k); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("v"u8); v.Write(ref h); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
