using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// The invitation link, shown to the administrator ONCE (AUTH-11): the whole address with the token in its path, as plain text to select (a copy button is an improvement that needs script and is not here). It is the answer to the
/// post that made the link, never the answer to a visit and never after a redirect: nothing keeps it, and a reload asks the administrator to send the form again, which makes a new link.
/// </summary>
internal sealed class InviteLinkDialog(string name, string link, DateTimeOffset expires, string doneHref) : IComponent
{
    public void Write(ref Html h) =>
        new DialogCard("people.link_title", doneHref,
            [new Muted(new SayAt("people.link_text", "date", expires, ("name", name))), new El(Tag.Div, new LinkField(link)).Class("line")],
            [], [new LinkButton(doneHref, "people.link_done", ButtonKind.Primary) { IconName = Ic.Check }]).Write(ref h);
}

/// <summary>Loads the one person a page of the people is about (a 404 when the id is none) so each of those pages need only say what it asks and what it does.</summary>
internal abstract class PersonDialogPage(ReadPerson read) : Page
{
    protected PersonListed Person { get; set; } = new(new PersonRow(Guid.Empty, "", null, PersonState.Active, false, default, null), null);
    protected Guid Id => Person.Person.Id;

    /// <summary>The id of the person the address names; the post reads it again, a post keeps nothing of the visit.</summary>
    protected static Guid IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, IdOf(c));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        Person = result.Value;
    }

    /// <summary>A post reads the person again, for the pages that show what they made as the answer (the new link, with the name).</summary>
    protected async ValueTask<Error?> LoadForPost(PageContext c)
    {
        var result = await c.Run(read, IdOf(c));
        if (result.Ok) Person = result.Value;
        return result.Error;
    }
}

/// <summary>
/// The link as text that wraps and that a tap or a click selects whole (<c>user-select: all</c> in pages.css): an address of 70 characters does not fit a phone in a text field, and nothing is copied by script. A person long-presses it, or
/// selects it, and copies it.
/// </summary>
internal sealed class LinkField(string link, string labelKey = "people.link_title") : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Code); h.Class("secret"u8); h.Class("link-box"u8); h.AttrT(Attr.AriaLabel, labelKey); h.Text(link); h.Close(Tag.Code);
    }
}

