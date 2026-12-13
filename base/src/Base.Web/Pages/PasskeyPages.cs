using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The card "Passkeys" of the account (AUTH-17): the person's own passkeys as a dense list (the name, when it was made and last used, whether it is synced), the way to rename and to remove each (a page of its own: no script needed), and the part
/// that adds one while there is room. Only the person's own are in the list (the read names the owner); never a key or a credential id. Without an address of the app there are no passkeys to add and the card says what is missing; a person of the hub has
/// none here, so the page does not draw the card at all. Everything but the ceremony works without script (PAGE-01).
/// </summary>
internal sealed class PasskeysCard(IReadOnlyList<PasskeyRow> passkeys, bool available, bool installationPage = true) : IComponent
{
    /// <summary>"Added 3 March · last used yesterday · synced": what makes one passkey tell from another.</summary>
    private sealed class Sub(PasskeyRow p) : IComponent
    {
        public void Write(ref Html h)
        {
            h.T("passkey.created", ("date", h.StampText(p.CreatedAt)));
            h.Text(" · ");
            if (p.LastUsedAt is { } used) h.T("passkey.used", ("when", h.StampText(used))); else h.T("passkey.never");
            if (p.Synced) { h.Text(" · "); h.T("passkey.synced"); }
        }
    }

    public void Write(ref Html h)
    {
        var body = new List<IComponent>();
        if (passkeys.Count > 0)
            body.Add(new RowList(passkeys.Select(p => (IComponent)new ListRow(new Lead(Ic.Key), new Text(p.Name), new Sub(p),
                new LinkButton($"/account/passkeys/{p.Id}/rename", "passkey.rename", ButtonKind.Quiet),
                new LinkButton($"/account/passkeys/{p.Id}/remove", "passkey.remove", ButtonKind.QuietDanger))) ) { Variant = ListVariant.Dense });
        else body.Add(new Muted("passkey.none"));

        if (!available) body.Add(new Muted(installationPage ? "passkey.no_address" : "passkey.no_address_plain"));
        else if (passkeys.Count >= PasskeyRules.MaxPerUser) body.Add(new Muted("passkey.full"));
        else
        {
            body.Add(new Passkey(PasskeyMode.Add) { ConfirmUrl = $"{StepUpRule.ConfirmPath}?purpose=passkey.add&next=%2Faccount" });
            body.Add(new Muted("passkey.hint"));
        }
        new Card("passkey.title", [.. body]).Write(ref h);
    }
}

/// <summary>The page that renames a passkey: one field with the name as it is now. Only the person's own passkeys exist for this page: another person's id is a 404, the same as an id that does not exist.</summary>
[Page("/account/passkeys/{id:guid}/rename", Permissions.Session, MaxBody = 4096)]
internal sealed class PasskeyRenamePage(ReadPasskey read, RenamePasskey rename) : Page
{
    private PasskeyRow? _passkey;

    public override async ValueTask Load(PageContext c)
    {
        var found = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!found.Ok) { c.Fail(found.Error!); return; }
        _passkey = found.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(rename, new PasskeyRename(c.RouteGuid("id") ?? Guid.Empty, form.Get("name")));
        return result.Ok ? PageResult.Redirect("/account", "passkey.renamed") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        const string id = "passkey-rename-form";
        var path = $"/account/passkeys/{_passkey?.Id}/rename";
        page.Title("passkey.rename_title").AddDialog(new DialogCard("passkey.rename_title", "/account",
            [new ProblemNotice(Form.Problem), new Form(path, new FormControl("name", "passkey.name", Form, ControlKind.Text, PasskeyRules.NameMax, _passkey?.Name ?? "").Required().Autofocus()) { Id = id }],
            [], [new LinkButton("/account", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("common.save") { FormId = id, IconName = Ic.Check }], size: 's'));
    }
}

/// <summary>
/// The question before a passkey is removed: it is named, the button says what it does. Removing asks for a fresh proof first (AUTH-15: the service declares it; the pipeline leads to the confirm page and runs this post again afterwards), and ends the other
/// sessions that began with a passkey (AUTH-17). Another person's id is a 404.
/// </summary>
[Page("/account/passkeys/{id:guid}/remove", Permissions.Session, MaxBody = 4096)]
internal sealed class PasskeyRemovePage(ReadPasskey read, RemovePasskey remove) : Page
{
    private PasskeyRow? _passkey;

    public override async ValueTask Load(PageContext c)
    {
        var found = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!found.Ok) { c.Fail(found.Error!); return; }
        _passkey = found.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        // the passkey of another person (or none) is a 404 BEFORE a proof is asked for: the question of the proof must not tell that the id exists
        var found = await c.Run(read, id);
        if (!found.Ok) return PageResult.Fail(found.Error!);
        var result = await c.Run(remove, id);
        return result.Ok ? PageResult.Redirect("/account", "passkey.removed") : PageResult.Fail(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("passkey.remove_title").AddDialog(new ConfirmDialog("passkey.remove_title",
            [new Muted(new El(Tag.Strong, new Text(_passkey?.Name ?? ""))), new Muted("passkey.remove_text")], "passkey.remove", $"/account/passkeys/{_passkey?.Id}/remove", "/account") { Confirms = "passkey.remove" });
}
