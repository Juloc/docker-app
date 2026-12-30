using Base.Core;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// The route and the permission of a page. A page without a permission cannot be made: the guard of every page is in this attribute (SEC-03).
/// A page that needs no session says so with <see cref="Public"/> in the place of the permission, so it can never be public by forgetting.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class PageAttribute : Attribute
{
    /// <summary>In the place of the permission: this page is open to everybody, signed in or not (the sign-in page, an about page).</summary>
    public const string Public = "*";

    public string Route { get; }
    public string Permission { get; }
    public bool IsPublic => Permission == Public;

    /// <summary>The largest body of a post to this page. A form is small; the door's pages take 4 KiB, as the 0.x door did.</summary>
    public int MaxBody { get; init; } = DefaultMaxBody;

    public const int DefaultMaxBody = 64 * 1024;

    /// <summary>The page takes a post and shows nothing at a get (a sign-out button has no page of its own): a get answers 405.</summary>
    public bool PostOnly { get; init; }

    /// <summary>
    /// A page that another site sends a person to (the consent page of connect, CONTRACT-03). The session cookie is <c>SameSite=Strict</c> (AUTH-02), so a visit that arrives from another site carries none even for a person who is signed in here;
    /// asking them to sign in again would be wrong. With this, a visit without a session that may be such an arrival (<c>Sec-Fetch-Site</c> says <c>cross-site</c>, or the browser says nothing) is answered ONCE with a page of ours that moves on to
    /// the same address (<see cref="GoOn"/>): that visit starts on our own site, so the cookie comes with it. The address carries <see cref="BounceMark"/>, so there is at most one bounce; a visit that still has no session goes to the sign-in page as any page does.
    /// Every page that needs a session does this for a plain visit of which the browser says itself that it comes from another site (<see cref="RequestChecks.IsVisitFromAnotherSite"/>, decision 1052): a start from the home screen of a phone is one.
    /// This is for a page that must do it also when the browser says nothing, and that takes the marked address as it is.
    /// </summary>
    public bool BounceCrossSite { get; init; }

    /// <summary>
    /// A page for people who are not signed in (the sign-in): a post of a browser that turns out to have a session is not handled and not refused, it goes on to where the form wanted to go (<c>next</c>, a path of this server, else the start).
    /// The form was drawn for a visit whose cookie the browser had withheld, so it holds no form token (decision 1052).
    /// </summary>
    public bool SignedOutOnly { get; init; }

    /// <summary>
    /// The page is never shown in a frame, not even by the connected hub of an app that is <c>Embeddable</c> (SEC-01): its answers carry <c>frame-ancestors 'none'</c> and <c>X-Frame-Options: DENY</c> whatever the app allows. For a page with a button that hands
    /// out something (the consent page of connect, CONTRACT-03), where a frame is a way to click it unseen.
    /// </summary>
    public bool NeverFramed { get; init; }

    /// <summary>
    /// The page's script makes &lt;style&gt; elements (the DOM renderer of a terminal library does): the answer gets a fresh nonce, <c>style-src-elem 'self' 'nonce-…'</c> in its policy and the nonce in
    /// <c>&lt;meta name="style-nonce"&gt;</c> for the script to put on its elements (SEC-02, decision 420). <c>script-src</c> and style attributes stay as strict as on every other page.
    /// A page that does not say so has no nonce. The pages that do are listed in a test.
    /// </summary>
    public bool StyleNonce { get; init; }

    /// <summary>
    /// The workspace this page shows, one of the four that are script by nature (PAGE-01, decision 389); none for every other page. A page that shows a <see cref="WorkspaceStart"/> must name it here, and only these pages
    /// may need script. The answer carries <c>X-Base-Workspace</c> with its name.
    /// </summary>
    public Workspace Workspace { get; init; }

    public bool IsWorkspace => Workspace != 0;

    /// <summary>
    /// Whether an ordinary link to this page opens it as a window over the page (DIALOG-01). <see cref="PageWindow.Auto"/> (the default) finds it: yes when the page's code calls <c>AddDialog</c>. Say <see cref="PageWindow.Never"/>
    /// for a page that is a list or a whole page and shows a dialog only in a rare case (each press on a link to it would ask for it twice), <see cref="PageWindow.Always"/> for a card the search cannot see.
    /// </summary>
    public PageWindow Window { get; init; }

    /// <summary>The query field that marks a visit as already bounced once: <c>1</c> on a page that asked for it, <see cref="BounceFromOutside"/> on every other page.</summary>
    public const string BounceMark = "_bounced", BounceFromOutside = "2";

    public PageAttribute(string route, string permission)
    {
        if (string.IsNullOrWhiteSpace(route) || route[0] != '/') throw new ArgumentException("A page route starts with a slash.", nameof(route));
        if (string.IsNullOrWhiteSpace(permission)) throw new ArgumentException("A page names its permission.", nameof(permission));
        Route = route;
        Permission = permission;
    }
}