/// <summary>
/// Invites a new person: a name and a role. The answer is the page that shows the invitation link once. The logic checks the name (1 to 32 of a-z, 0-9, dot, dash, underscore), the role and that the name is free; each problem stands at its
/// field. Only for whoever holds <see cref="BasePermissions.People"/>.
/// </summary>
// Budget: creating a person with their invitation is Execute logic on its own connections (7 trips), PERF-02.
[Budget(Calls = 3, Trips = 7)]
[Page("/people/new", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonAddPage(ReadRoles readRoles, AddPerson add) : Page
{
    private IReadOnlyList<AppRole> _roles = [];
    private PersonCreated? _created;
    private string _link = "";

    public override async ValueTask Load(PageContext c)
    {
        var roles = await c.Run(readRoles, default);
        if (!roles.Ok) { c.Fail(roles.Error!); return; }
        _roles = roles.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(add, new AddPersonInput(form.Get("name"), form.Get("role")));
        if (!result.Ok) return PageResult.Again(result.Error!);
        _created = result.Value;
        _link = c.Origin + "/invite/" + result.Value.Invite.Token;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("people.add_title");
        if (_created is { } made)
        {
            page.AddDialog(new DialogCard("people.link_title", "/people",
                [new Muted(new SayAt("people.link_text", "date", made.Invite.ExpiresAt, ("name", made.Person.Name))), new El(Tag.Div, new LinkField(_link)).Class("line")],
                [], [new LinkButton("/people", "people.link_done", ButtonKind.Primary) { IconName = Ic.Check }]));
            return;
        }
        const string id = "add-person-form";
        // the first role that is not the administrator's is the usual choice
        var start = _roles.FirstOrDefault(r => r.Key != Roles.Admin)?.Key ?? _roles.FirstOrDefault()?.Key ?? "";
        page.AddDialog(new DialogCard("people.add_title", "/people",
            [
                new ProblemNotice(Form.Problem),
                new Form("/people/new",
                    new FormControl("name", "people.name", Form, maxLength: 100).Hint("people.name_hint").Hints("off").Raw().Required().Autofocus(),
                    new RoleSelect("role", Form, _roles, start)) { Id = id },
            ],
            [], [new LinkButton("/people", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("people.add", ButtonKind.Primary) { FormId = id, IconName = Ic.Plus }]));
    }
}

/// <summary>
/// A signed-in person invites somebody (decision 401, mode 2 and up): a name only, the person is made with the role the app named for people who come in by themselves, and the answer is the page that shows the link once, like the administrator's. A member has a few open
/// invitations at a time (429). Where the mode does not let a member invite, the page is a 404 for a visit and a post (the page does not tell that it exists).
/// </summary>
// Budget: the invitation is Execute logic on its own connections (7 trips), PERF-02.
[Budget(Calls = 3, Trips = 7)]
[Page("/people/invite", Permissions.Session, MaxBody = 4096)]
internal sealed class InviteByMemberPage(ReadRegistration read, InviteByMember invite) : Page
{
    private PersonCreated? _created;
    private string _link = "";

    public override async ValueTask Load(PageContext c)
    {
        var state = await c.Run(read, default);
        if (!state.Ok || !state.Value.MembersInvite) c.Fail(state.Error ?? Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(invite, form.Get("name"));
        if (!result.Ok) return RegistrationAnswer.Of(result.Error!);
        _created = result.Value;
        _link = c.Origin + "/invite/" + result.Value.Invite.Token;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("people.invite_title");
        if (_created is { } made)
        {
            page.AddDialog(new InviteLinkDialog(made.Person.Name, _link, made.Invite.ExpiresAt, "/"));
            return;
        }
        const string id = "invite-form";
        page.AddDialog(new DialogCard("people.invite_title", "/",
            [
                new ProblemNotice(Form.Problem),
                new Muted("people.invite_text"),
                new Form("/people/invite", new FormControl("name", "people.name", Form, maxLength: 100).Hint("people.name_hint").Hints("off").Raw().Required().Autofocus()) { Id = id },
            ],
            [], [new LinkButton("/", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("people.add", ButtonKind.Primary) { FormId = id, IconName = Ic.Plus }]));
    }
}

/// <summary>The question before an administrator lets a waiting person in (mode 3): the person becomes active, the app's hook runs in the same transaction, the history says who approved. A visit changes nothing.</summary>
// Budget: the approval is Execute logic on its own connections (the person, the hook's rows, the audit line), PERF-02.
[Budget(Calls = 3, Trips = 6)]
[Page("/people/{id:guid}/approve", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonApprovePage(ReadPerson read, ApprovePerson approve) : PersonDialogPage(read)
{
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = IdOf(c);
        var result = await c.Run(approve, id);
        return result.Ok ? PageResult.Redirect($"/people/{id}", "people.approved") : RegistrationAnswer.Of(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("people.approve").AddDialog(new ConfirmDialog("people.approve_title", [new Muted(new El(Tag.Strong, new Text(Person.Person.Name))), new Muted("people.approve_text")], "people.approve", $"/people/{Id}/approve", $"/people/{Id}", danger: false, icon: Ic.Check, problem: Form.Problem));
}

/// <summary>The question before an administrator turns a waiting person away: the account, which never signed in, is removed and the history keeps the line. A visit changes nothing.</summary>
// Budget: the refusal is Execute logic on its own connections (the person and the audit line), PERF-02.
[Budget(Calls = 3, Trips = 5)]
[Page("/people/{id:guid}/refuse", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonRefusePage(ReadPerson read, RefusePerson refuse) : PersonDialogPage(read)
{
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(refuse, IdOf(c));
        return result.Ok ? PageResult.Redirect("/people", "people.refused") : RegistrationAnswer.Of(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("people.refuse").AddDialog(new ConfirmDialog("people.refuse_title", [new Muted(new El(Tag.Strong, new Text(Person.Person.Name))), new Muted("people.refuse_text")], "people.refuse", $"/people/{Id}/refuse", $"/people/{Id}", icon: Ic.X, problem: Form.Problem));
}

/// <summary>
/// A new invitation link for a person who has not finished the setup: the old link stops working at once. The question comes first (a visit makes nothing); the post makes the link and answers with the page that shows it once.
/// </summary>
// Budget: a new invitation is Execute logic on its own connections (7 trips), PERF-02.
[Budget(Calls = 3, Trips = 7)]
[Page("/people/{id:guid}/invite", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonInvitePage(ReadPerson read, InvitePersonAgain invite) : PersonDialogPage(read)
{
    private Invitation? _made;
    private string _link = "";

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await LoadForPost(c) is { } missing) return PageResult.Fail(missing);
        var result = await c.Run(invite, Id);
        if (!result.Ok) return PageResult.Again(result.Error!);
        _made = result.Value;
        _link = c.Origin + "/invite/" + result.Value.Token;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("people.reinvite");
        if (_made is { } made) { page.AddDialog(new InviteLinkDialog(Person.Person.Name, _link, made.ExpiresAt, $"/people/{Id}")); return; }
        page.AddDialog(new ConfirmDialog("people.reinvite", [new Muted(new Say("people.reinvite_text", ("name", Person.Person.Name)))], "people.reinvite", $"/people/{Id}/invite", $"/people/{Id}", danger: false, icon: Ic.Refresh));
    }
}

/// <summary>Changes the one role of a person. The last administrator cannot lose the role and the role of a person of the hub comes from the hub (AUTH-12): each stands as the problem of the form. The change applies at once.</summary>
// Budget: the role change is Execute logic on its own connections (4 trips), PERF-02.
[Budget(Calls = 3, Trips = 4)]
[Page("/people/{id:guid}/role", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonRolePage(ReadPerson read, ReadPersonWithRoles readWithRoles, SetPersonRole setRole) : PersonDialogPage(read)
{
    private IReadOnlyList<AppRole> _roles = [];

    public override async ValueTask Load(PageContext c)
    {
        // one page read: the person and the roles of the app in one call (the base's own read of the person is not asked a second time)
        var result = await c.Run(readWithRoles, IdOf(c));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        Person = result.Value.Person;
        _roles = result.Value.Roles;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = IdOf(c);
        var result = await c.Run(setRole, new SetRoleInput(id, form.Get("role")));
        if (result.Ok) return PageResult.Redirect($"/people/{id}", "people.role_saved");
        var error = result.Error!;
        // a role that does not exist stands at the role's field, as the 0.x dialog showed it
        if (error.Fields is null && error.Code == "people.role") error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["role"] = "people.role" });
        return PageResult.Again(error);
    }

    public override void Define(PageBody page)
    {
        const string id = "role-form";
        var p = Person.Person;
        page.Title("people.change_role").AddDialog(new DialogCard("people.change_role", $"/people/{p.Id}",
            [
                new ProblemNotice(Form.Problem),
                new Muted(new Say("people.role_of", ("name", p.Name))),
                new Form($"/people/{p.Id}/role", new RoleSelect("role", Form, _roles, p.Role ?? "")) { Id = id },
            ],
            [], [new LinkButton($"/people/{p.Id}", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("common.save", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }], size: 's'));
    }
}

/// <summary>The question before a person is blocked: every device of theirs is signed out at once and they cannot get in until they are unblocked. Nobody blocks themselves; the last administrator cannot be blocked (AUTH-12).</summary>
[Page("/people/{id:guid}/block", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonBlockPage(ReadPerson read, BlockPerson block) : PersonDialogPage(read)
{
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = IdOf(c);
        var result = await c.Run(block, new BlockInput(id, true));
        return result.Ok ? PageResult.Redirect($"/people/{id}", "people.blocked") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("people.block").AddDialog(new ConfirmDialog("people.block_title", [new Muted(new El(Tag.Strong, new Text(Person.Person.Name))), new Muted("people.block_text")], "people.block", $"/people/{Id}/block", $"/people/{Id}", icon: Ic.Lock, problem: Form.Problem));
}

/// <summary>Lets a blocked person in again. The question is short and not dangerous: it is a page so that a visit changes nothing.</summary>
[Page("/people/{id:guid}/unblock", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonUnblockPage(ReadPerson read, BlockPerson block) : PersonDialogPage(read)
{
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = IdOf(c);
        var result = await c.Run(block, new BlockInput(id, false));
        return result.Ok ? PageResult.Redirect($"/people/{id}", "people.unblocked") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("people.unblock").AddDialog(new ConfirmDialog("people.unblock_title", [new Muted(new El(Tag.Strong, new Text(Person.Person.Name)))], "people.unblock", $"/people/{Id}/unblock", $"/people/{Id}", danger: false, icon: Ic.Check, problem: Form.Problem));
}

/// <summary>
/// The question before a person is deleted for good: the person, their devices and their settings go, and it cannot be undone; the question names the person. It is a critical step (AUTH-15): the button of the question is the confirmation (decision 465), so Delete is pressed once and nobody is asked to sign in again (decision 762). Nobody deletes themselves; the last administrator stays (AUTH-12).
/// </summary>
[Page("/people/{id:guid}/delete", BasePermissions.People, MaxBody = 4096)]
internal sealed class PersonDeletePage(ReadPerson read, DeletePerson delete, IEnumerable<IPersonDeleting> hooks) : PersonDialogPage(read)
{
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = IdOf(c);
        // what the app's hooks ask (the choice of each), in the order they were registered; no hook, no field: the page is as it was
        var asked = PersonDeleteHooks.Asked(hooks, id);
        string[]? chosen = null;
        if (asked.Count > 0)
        {
            chosen = new string[asked.Count];
            for (var i = 0; i < chosen.Length; i++) chosen[i] = form.Get(PersonDeleteHooks.FieldOf(i)) ?? "";
        }
        var result = await c.Run(delete, new DeletePersonInput(id, chosen));
        return result.Ok ? PageResult.Redirect("/people", "people.deleted") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        // one group of tiles for each hook that has two or more choices for this person (one choice is no choice: it stands as the default)
        var fields = new List<IComponent>();
        var asked = PersonDeleteHooks.Asked(hooks, Id);
        for (var i = 0; i < asked.Count; i++)
        {
            var choices = asked[i].Choices;
            if (choices.Count < 2) continue;
            fields.Add(new ChoiceTiles(PersonDeleteHooks.FieldOf(i), "people.delete_choice", Form, [.. choices.Select(ch => new Tile(ch.Key, ch.TextKey))], PersonDeleteHooks.DefaultOf(choices)));
        }
        page.Title("people.delete").AddDialog(new ConfirmDialog("people.delete_title", [new Muted(new El(Tag.Strong, new Text(Person.Person.Name))), new Muted("people.delete_text")], "people.delete", $"/people/{Id}/delete", $"/people/{Id}", problem: Form.Problem)
        { Confirms = "people.delete", Fields = fields.Count > 0 ? [.. fields] : null });
    }
}

/// <summary>The security history of one person (the newest 50 entries, AUTH-10) for the administrator: what happened to the account, never a secret.</summary>
[Page("/people/{id:guid}/history", BasePermissions.People)]
internal sealed class PersonHistoryPage(ReadPerson read, ReadPersonWithHistory readWithHistory) : PersonDialogPage(read)
{
    private IReadOnlyList<AuditEntry> _entries = [];

    private static readonly Column<AuditEntry>[] Columns =
    [
        new("history.event", static (ref Html h, AuditEntry e) =>
        {
            var key = "history." + e.Event;
            if (e.Event == "login.failed") Badge.Write(ref h, key, BadgeKind.Danger);
            else if (h.Texts.Has(key)) h.T(key);
            else h.Text(e.Event);
        }),
        new("history.when", static (ref Html h, AuditEntry e) => h.Stamp(e.At)),
        new("history.from", static (ref Html h, AuditEntry e) => { if (e.Ip is not null) h.Text(e.Ip); }) { From = ColumnFrom.M },
    ];

    public override async ValueTask Load(PageContext c)
    {
        // one page read: the person and their history in one call and one batch
        var result = await c.Run(readWithHistory, IdOf(c));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        Person = result.Value.Person;
        _entries = result.Value.History;
    }

    public override void Define(PageBody page)
    {
        page.TitleOf(Person.Person.Name).Sub("people.history").Back($"/people/{Id}");
        page.Add(new HeadedCard("history.title", null, new Table<AuditEntry>(_entries, Columns, "history.empty") { LabelKey = "history.title" }));
    }
}
