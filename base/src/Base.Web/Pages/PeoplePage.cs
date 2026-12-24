using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.Extensions.Logging;

namespace Base.Web.Pages;

/// <summary>
/// The people of the app (administration, 0.x: <c>peopleCard()</c> of <c>ui/people.js</c>): a table with the name (a link to the person's own page, where the actions are), the role, the state and where the person comes from. For
/// whoever holds <see cref="BasePermissions.People"/> (the role admin always); every other request is a 403 before anything is read. "Add person" is a page of its own.
/// </summary>
[Page("/people", BasePermissions.People)]
internal sealed class PeoplePage(ListPeople list, AppRoles roles, ReadHubOffer hubOffer) : Page
{
    private Page<PersonListed> _people = new([], null);
    private string _hub = "";

    private static BadgeKind StateKind(string state) => state switch { PersonState.Active => BadgeKind.Ok, PersonState.Blocked => BadgeKind.Danger, _ => BadgeKind.Wait };

    private Column<PersonListed>[] Columns => _columns ??=
    [
        new("people.col.name", static (ref Html h, PersonListed p) => h.Text(p.Person.Name)) { Link = static (ref Html h, PersonListed p) => h.SetUrl(Attr.Href, "/people/", p.Person.Id) },
        new("people.col.role", (ref Html h, PersonListed p) => h.Text(Words.Role(roles, p.Person.Role, h.Texts.Language))),
        new("people.col.state", static (ref Html h, PersonListed p) => Badge.Write(ref h, "people.state." + p.Person.State, StateKind(p.Person.State))),
        new("people.col.origin", (ref Html h, PersonListed p) => Origin(ref h, p.Person, _hub)) { From = ColumnFrom.M, PhoneHide = true },
        new("people.col.last", static (ref Html h, PersonListed p) =>
        {
            if (p.Person.State == PersonState.Invited) { if (p.InviteUntil is { } until) h.T("people.invite_until", ("date", h.StampText(until))); else h.T("people.invite_expired"); }
            else if (p.Person.LastSeen is { } seen) h.Text(h.StampText(seen));     // the column says "Last active" already: only the moment
            else h.T("people.never");
        }) { From = ColumnFrom.L, PhoneHide = true },
    ];

    private Column<PersonListed>[]? _columns;

    /// <summary>Where a person comes from; an account of the app that was joined to the hub says that it signs in with it.</summary>
    internal static void Origin(ref Html h, PersonRow p, string hub)
    {
        if (p.HubLinked) new HubSay("people.linked", hub).Write(ref h);
        else h.T(p.ViaOidc ? "people.via_oidc" : p.ViaHub ? "people.via_hub" : "people.local");
    }

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(list, new PeopleQuery(c.Query("after"), PeopleQuery.DefaultLimit));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _people = result.Value;
        // the name of the hub only when a row needs it
        if (_people.Items.Any(p => p.Person.HubLinked) && await c.Run(hubOffer, default) is { Ok: true } offer) _hub = offer.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("people.title");
        // the main action stands where every page has it: at the right of the title on a computer, in the top bar on a phone
        page.Add(new ActionBar(null, null, new LinkButton("/people/new", "people.add", ButtonKind.Primary) { IconName = Ic.Plus }) { Pill = true });
        page.Add(new Table<PersonListed>(_people.Items, Columns, "people.empty") { LabelKey = "people.title", Empty = new EmptyState(Ic.User, "people.empty") });
        page.Add(new Pager(_people.Next is { } next ? "?after=" + next : null));
    }
}