/// <summary>How an ordinary link opens a page (<see cref="PageAttribute.Window"/>).</summary>
public enum PageWindow { Auto, Always, Never }

/// <summary>What a page may ask for. A page over a budget logs one warning; the tests fail it. Declare more only with a reason.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class BudgetAttribute : Attribute
{
    public int Calls { get; init; } = 3;
    public int Trips { get; init; } = 3;
    public int Kb { get; init; } = 100;

    /// <summary>True for the budget a page gets when it declares none (made by the runner, never by an attribute). A page that declares one tells it in <c>X-Base-Budget</c> as <c>declared=1</c>; the page budget test needs it for a page whose Execute service reaches the database (PERF-02).</summary>
    internal bool IsDefault { get; init; }

    /// <summary>The time the server may take, warm, in ms; 0 is the default of the kind (30 for a page, 100 for a part). Measured and reported by the walkthrough, never a gate in CI (PERF-01).</summary>
    public int Ms { get; init; }
}

/// <summary>
/// A page loads, then renders: <see cref="Load"/> fetches all data (it may await), <see cref="Define"/> builds the frame and awaits nothing and
/// touches no data. A new instance is made for every request, so a page keeps what it loaded in its fields. Pages call services, never SQL.
/// </summary>
public abstract class Page
{
    public abstract ValueTask Load(PageContext c);

    public abstract void Define(PageBody page);

    /// <summary>
    /// What a page does with a form posted to it, after the guard has let it through (a session, the permission, the origin and the form token, SEC-04).
    /// A page that overrides it takes POST at its route; one that does not answers 405. Call services through <c>c.Run</c>, then answer with
    /// <see cref="PageResult.Redirect"/> or, when the input was wrong, <see cref="PageResult.From"/> the error.
    /// </summary>
    public virtual ValueTask<PageResult> Post(PageContext c, FormData form) => ValueTask.FromResult(PageResult.Fail(Error.Invalid("invalid", "This page takes no form.")));

    /// <summary>The entered values and the errors of a failed post, while <see cref="Define"/> runs (empty on a first visit: a fresh state of this page's own, so <see cref="FormState.When"/> works). Give it to the fields.</summary>
    public FormState Form { get; private set; } = FormState.New();

    internal void SetForm(FormState state) => Form = state;

    /// <summary>"Really?" over this page, set by the pipeline when a post reached a critical step that no press confirmed (<see cref="ReallyStep"/>); never set by a page.</summary>
    internal IComponent? Really { get; set; }

    internal FormState PostedForm => Form;
}

/// <summary>What a page knows of its request.</summary>
public sealed class PageContext
{
    private readonly RequestScope _scope;
    private readonly Microsoft.AspNetCore.Http.HttpRequest _request;

    private readonly AppId? _app;

    internal PageContext(RequestScope scope, Caller? caller, Microsoft.AspNetCore.Http.HttpRequest request, CancellationToken ct, AppId? app = null)
    {
        _app = app;
        _scope = scope;
        Caller = caller;
        _request = request;
        Ct = ct;
    }

    /// <summary>The key under which a page that was asked to speak another language says so (<see cref="SpeakIn"/>); the host reads it when it writes the answer.</summary>
    internal const string SpeakKey = "base.speak";

    /// <summary>
    /// The visit came from another site (a link in a mail, a start from the home screen), also after the page of ours between (decision 1052). The load of a page changes nothing anyway; what it notes by the way (seen, chosen, begun) it leaves out for such a visit,
    /// because the person may not have meant it.
    /// </summary>
    public bool FromOutside => RequestChecks.IsVisitFromAnotherSite(_request);

    /// <summary>
    /// The person has just opened the floating window (<see cref="IFloatWindow"/>, decision 930): the next page shows it open with the cursor in its first field, whatever state an earlier one left.
    /// Call it in the post that opens it, before the redirect.
    /// </summary>
    public void ShowWindow() => KeepState(FloatState.Open, "", focus: true);

    /// <summary>Keeps the state of the window as it was posted to <see cref="FloatWindows.Address"/>. False for an unknown state or key: nothing is kept.</summary>
    public bool KeepWindow(string state, string key, bool focus)
    {
        if (FloatWindows.State(state) is not { } known || !FloatWindows.IsKey(key)) return false;
        KeepState(known, key, focus && known != FloatState.Small);
        return true;
    }

    private void KeepState(FloatState state, string key, bool focus)
    {
        if (_app is not { } app) return;
        _request.HttpContext.Response.Cookies.Append(FloatWindows.CookieName(app, _request.IsHttps), FloatWindows.Encode(state, key, focus), Cookies.Options(_request, FloatWindows.Kept));
    }

    /// <summary>
    /// Writes THIS answer in <paramref name="language"/> (one of the app's languages, else nothing changes) and keeps it for this device as the language cookie, for a page nobody is signed in on: the welcome step of the first start, whose language choice is the first thing the person
    /// does, so the next steps speak it (decision 802). A signed-in person's language is their own setting and wins.
    /// </summary>
    public void SpeakIn(string? language)
    {
        if (language is { Length: > 0 and <= 20 } && Caller is null) _request.HttpContext.Items[SpeakKey] = language;
    }

    /// <summary>
    /// The token of the pending second step of a sign-in (the cookie the first step set, <see cref="PageResult.NextStep"/>), or null when the request has none. It only names a step, which the server looks up by its hash and checks (its address, its age, its tries);
    /// nothing else of a request is read through it.
    /// </summary>
    public string? StepToken => _app is { } app && _request.Cookies.TryGetValue(Cookies.StepName(app, _request.IsHttps), out var v) && v.Length is > 0 and <= 100 ? v : null;

    /// <summary>
    /// The token of a device the person asked the sign-in to remember (the cookie of <see cref="Cookies.DeviceName"/>, AUTH-18), or null when the request has none. It only names a device; the server looks it up by its hash for the person whose password was right.
    /// </summary>
    public string? DeviceToken => _app is { } app && _request.Cookies.TryGetValue(Cookies.DeviceName(app, _request.IsHttps), out var v) && v.Length is > 0 and <= 100 ? v : null;

    /// <summary>Who asks. Null only on a public page that someone opens without a session.</summary>
    public Caller? Caller { get; }

    public CancellationToken Ct { get; }

    /// <summary>The request itself (its cookies, headers, and for an upload <c>Request.Form.Files</c>; the text fields of a post come as <see cref="FormData"/>). What a page reads from the address goes through <see cref="Query"/> and <see cref="Route"/>, which are the checked ways.</summary>
    public Microsoft.AspNetCore.Http.HttpRequest Request => _request;

    /// <summary>Whether the caller has this permission (in memory). A page uses it to show or hide what only some people may do; the service still checks.</summary>
    public bool Allows(string permission) => _scope.Allows(permission);

    /// <summary>The name of a cookie of this app; null outside an app (a test).</summary>
    internal string? CookieName(string kind) => _app is { } app ? Cookies.Name(app, kind, _request.IsHttps) : null;

    /// <summary>Set by <see cref="Fail"/>: the answer is then this error and nothing is rendered.</summary>
    public Error? Error { get; private set; }

    public string? Query(string name)
    {
        return _request.Query.TryGetValue(name, out var v) ? v.ToString() : null;
    }

    /// <summary>Every value of a name that the query repeats (<c>?created=week&amp;created=month</c>), in the order given; empty when there is none. A caller checks each against what it offers.</summary>
    public string[] QueryAll(string name) => _request.Query.TryGetValue(name, out var v) ? [.. v.OfType<string>()] : [];

    /// <summary>A value of the query that was given exactly once; null when it is missing or given more than once (nobody may hide a second value behind the first).</summary>
    public string? QueryOnce(string name)
    {
        var values = _request.Query.TryGetValue(name, out var v) ? v : default;
        return values.Count == 1 ? values[0] : null;
    }