/// <summary>
/// One person, with every action on them as a button that leads to a dialog page: change the role, a new invitation link (while they have not finished the setup), block or unblock, delete, and their history (0.x put these in the menu
/// of a row; on a phone a row has no room for them). The actions the logic would refuse are not offered: nobody acts on themselves (AUTH-12), and the role of a person of the hub comes from the hub.
/// </summary>
[Page("/people/{id:guid}", BasePermissions.People)]
internal sealed class PersonPage(ReadPerson read, AppRoles roles, ReadHubOffer hubOffer, IEnumerable<IPersonCard> cards, ILogger<PersonPage> log) : Page
{
    private string _hub = "";
    private PersonListed _person = new(new PersonRow(Guid.Empty, "", null, PersonState.Active, false, default, null), null);
    private bool _self;
    private readonly List<IComponent> _cards = [];

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _person = result.Value;
        _self = _person.Person.Id == c.Caller!.UserId;
        if (_person.Person.HubLinked && await c.Run(hubOffer, default) is { Ok: true } offer) _hub = offer.Value;
        // the apps' cards (IPersonCard, decision 866), only once the person is known; one that fails is left out, so block and delete stay reachable
        foreach (var card in cards)
        {
            try { if (await card.LoadAsync(c, _person.Person.Id) is { } part) _cards.Add(part); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "The person card {Card} failed and is left out.", card.GetType().Name); }
        }
    }

    private sealed class Facts(PersonListed listed, AppRoles roles, string hub) : IComponent
    {
        public void Write(ref Html h)
        {
            var p = listed.Person;
            h.Open(Tag.Dl); h.Class("facts"u8);
            h.Open(Tag.Dt); h.T("people.col.role"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.Text(Words.Role(roles, p.Role, h.Texts.Language)); h.Close(Tag.Dd);
            h.Open(Tag.Dt); h.T("people.col.state"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); Badge.Write(ref h, "people.state." + p.State, p.State == PersonState.Active ? "ok" : p.State == PersonState.Blocked ? "danger" : "accent"); h.Close(Tag.Dd);
            h.Open(Tag.Dt); h.T("people.col.origin"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); PeoplePage.Origin(ref h, p, hub); h.Close(Tag.Dd);
            h.Open(Tag.Dt); h.T("people.col.last"); h.Close(Tag.Dt);
            h.Open(Tag.Dd);
            if (p.State == PersonState.Invited) { if (listed.InviteUntil is { } until) h.T("people.invite_until", ("date", h.StampText(until))); else h.T("people.invite_expired"); }
            else if (p.LastSeen is { } seen) h.Text(h.StampText(seen));
            else h.T("people.never");
            h.Close(Tag.Dd);
            h.Close(Tag.Dl);
        }
    }

    public override void Define(PageBody page)
    {
        var p = _person.Person;
        var id = p.Id;
        page.TitleOf(p.Name).Back("/people").Layout("narrow stack");
        var actions = new List<IComponent>();
        if (!p.ViaHub && !p.ViaOidc) actions.Add(new LinkButton($"/people/{id}/role", "people.change_role", ButtonKind.Outline) { IconName = Ic.Edit });
        if (p.State == PersonState.Invited) actions.Add(new LinkButton($"/people/{id}/invite", "people.reinvite", ButtonKind.Outline) { IconName = Ic.Refresh });
        if (p.State == PersonState.Pending)
        {
            actions.Add(new LinkButton($"/people/{id}/approve", "people.approve", ButtonKind.Primary) { IconName = Ic.Check });
            actions.Add(new LinkButton($"/people/{id}/refuse", "people.refuse", ButtonKind.Outline) { IconName = Ic.X });
        }
        if (!_self && p.State == PersonState.Active) actions.Add(new LinkButton($"/people/{id}/block", "people.block", ButtonKind.Outline) { IconName = Ic.Lock });
        if (!_self && p.State == PersonState.Blocked) actions.Add(new LinkButton($"/people/{id}/unblock", "people.unblock", ButtonKind.Outline) { IconName = Ic.Check });
        actions.Add(new LinkButton($"/people/{id}/history", "people.history", ButtonKind.Outline) { IconName = Ic.Clock });
        page.Add(new Card(null, new Facts(_person, roles, _hub), new El(Tag.Div, [.. actions]).Class("cluster")));
        foreach (var card in _cards) page.Add(card);
        if (!_self && !p.ViaOidc) page.Add(new El(Tag.Div, new LinkButton($"/people/{id}/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }).Class("cluster"));
    }
}