    /// <summary>A value of the page's route (<c>/items/{id:guid}</c>), as text; null when the route has no such value.</summary>
    public string? Route(string name) =>
        _request.RouteValues.TryGetValue(name, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>A route value that is an id; null when it is missing or not an id (a route written with <c>:guid</c> never lets one through).</summary>
    public Guid? RouteGuid(string name) => Guid.TryParse(Route(name), out var id) ? id : null;

    public Guid? QueryGuid(string name) => Guid.TryParse(Query(name), out var id) ? id : null;

    /// <summary>A whole number of the query, or null when it is missing or not a number.</summary>
    public int? QueryInt(string name) => int.TryParse(Query(name), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>A yes or no of the query: <c>1</c> is true, <c>0</c> is false, anything else (or nothing) is null.</summary>
    public bool? QueryFlag(string name) => Query(name) switch { "1" => true, "0" => false, _ => null };

    /// <summary>The path and the query of this request, where a form of the page returns to (the 0.x person menu came back to the same page too).</summary>
    public string Here => RequestChecks.LocalOrNull(_request.Path.ToUriComponent() + _request.QueryString.ToUriComponent()) ?? "/";

    public async ValueTask<Result<TOut>> Run<TIn, TOut>(Service<TIn, TOut> service, TIn input)
    {
        var result = await _scope.Run(service, input, Ct);
        // a critical step that no press confirmed: the pipeline, not the page, answers with "Really?" on the same page (AUTH-15, decision 762), whatever the page does with the error
        if (!result.Ok && result.Error!.Code == StepUpRule.NeededCode) StepUp = result.Error;
        return result;
    }

    /// <summary>
    /// Runs a write service with work done inside its own transaction (<see cref="WriteHooks"/>: a step that must commit or roll back WITH the service, run after the AUTH-12 check and before the service). A wrong input or a missing permission refuses the call before any of it runs.
    /// </summary>
    public ValueTask<Result<TOut>> Run<TIn, TOut>(Service<TIn, TOut> service, TIn input, WriteHooks hooks)
    {
        _scope.NextWrite = hooks;
        return Run(service, input);
    }

    /// <summary>Set when a service refused the call because no press confirmed it (see <see cref="StepUpRule"/>); the answer is then the same page with "Really?".</summary>
    internal Error? StepUp { get; private set; }

    /// <summary>The status of the page when it is shown (200 unless the page says otherwise: a link that leads nowhere is 404). Set by <see cref="Respond"/>.</summary>
    internal int? StatusCode { get; private set; }

    /// <summary>Shows the page with this status instead of 200 (the card of a dead invitation link is a 404, as the page shows it).</summary>
    public void Respond(int status) => StatusCode = status;

    /// <summary>The address of this server as the client reached it, <c>scheme://host</c>: what a page needs to show a full link (the invitation link of an administrator).</summary>
    public string Origin => $"{_request.Scheme}://{_request.Host}";

    /// <summary>Gives up: the request ends with this error (a status and a short text).</summary>
    public void Fail(Error error) => Error = error;

    private List<IFileAnswer>? _files;

    /// <summary>Set by <see cref="File"/>: the answer is then this file and nothing is rendered (the last one given, when a page gave several).</summary>
    internal IFileAnswer? Answered => _files is { Count: > 0 } ? _files[^1] : null;

    /// <summary>Closes every file answer this page made, except the one that was written: one that lost to a failure, a redirect or a step-up, or that the page replaced, must not keep its stream open.</summary>
    internal async ValueTask DisposeFilesAsync()
    {
        if (_files is null) return;
        foreach (var file in _files) await file.DisposeAsync();
        _files = null;
    }

    /// <summary>
    /// Answers this GET with a file instead of the page (decision 586): a download at <c>/sites/{id}/download?path=...</c>. Call it from <c>Load</c> once the page has checked that the person may have the file (answer <c>NotFound</c> to one they may not read, as to
    /// one that is not there); the session and the permission of the page were checked before <c>Load</c> ran. The answer is the strict one of <c>FileAnswer</c> (<c>PageContext.File(FileAnswer.Stream(stream, "application/zip", "site.zip"))</c>). A failure, a redirect or
    /// a step-up that the page also asks for wins, and the stream is closed.
    /// </summary>
    public void File(IFileAnswer answer) => (_files ??= []).Add(answer ?? throw new ArgumentNullException(nameof(answer)));

    /// <summary>Set by <see cref="Away"/>: the answer is then a 302 to this address of another server and nothing is rendered.</summary>
    public string? AwayTo { get; private set; }

    /// <summary>
    /// Whether an address may be sent to with <see cref="Away"/>: absolute, <c>https</c> (<c>http</c> for this machine), no user, no fragment, no backslash and no control character. The same rule as <see cref="PageResult.GoOn"/>.
    /// </summary>
    public static bool CanSendAway(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && url.All(c => c >= 0x20 && c != 0x7f && c != '\\' && c != '#');

    /// <summary>
    /// Does not show this page: the browser is sent on to another server with a 302 (decision 758: the silent sign-in through the hub, a GET that has no form to refuse). Only for an address the server made itself from its own settings (the hub's authorization address with
    /// its state), never a value a request said; anything that fails <see cref="CanSendAway"/> is a mistake of the code that throws. A get only: a post answers with <see cref="PageResult.GoOn"/>.
    /// </summary>
    public void Away(string url) =>
        AwayTo = CanSendAway(url) ? url : throw new ArgumentException("Going away takes an absolute https address (http for this machine), without user, fragment or backslash.", nameof(url));

    /// <summary>Set by <see cref="Redirect"/>: the answer is then a 303 to this path and nothing is rendered.</summary>
    public string? RedirectTo { get; private set; }

    /// <summary>
    /// Does not show this page: the person goes to another page of this server (a signed-in person at the sign-in page, a setup that is over). Only a path of this server;
    /// anything else is a mistake of the code, as in <see cref="PageResult.Redirect"/>.
    /// </summary>
    public void Redirect(string to) =>
        RedirectTo = RequestChecks.IsLocalPath(to) ? to : throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));
}

/// <summary>
/// The page being built: its heading (a text key, or a text of the page itself such as the title of an entry), the way back, the actions of its one list, and the parts of its body.
/// A page of a signed-in person gets the shell around it by itself (SHELL-01); <see cref="Door"/> and the error pages do not.
/// </summary>
public sealed class PageBody
{
    internal readonly List<IComponent> Children = [];
    internal readonly List<IComponent> ActionList = [];
    internal string? TitleKey { get; private set; }
    internal string? TitleText { get; private set; }
    internal string? SubKey { get; private set; }
    internal string? SubText { get; private set; }
    internal string? BackHref { get; private set; }
    internal string LayoutClasses { get; private set; } = "stack";
    internal bool IsDialog { get; private set; }
    internal bool NoHead { get; private set; }

    /// <summary>The page wrote its own heading (<see cref="WithoutHead"/>): the shell bar then shows no title either, so nothing stands twice.</summary>
    internal bool NoBarTitle { get; private set; }

    /// <summary>The place this page says it belongs to (<see cref="Place"/>); null when it says none.</summary>
    internal string? NamedPlace { get; private set; }

    /// <summary>
    /// The page names the place that holds it (decision 570): a detail page opened from "Today" (<c>/items/{id}?from=/today</c>) calls <c>Place("/today")</c> after checking <c>from</c> itself, and the phone's pill, the side list and the desk window mark
    /// that place instead of the one the address would give. The shell uses it only when it equals the path of a place this person may see; a hidden or unknown path is ignored (never marks a hidden place, never throws).
    /// </summary>
    public PageBody Place(string path)
    {
        NamedPlace = path;
        return this;
    }

    /// <summary>The page keeps its own title on a phone (Caddy 7): the calm bar hides it there, because the bar says it already; a deep page whose bar says only the way back (an item, a person) asks for it.</summary>
    internal bool KeepsTitle { get; private set; }

    /// <summary>A deep page on a phone keeps its title and sub in the page (the bar then shows no title of its own); wide screens are as before.</summary>
    public PageBody KeepTitle()
    {
        KeepsTitle = true;
        return this;
    }

    /// <summary>What the page puts into the top bar of an app with <see cref="AppFrame.TopBar"/> (decision 438), between the app's name and the bell: its tabs, a path. Ignored by the menu frame.</summary>
    internal IComponent? TopSlot { get; private set; }

    /// <summary>The page's own menu lines for a phone's bar (decision 523): sort, view, refresh, an item's actions. They are the first group of the bar's one "⋮", above the bell, the settings and the account.</summary>
    internal MenuItem[]? HeadMenuItems { get; private set; }

    /// <summary>
    /// The lines of this page that belong in a menu (sort, view, refresh, the actions of the item shown) go into the bar's one "⋮" on a phone (decision 523, "one ⋮ per phone screen"): they stand first in its popover, then a line,
    /// then the bell, the settings and the account. A page never draws a second "⋮" of its own beside it. A wide screen has no "⋮": the page keeps its own place for these lines there (the page head, a toolbar).
    /// </summary>
    public PageBody HeadMenu(params MenuItem[] items)
    {
        HeadMenuItems = items.Length == 0 ? null : items;
        return this;
    }

    /// <summary>The page's script fills lines of its own into the bar's "⋮" (<see cref="HeadMenuSlot"/>).</summary>
    internal bool HeadSlotWanted { get; private set; }

    /// <summary>
    /// The page asks for a place in the bar's one "⋮" that its script fills (a sort or a view that changes without a reload, so the server cannot write the lines): the frame writes an empty hidden group and loads <c>HeadLines.js</c>,
    /// which gives the page <c>window.baseHeadMenu.set(lines)</c> (lines are <c>{ icon, label, checked?, danger?, href? }</c> or <c>'-'</c>; a line without <c>href</c> fires <c>base-head-line</c> on document with <c>detail.index</c>).
    /// A page without this call loads nothing. Without script the group stays hidden (PAGE-01): the lines of <see cref="HeadMenu"/> are the ones that work then.
    /// </summary>
    public PageBody HeadMenuSlot()
    {
        HeadSlotWanted = true;
        return this;
    }

    /// <summary>The page's own part of the side menu (<see cref="SideSlot"/>).</summary>
    internal IComponent? SidePart { get; private set; }

    /// <summary>
    /// The page's own part in the side menu of a wide screen (decision 910), below the places and above the foot: a small month, the calendars. The places and the part scroll together; without it the menu is as ever.
    /// A phone has no side menu, so what the part holds must be reachable there another way (a calendar: <see cref="CalendarBar.InTopBar"/>). Under the settings the menu holds the areas and the part is not drawn.
    /// </summary>
    public PageBody SideSlot(IComponent part)
    {
        SidePart = part;
        return this;
    }

    /// <summary>Puts a part into the top bar of an app with <see cref="AppFrame.TopBar"/> (decision 438), between the app's name and the bell; the menu frame ignores it.</summary>
    public PageBody TopBarSlot(IComponent part)
    {
        TopSlot = part;
        return this;
    }

    /// <summary>The desktop shell this page is framed by instead of the SHELL-01 frame (<see cref="DeskFrame"/>, SHELL-03). Only a page that names <c>Workspace.Desktop</c> may; the frame fails the request when it does not.</summary>
    internal DeskFrame? DesktopFrame { get; private set; }

    public PageBody Desktop(DeskFrame frame)
    {
        DesktopFrame = frame;
        return this;
    }

    /// <summary>The page is its parts alone, with no shell, no head and no main (a widget in a frame, SHELL-04).</summary>
    internal bool IsBare { get; private set; }

    internal PageBody Bare()
    {
        IsBare = true;
        return this;
    }

    /// <summary>
    /// The page is its parts alone like <see cref="Bare"/>, and its own origin may frame it (<c>frame-ancestors 'self'</c>, nobody else; SEC-02): the isolated preview of the catalogue. <paramref name="scheme"/> is <c>light</c> or <c>dark</c> and
    /// sets <c>data-scheme</c> on the root element of this answer only (anything else is dropped, nothing is stored).
    /// </summary>
    public PageBody Alone(string? scheme)
    {
        IsBare = true;
        FramedBySelf = true;
        Scheme = scheme is "light" or "dark" ? scheme : null;
        return this;
    }

    /// <summary>This page's own bar at the bottom of the frame, in place of the app's (<c>BaseAppOptions.FrameBar</c>): the catalogue's demo of it. A soft page change keeps a bar only between pages that both write one.</summary>
    public PageBody FrameBar(IComponent bar)
    {
        OwnBar = bar;
        return this;
    }

    internal IComponent? OwnBar { get; private set; }

    internal bool FramedBySelf { get; private set; }
    internal string? Scheme { get; private set; }

    /// <summary>The page shows frames of its own origin (<c>frame-src 'self'</c> in its policy, nothing else is added): the catalogue's single view, which frames its bare answer.</summary>
    public PageBody FramesSelf()
    {
        FramesOwn = true;
        return this;
    }

    internal bool FramesOwn { get; private set; }

    /// <summary>The page plays a video that its own script puts together from pieces (Media Source, HLS): <c>media-src 'self' blob:</c> in the policy of this answer, nothing else is opened (SEC-02, decision 1112). A file played from its address needs none of this.</summary>
    public PageBody Streams()
    {
        PlaysStreams = true;
        return this;
    }

    internal bool PlaysStreams { get; private set; }

    /// <summary>The frame of the door: the page is one card in the middle of an empty page (<c>main.auth</c>), as sign-in and setup have always looked.</summary>
    internal bool IsDoor { get; private set; }

    public PageBody Door()
    {
        IsDoor = true;
        return this;
    }

    /// <summary>The heading and the title of the browser tab, a text key.</summary>
    public PageBody Title(string key)
    {
        TitleKey = key;
        TitleText = null;
        return this;
    }

    /// <summary>The heading and the title of the tab as a text the page has itself (the title of an entry); it is encoded.</summary>
    public PageBody TitleOf(string text)
    {
        TitleText = text;
        TitleKey = null;
        return this;
    }

    /// <summary>The second line under the heading, a text key.</summary>
    public PageBody Sub(string key)
    {
        SubKey = key;
        SubText = null;
        return this;
    }

    public PageBody SubOf(string text)
    {
        SubText = text;
        SubKey = null;
        return this;
    }

    /// <summary>A deep page's way back: a path of this server (SHELL-01).</summary>
    public PageBody Back(string href)
    {
        BackHref = href;
        return this;
    }

    internal readonly List<(string Path, MenuBadge Badge)> Badges = [];

    /// <summary>
    /// A dot, a count or a mark on a place of the menu, from what this page has read (<see cref="MenuBadge"/>): <c>page.Badge("/inbox", MenuBadge.Of(unread))</c>. It costs no trip: the frame reads nothing of its own. A place the person may not
    /// see shows none; a path that is no place shows none. The badge is on the pages that give it: a count on every page is a deferred part or a live channel (design 1.0, section 6).
    /// </summary>
    public PageBody Badge(string placePath, MenuBadge badge)
    {
        Badges.Add((placePath, badge));
        return this;
    }

    /// <summary>
    /// An action of the page: it joins the page's ONE list of actions, like those of an <see cref="ActionBar"/> (decision 1091), so it stands in the pill of a computer and in a phone's top bar, never in the page's head. The first primary one is the main
    /// action. A "Back" is no action: the arrow is (<see cref="Back"/>).
    /// </summary>
    public PageBody Action(IComponent action)
    {
        if (action is LinkButton { LabelKey: "common.back" } or Button { LabelKey: "common.back" }) throw new ArgumentException("\"Back\" is no action of a page: PageBody.Back draws the arrow.", nameof(action));
        ActionList.Add(action);
        return this;
    }

    /// <summary>The tabs beside the title (<see cref="HeadTabs"/>).</summary>
    internal IComponent? TabsInHead { get; private set; }

    /// <summary>
    /// The page's tabs (a <see cref="Capsule"/>: what the list is grouped by) stand right beside the title on a computer; on a phone, where the bar shows the title, they are the first line of the page over its full width, each as wide as
    /// the others. For a page of a place (with a way back they stand at the right of the head). Needs a page head (not with <see cref="HeadUnseen"/> or <see cref="WithoutHead"/>).
    /// </summary>
    public PageBody HeadTabs(Capsule tabs)
    {
        TabsInHead = tabs;
        return this;
    }

    internal bool Compact { get; private set; }

    /// <summary>
    /// The head of a page of many cards: the title is small on a computer (22px) and the tabs of <see cref="HeadTabs"/> stand at the right end of its line (on a phone over the full width), so the same head
    /// sits in one place on every page that has it.
    /// </summary>
    public PageBody CompactHead()
    {
        Compact = true;
        return this;
    }

    /// <summary>The layout classes of the page: <c>stack</c> (the default), <c>narrow stack</c> (a form, a detail: lines stay readable), <c>columns</c> (a grid of cards, two rows high where a card is <see cref="Card.Tall"/>, a whole row where it is <see cref="Card.Wide"/>: an overview; settings are <c>narrow stack</c>, one column of 720 px).</summary>
    public PageBody Layout(string classes)
    {
        LayoutClasses = classes;
        return this;
    }

    /// <summary>The page is a dialog written as a page (DIALOG-01): no page head, the <see cref="DialogCard"/> is the page. Use <see cref="AddDialog"/>.</summary>
    public PageBody AddDialog(DialogCard dialog)
    {
        IsDialog = true;
        NoHead = true;
        BackHref ??= dialog.CloseHref;       // without script the bar's way back leads to the page the dialog came from (decision 490); the card has no cross of its own on a phone
        Children.Add(dialog);
        return this;
    }

    /// <summary>The same for a dialog a page makes of its own components (the question with a name in it, the page that shows a link once).</summary>
    public PageBody AddDialog(IComponent dialog)
    {
        IsDialog = true;
        NoHead = true;
        if (dialog is ConfirmDialog confirmDialog) BackHref ??= confirmDialog.CancelHref;
        else if (dialog is IClosesTo closes) BackHref ??= closes.CloseHref;      // a FormDialog: the way back is where its cross leads
        Children.Add(dialog);
        return this;
    }

    /// <summary>The same for the question before something that cannot be undone.</summary>
    public PageBody AddDialog(Confirm confirm)
    {
        IsDialog = true;
        NoHead = true;
        BackHref ??= confirm.CancelHref;
        Children.Add(confirm);
        return this;
    }

    /// <summary>A page whose body starts at the top, with no page head (0.4.7: a view with no title draws none).</summary>
    public PageBody WithoutHead()
    {
        NoHead = true;
        NoBarTitle = true;
        return this;
    }

    /// <summary>The words of the phone's bar when they are not the page's title, see <see cref="HeadInPage"/>.</summary>
    internal string? BarText { get; private set; }

    /// <summary>The page's heading stands in its own body, the phone's bar says something all the same (<see cref="HeadInPage"/>).</summary>
    internal bool OwnHeading { get; private set; }

    /// <summary>
    /// A page whose heading is a part of its body (the banner of a title): no page head is written, and the bar of a phone says <paramref name="barText"/> (where the person is, "Anime") with the way back of <see cref="Back"/> before it, in the place of
    /// the app's name. A computer has no bar, so nothing of it shows there. Null: the page's own title.
    /// </summary>
    public PageBody HeadInPage(string? barText = null)
    {
        (NoHead, OwnHeading, BarText) = (true, true, barText);
        return this;
    }

    /// <summary>
    /// A page that shows no head but keeps its heading (decision 893): the page's title (<see cref="Title"/> or <see cref="TitleOf"/>, set before or after) is written once as an unseen <c>h1</c> at the start of the page, for a
    /// screen reader and for a page without style (PAGE-01), and on a phone the top bar shows it too (the heading is unseen, so nothing stands twice). A wide screen has no page head; its top row shows the name beside the arrow back (decision 1061), except where a <see cref="CalendarBar"/> holds that arrow. Actions go
    /// into an <see cref="ActionBar"/>: there is no head to hold <see cref="Action"/>. <see cref="WithoutHead"/> (the page writes its own heading) leaves the app's name in the bar.
    /// </summary>
    public PageBody HeadUnseen()
    {
        if (!Children.Exists(static c => c is UnseenHeading)) Children.Insert(0, new UnseenHeading(this));
        NoHead = true;
        NoBarTitle = false;
        BarTitleOnPhoneOnly = true;
        return this;
    }

    /// <summary>The page's title stands in the phone's bar only (<see cref="HeadUnseen"/>): the shell marks it so the stylesheet leaves it out from 900 px.</summary>
    internal bool BarTitleOnPhoneOnly { get; private set; }

    /// <summary>The same as <see cref="HeadUnseen"/> (a wide screen starts with its first card, a phone's bar shows the title); kept for the apps that call it.</summary>
    public PageBody HeadInBar() => HeadUnseen();

    private sealed class UnseenHeading(PageBody page) : IComponent
    {
        public void Write(ref Html h)
        {
            if (page.TitleKey is null && page.TitleText is null) return;
            h.Open(Tag.H1); h.Class("sr-only"u8);
            if (page.TitleKey is { } key) h.T(key); else h.Text(page.TitleText!);
            h.Close(Tag.H1);
        }
    }

    /// <summary>The card headings of this page ("Steps", "Safety net") at 18 px and 650, in the text colour, as the updates pages draw them; the default is the one small heading of every page.</summary>
    public PageBody LargeHeadings()
    {
        Large = true;
        return this;
    }

    /// <summary>A phone shows the search of this page's list as a field in the page, above the list, instead of the search key in the top bar: the field takes its own line and the bar needs no "⋮" for it.</summary>
    public PageBody SearchInPage()
    {
        SearchStays = true;
        return this;
    }

    /// <summary>A long name in a phone's bar is first written one step smaller (15 px instead of 17), and only then cut.</summary>
    public PageBody FitBarTitle()
    {
        FitTitle = true;
        return this;
    }

    internal bool Large { get; private set; }
    internal bool SearchStays { get; private set; }
    internal bool FitTitle { get; private set; }

    public PageBody Add(IComponent component)
    {
        Children.Add(component);
        if (component is CalendarBar { InTopBar: true } bar) TopSlot = bar.Top;      // the bar's phone form (decision 910)
        return this;
    }
}
