using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>The fields of a posted form, by name. A name that was not sent is an empty text, so a page never meets a null.</summary>
public sealed class FormData(IFormCollection sent)
{
    private IFormCollection form = sent;

    public static readonly FormData Empty = new(FormCollection.Empty);

    internal IFormCollection Raw => form;

    internal bool Has(string name) => form.ContainsKey(name);

    /// <summary>The value of a field of the pipeline's own, taken out of the form: what a page reads afterwards does not hold it.</summary>
    internal string Take(string name)
    {
        if (!form.TryGetValue(name, out var taken)) return "";
        form = new FormCollection(form.Where(p => !string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase), form.Files);
        return taken.ToString();
    }

    public string Get(string name) => form.TryGetValue(name, out var v) ? v.ToString() : "";

    /// <summary>Every value sent under this name, in order (the check boxes of a list that share one name). Empty when none was sent.</summary>
    public IReadOnlyList<string> GetAll(string name) => form.TryGetValue(name, out var v) ? [.. v.Where(x => x is not null).Select(x => x!)] : [];
}

/// <summary>
/// What a form shows when the server answers it again (FORM-02): the values the person entered, kept, and for each wrong field a short code, written in
/// words at the field. Without a failed post it is empty: the fields show their own starting values.
/// </summary>
public sealed class FormState
{
    public static readonly FormState Empty = new(null, null);

    /// <summary>A fresh empty state of its own (nothing entered, no errors): what a page's <see cref="Page.Form"/> is on a first visit, and what a part outside a page takes when it registers conditions (<see cref="When"/>), which the shared <see cref="Empty"/> refuses.</summary>
    public static FormState New() => new(null, null);

    private readonly FormData? _entered;
    private readonly IReadOnlyDictionary<string, string>? _errors;

    internal FormState(FormData? entered, IReadOnlyDictionary<string, string>? errors, Error? problem = null)
    {
        _entered = entered;
        _errors = errors;
        _problem = problem;
    }

    private readonly Error? _problem;

    /// <summary>The form is shown again after a mistake: what stands in it was typed and is not stored.</summary>
    internal bool Unsaved => _entered is not null && (_errors is { Count: > 0 } || _problem is not null);

    private bool _problemRead, _noticeClaimed;

    /// <summary>
    /// A state as a failed post leaves it, made by hand: what was entered and the code of each wrong field. For the catalogue and for tests of a component; a page never makes one, it
    /// gets its state from the pipeline (<see cref="Page.Form"/>).
    /// </summary>
    /// <param name="focus">Whether the first wrong control asks for the focus as it does after a real post (FORM-02). The catalogue says false: an example that steals the focus scrolls the whole page to itself.</param>
    public static FormState Failed(IReadOnlyDictionary<string, string> entered, IReadOnlyDictionary<string, string> errors, bool focus = true) =>
        new(new FormData(new FormCollection(entered.ToDictionary(e => e.Key, e => new Microsoft.Extensions.Primitives.StringValues(e.Value)))), errors) { _noFocus = !focus };

    private bool _noFocus;

    /// <summary>
    /// The failure of the whole form when it is not about one field (a sign-in that failed, a lockout, a name that is taken). Null on a first visit and when every problem has a field.
    /// A page that does not read this still shows it: the first form written on the page puts it at its top as a notice, with the text of its code (<c>err.&lt;code&gt;</c>, else <c>err.failed</c>; FORM-02). A page that reads it
    /// (to place the notice itself, or to choose the form) says it shows it, and the forms write nothing of their own.
    /// </summary>
    public Error? Problem { get { _problemRead = true; return _problem; } }

    /// <summary>The problem for the notice the first form writes by itself; null when the page took it into its own hands, when there is none, and after it was given once.</summary>
    internal Error? ClaimNotice(string? formId = null)
    {
        if (_problem is null || _problemRead || _noticeClaimed) return null;
        if (PostedId.Length > 0 && formId != PostedId) return null;          // the page has several forms and says which one was sent: the notice stands in that one
        _noticeClaimed = true;
        return _problem;
    }

    private readonly List<(string Name, string[] Values, string Key)> _when = [];
    private static readonly Attr DataOn = Attr.Data("on");
    private const string WhenSlots = "abcdefghijklmnop";

    /// <summary>
    /// A slot (a letter, <c>a</c> to <c>p</c>) for "the control <paramref name="name"/> holds one of <paramref name="values"/>": <see cref="ShownWhen"/> asks for it. The same name and the same set of values (in any order) give the same slot,
    /// so two blocks on one condition share it. The choice controls of this state (<see cref="FormSelect"/>, <see cref="FormSegmented"/>, <see cref="ChoiceTiles"/>, <see cref="FormCheck"/>) mark every option whose value is in a registered
    /// set with <c>data-on</c>, and the kit's static CSS shows or hides a block by it (no script, no inline style). A form holds 16 different sets; a 17th throws, loudly, at the page's first render. Register before the page is written
    /// (the constructor of the part is in time).
    /// </summary>
    public string When(string name, params string[] values)
    {
        if (ReferenceEquals(this, Empty)) throw new InvalidOperationException("FormState.Empty is shared by every page and holds no conditions: use the page's own state (Page.Form) or FormState.New().");
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (values is null || values.Length == 0) throw new ArgumentException("A condition needs at least one value.", nameof(values));
        var set = values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var key = name + "\0" + string.Join("\0", set);
        for (var i = 0; i < _when.Count; i++) if (_when[i].Key == key) return WhenSlots[i].ToString();
        if (_when.Count >= WhenSlots.Length) throw new InvalidOperationException("A form holds at most 16 different conditions (ShownWhen); this is the 17th: " + name + ".");
        _when.Add((name, set, key));
        return WhenSlots[_when.Count - 1].ToString();
    }

    /// <summary>The slots, space-separated, of the registered conditions on <paramref name="name"/> that the option <paramref name="value"/> belongs to; null when there is none.</summary>
    internal string? WhenSlotsOf(string name, string value)
    {
        if (_when.Count == 0) return null;
        System.Text.StringBuilder? sb = null;
        for (var i = 0; i < _when.Count; i++)
            if (_when[i].Name == name && Array.IndexOf(_when[i].Values, value) >= 0) (sb ??= new()).Append(sb.Length > 0 ? " " : "").Append(WhenSlots[i]);
        return sb?.ToString();
    }

    /// <summary>
    /// For a hand-made radio, check box or option: writes <c>data-on="…"</c> on the element being opened when its <paramref name="value"/> is in a condition registered for <paramref name="name"/>
    /// (call it between <c>h.Open</c> and the next child, with the other attributes). Writes nothing when no <see cref="ShownWhen"/> uses the pair.
    /// </summary>
    public void WhenAttr(ref Html h, string name, string value)
    {
        if (WhenSlotsOf(name, value) is { } slots) h.Set(DataOn, slots);
    }

    /// <summary>Whether the person's own entries are shown (an answer to a failed post).</summary>
    public bool Entered => _entered is not null;

    /// <summary>The hidden field a <see cref="Form"/> with an id writes: the id of the form, so the answer to a post knows which of the page's forms was sent.</summary>
    public const string FormField = "_form";

    /// <summary>The id of the form that was posted; empty when the page's forms have no ids or nothing was posted.</summary>
    public string PostedId => _entered is { } e ? e.Get(FormField) : "";

    /// <summary>
    /// The value to show in a field: what was entered, else the starting value. When the posted form said which form it was (a <see cref="Form"/> with an <see cref="Form.Id"/>), a name that form did not send is the starting value,
    /// so reading a value of another form of the page never gives "empty"; the controls themselves do the same by the form they stand in.
    /// </summary>
    public string Value(string name, string start = "") => _entered is { } e ? (PostedId.Length > 0 && !e.Has(name) ? start : e.Get(name)) : start;

    /// <summary>The values entered under a name that was sent several times (the boxes of a <see cref="CheckList"/>) when its form was posted, else <paramref name="start"/>.</summary>
    public IReadOnlyList<string> Values(string name, IReadOnlyList<string>? start = null) => _entered is { } e ? (PostedId.Length > 0 && !e.Has(name) ? start ?? [] : e.GetAll(name)) : start ?? [];

    internal IReadOnlyList<string> ValuesIn(string? formId, string name, IReadOnlyList<string>? start) => Owns(formId) ? _entered!.GetAll(name) : start ?? [];

    /// <summary>Whether this state is the answer to a post of the form with this id (or to a post of a page whose forms have no ids): only then that form shows what was entered and its failure.</summary>
    public bool WasPosted(string formId) => Owns(formId);

    /// <summary>Whether the post that is answered was the form with this id (or the page's forms carry no ids, then every form counts as sent): only then its controls show what was entered.</summary>
    internal bool Owns(string? formId) => _entered is not null && (PostedId.Length == 0 || formId == PostedId);

    /// <summary>The value of a control that stands in the form <paramref name="formId"/>: what was entered when that form was posted, else the starting value (the other forms of a page keep theirs).</summary>
    internal string ValueIn(string? formId, string name, string start = "") => Owns(formId) ? _entered!.Get(name) : start;

    private bool _focusClaimed;

    /// <summary>
    /// The first wrong control of a form, in the order the page writes them, asks for the focus (FORM-02) and the others do not: true once. A state without errors never gives it.
    /// </summary>
    internal bool ClaimFocus()
    {
        if (_errors is null || _focusClaimed || _noFocus) return false;
        _focusClaimed = true;
        return true;
    }

    /// <summary>The code of the problem of a field (<c>required</c>, <c>too_long</c>, ...), or null.</summary>
    public string? Error(string name) => _errors is not null && _errors.TryGetValue(name, out var code) ? code : null;
}

/// <summary>
/// A file answer that a page may give (decision 586): the one implementation is <c>FileAnswer</c> of the web module, which writes the strict headers; the interface lets the page pipeline run it without knowing the module, and close one that was never written (a page that gave up after it made one).
/// </summary>
public interface IFileAnswer : Microsoft.AspNetCore.Http.IResult, IAsyncDisposable;

/// <summary>What a page answers to a post: go to another page, show the form again with its errors, or fail.</summary>
public sealed class PageResult
{
    internal enum Kind { Redirect, ShowAgain, Show, Fail, RedirectOut, HandBack, File }

    internal Kind Which { get; }
    internal string? To { get; }

    /// <summary>For <see cref="Kind.RedirectOut"/>: the address and the hosts the code of the page allows. Checked by the host of the page, which also knows the environment.</summary>
    internal Uri? Out { get; private init; }
    internal string[] OutHosts { get; private init; } = [];
    internal int ShowStatus { get; private init; } = StatusCodes.Status200OK;
    internal string? Hint { get; }
    internal (string Name, int Value)[] HintValues { get; private init; } = [];
    internal HintAction? HintAction { get; private init; }
    internal HintItem? HintItem { get; private init; }
    internal bool HintProblem { get; private init; }
    internal Error? Error { get; }

    /// <summary>A next step (<see cref="Onward(string, string?)"/>): the post goes to <see cref="To"/>, not back to where the person came from.</summary>
    internal bool Onwards { get; private init; }

    /// <summary>The value of the session cookie to set with a redirect (a sign-in); never rendered and never logged.</summary>
    internal string? SessionToken { get; private init; }

    /// <summary>The <see cref="SessionToken"/> is the value of the FRAMED session cookie (<c>SameSite=None</c>, <c>Partitioned</c>, AUTH-02, decision 759), not the normal one.</summary>
    internal bool Framed { get; private init; }

    /// <summary>The token of the pending second step of a sign-in to put into its cookie with a redirect (<see cref="NextStep"/>); never rendered and never logged.</summary>
    internal string? StepToken { get; private init; }

    /// <summary>How long the cookie of <see cref="StepToken"/> lives (the step itself ends at the same time): five minutes for the code, longer for the setup of an authenticator (<see cref="RenderStep"/>).</summary>
    internal TimeSpan StepLife { get; private init; } = TimeSpan.FromMinutes(5);

    /// <summary>The token of a remembered device to put into its own cookie with a redirect (<see cref="SignedIn"/>, AUTH-18); never rendered and never logged.</summary>
    internal string? DeviceToken { get; private init; }

    /// <summary>Clear the cookie of the pending second step with this redirect (a sign-in that is finished, or a step that is over).</summary>
    internal bool ClearStep { get; private init; }

    /// <summary>Clear the session cookie with a redirect (a sign-out).</summary>
    internal bool EndSession { get; private init; }

    /// <summary>With <see cref="EndSession"/>: the browser keeps its storage, so the service worker and the push subscription of the device stay.</summary>
    internal bool KeepsDevice { get; private init; }

    private PageResult(Kind which, string? to = null, string? hint = null, Error? error = null)
    {
        Which = which;
        To = to;
        Hint = hint;
        Error = error;
    }

    /// <summary>
    /// A sign-in succeeded: 303 to a page of this server and the session cookie with it. The pipeline owns the cookie (its name, its rules, AUTH-02); the page
    /// only hands over the value the service returned. <paramref name="deviceToken"/>: the person asked to remember this device (AUTH-18), which goes into its own cookie.
    /// </summary>
    public static PageResult SignedIn(string to, string sessionToken, string? hintKey = null, string? deviceToken = null) =>
        RequestChecks.IsLocalPath(to) && !string.IsNullOrEmpty(sessionToken)
            ? new(Kind.Redirect, to, hintKey) { SessionToken = sessionToken, ClearStep = true, DeviceToken = string.IsNullOrEmpty(deviceToken) ? null : deviceToken }
            : throw new ArgumentException("A sign-in goes to a path of this server and brings a session.", nameof(to));

    /// <summary>
    /// The hand-over of a session to an app in a cross-site frame succeeded (decision 759, AUTH-02): 303 to a page of this server and the FRAMED session cookie with it. The pipeline owns the cookie and its attributes; the page only hands over the value the service returned.
    /// </summary>
    public static PageResult SignedInFramed(string to, string sessionToken) =>
        RequestChecks.IsLocalPath(to) && !string.IsNullOrEmpty(sessionToken)
            ? new(Kind.Redirect, to) { SessionToken = sessionToken, Framed = true }
            : throw new ArgumentException("A sign-in goes to a path of this server and brings a session.", nameof(to));

    /// <summary>
    /// The password was right and a second step follows (AUTH-06, decision 417): 303 to the page of the code, and the token of the pending step goes into its own cookie (HttpOnly, SameSite=Strict, limited to the sign-in pages, five minutes). No session is made.
    /// The pipeline owns the cookie; the page only hands over the value the service returned.
    /// </summary>
    public static PageResult NextStep(string to, string stepToken) =>
        RequestChecks.IsLocalPath(to) && !string.IsNullOrEmpty(stepToken)
            ? new(Kind.Redirect, to) { StepToken = stepToken }
            : throw new ArgumentException("A step goes to a path of this server and brings a token.", nameof(to));

    /// <summary>
    /// The password was right and the second factor has to be SET UP first (an imported person, decision 757): the page is rendered now as the answer to the post (as <see cref="Render"/>, it shows the key and the recovery codes once), and the token of the pending step goes into its own cookie
    /// for <paramref name="life"/> (HttpOnly, SameSite=Strict, limited to the sign-in pages). No session is made.
    /// </summary>
    public static PageResult RenderStep(string stepToken, TimeSpan life) =>
        !string.IsNullOrEmpty(stepToken) && life > TimeSpan.Zero && life <= TimeSpan.FromHours(1)
            ? new(Kind.Show) { StepToken = stepToken, StepLife = life }
            : throw new ArgumentException("A step brings a token and a life of up to an hour.", nameof(stepToken));

    /// <summary>The pending second step is over (its tries are used, or it ran out): 303 to a page of this server, with a hint, and the cookie of the step is cleared. No session is made.</summary>
    public static PageResult StepEnded(string to, string? hintKey = null) =>
        RequestChecks.IsLocalPath(to) ? new(Kind.Redirect, to, hintKey) { ClearStep = true } : throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));

    /// <summary>The session ended: 303 to a page of this server and the session cookie is cleared.</summary>
    public static PageResult SignedOut(string to) =>
        RequestChecks.IsLocalPath(to) ? new(Kind.Redirect, to) { EndSession = true } : throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));

    /// <summary>
    /// As <see cref="SignedOut"/>, for an account that only leaves the active place of this browser (several accounts, decision 1156): the session cookie is cleared, but the device keeps its service worker and push subscription (<c>Clear-Site-Data</c> names only the cache).
    /// </summary>
    public static PageResult LeftAccount(string to) =>
        RequestChecks.IsLocalPath(to) ? new(Kind.Redirect, to) { EndSession = true, KeepsDevice = true } : throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));

    /// <summary>
    /// The session ended and the person goes on to another server: the session cookie is cleared and the answer is a page that moves on by itself to the absolute address (<see cref="GoOn"/>; a 303 from a form to another server is refused by the content policy's <c>form-action</c>). Only for an address the server made from its own settings (the sign-out of the hub, which then ends its own session
    /// and comes back), never from what a request said: it must be <c>https</c>, or <c>http</c> for this machine, and hold no control character.
    /// </summary>
    public static PageResult SignedOutAway(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) && url.All(c => c >= 0x20 && c != 0x7f)
            ? new(Kind.Redirect, url) { EndSession = true }
            : throw new ArgumentException("A redirect to another server is an https address (http for this machine only).", nameof(url));

    /// <summary>
    /// Goes on to ANOTHER origin after a post: a page that moves on by itself (<see cref="Base.Ui.GoOn"/>, status 200, a <c>refresh</c> and a link, no script) and not a 303, which the content policy's <c>form-action 'self'</c> refuses for a form's answer. The policy stays as it is.
    /// Only for an address that this very request checked as where the person may go: the checked return address of a grant (CONTRACT-03, with the code and the state added by the server), never a value a request said as it stands. It must be absolute, <c>https</c>
    /// (<c>http</c> for this machine), without user and password, a fragment, a backslash or a control character; anything else is a mistake of the code that throws. The session stays as it is.
    /// </summary>
    public static PageResult GoOn(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && url.All(c => c >= 0x20 && c != 0x7f && c != '\\' && c != '#')
            ? new(Kind.Redirect, url)
            : throw new ArgumentException("Going on to another origin takes an absolute https address (http for this machine), without user, fragment or backslash.", nameof(url));

    /// <summary>
    /// A sign-in succeeded and the page is rendered now as the answer (status 200, as <see cref="Render"/>) with the session cookie set: for a page that must show something ONCE after the sign-in (the recovery codes of an invitation finished with a passkey, decision 788, AUTH-07), which a redirect
    /// would lose. The pipeline owns the cookie; the page only hands over the value the service returned. The page that follows is the person's own and carries no state of this answer.
    /// </summary>
    public static PageResult RenderSignedIn(string sessionToken) =>
        !string.IsNullOrEmpty(sessionToken) ? new(Kind.Show) { SessionToken = sessionToken } : throw new ArgumentException("A sign-in brings a session.", nameof(sessionToken));

    /// <summary>
    /// The page is rendered now, as the answer to the post, with the state the post left in the page (status 200). Its data is not loaded again: it is what the post
    /// produced (the second step of a setup, which shows what must be shown once). Nothing is kept for a later request.
    /// </summary>
    public static PageResult Render(int status = StatusCodes.Status200OK) => new(Kind.Show) { ShowStatus = status };

    /// <summary>
    /// The form is shown again with what was entered, and the error as the notice of the form or at its fields (status 422; a lockout is 429). Unlike
    /// <see cref="ShowAgain"/> the error needs no field: a sign-in that failed names none (AUTH-08).
    /// </summary>
    public static PageResult Again(Error error) => new(Kind.ShowAgain, error: error);

    /// <summary>
    /// 303 to a page of this server, with an optional hint: the key of a text, shown once by the next page ("Saved"). An address that is not a local
    /// path is a mistake of the code (it would be an open redirect) and throws.
    /// </summary>
    public static PageResult Redirect(string to, string? hintKey = null) =>
        RequestChecks.IsLocalPath(to) ? new(Kind.Redirect, to, hintKey) : throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));

    /// <summary>
    /// 303 to a page of this server with a hint that has whole numbers in its text (<c>"{changed} changed, {kept} kept"</c>: <paramref name="values"/>) and/or one link of the own server (<paramref name="action"/>: "Done. Undo"; a path of this server,
    /// else a mistake of the code that throws). Only whole numbers travel, never words or data, so nothing personal enters an address or the cookie (<see cref="HintCookie"/>); the next page reads them back and checks them again.
    /// <paramref name="item"/> names the one thing the hint is about (decision 571): only its kind and id travel; the next page asks the app's <see cref="IHintNames"/> for its title (only if the person may read it) and puts it where the text has <c>{name}</c>;
    /// without a name the text <c>hintKey + ".plain"</c> is shown instead.
    /// </summary>
    public static PageResult Redirect(string to, string hintKey, (string Name, int Value)[]? values = null, HintAction? action = null, HintItem? item = null)
    {
        if (!RequestChecks.IsLocalPath(to)) throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));
        HintCookie.Encode(hintKey, values ?? [], action, item);          // refuses a wrong name, number, link or item now, in the code that made it
        return new(Kind.Redirect, to, hintKey) { HintValues = values ?? [], HintAction = action, HintItem = item };
    }

    /// <summary>
    /// As <see cref="Redirect(string, string, ValueTuple{string, int}[], HintAction?, HintItem?)"/>, for a post that did not work, or only in part, and that no field of a form can say (decision 1128): the next page shows the hint with a warning sign instead of
    /// the check, as an alert, and it stays until the person closes it. For a wrong field show the form again (<see cref="Again(Error)"/>).
    /// </summary>
    public static PageResult Problem(string to, string hintKey, (string Name, int Value)[]? values = null, HintAction? action = null, HintItem? item = null)
    {
        var next = Redirect(to, hintKey, values, action, item);
        return new(Kind.Redirect, to, hintKey) { HintValues = next.HintValues, HintAction = next.HintAction, HintItem = next.HintItem, HintProblem = true };
    }

    /// <summary>
    /// As <see cref="Redirect(string, string?)"/>, for a next step: the person goes to <paramref name="to"/> even when the form says where they came from (decision 1061). A plain redirect with a notice to a page above the posted one,
    /// to a page of one thing or to a place of the app counts as "done" and leads back; say this when the page named here is where the person has to go.
    /// </summary>
    public static PageResult Onward(string to, string? hintKey = null) =>
        RequestChecks.IsLocalPath(to) ? new(Kind.Redirect, to, hintKey) { Onwards = true } : throw new ArgumentException("A redirect goes to a path of this server.", nameof(to));

    /// <summary>The same with the numbers, the link and the item of a hint (<see cref="Redirect(string, string, ValueTuple{string, int}[], HintAction?, HintItem?)"/>).</summary>
    public static PageResult Onward(string to, string hintKey, (string Name, int Value)[]? values = null, HintAction? action = null, HintItem? item = null)
    {
        var next = Redirect(to, hintKey, values, action, item);
        return new(Kind.Redirect, to, hintKey) { HintValues = next.HintValues, HintAction = next.HintAction, HintItem = next.HintItem, Onwards = true };
    }

    /// <summary>
    /// Goes to ANOTHER server after a post, safely (SEC-02): the address is one the server only knew after its own call (the authorization address of a bank), and <paramref name="allowedHosts"/> are the hosts the CODE of the page or service names, never a value
    /// of the request. Refused, with a 500 and a line in the log (host and path only, never the query or the fragment), when: the address is not absolute; the scheme is not <c>https</c>; it has a user; the host is not exactly one of the allowed hosts (no case, after IDN
    /// normalisation; no wildcard, no subdomain, no trailing dot); the port is not the default; or the list is empty. Only when the host environment is Development, a loopback host (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>) in the list may use <c>http</c> and any port
    /// (a fake provider of the developer). The answer is a page that moves on by itself (<see cref="Base.Ui.GoOn"/>, status 200, <c>no-store</c>, the security headers), not a 303: the content policy's <c>form-action 'self'</c> makes a browser refuse a 303 that answers a form
    /// (decision 239). The session stays as it is.
    /// </summary>
    public static PageResult RedirectOut(Uri to, params string[] allowedHosts) => new(Kind.RedirectOut) { Out = to, OutHosts = allowedHosts ?? [] };

    /// <summary>
    /// Hands a sign-in back to a native app (decision 587): the answer is status 200 with <c>Refresh: 0; url=scheme://host?name=value</c> and a page with the same address as one button (a 303 from a form to a custom scheme is refused by the content policy's
    /// <c>form-action 'self'</c>, and a page without script cannot move on otherwise). The scheme must be on the app's list (<c>BaseAppOptions.HandBackSchemes</c>); a scheme that is not is a mistake of the code, the request ends with a 500 and a line in the log
    /// (the scheme and the host, never the query). Names and values are percent-encoded. A scheme or a host of the wrong shape, a scheme on the short list of web, browser and dangerous ones (<c>http</c>, <c>javascript</c>, <c>ssh</c> ...), a pair with an empty name or an address over 2000 characters throws here; an empty query is fine and gives <c>scheme://host</c>. The session stays as it is.
    /// Only for what the person asked for in this request (the pairing code of a native app, with the state it sent).
    /// </summary>
    public static PageResult HandBack(string scheme, string host, IReadOnlyList<(string Name, string Value)> query)
    {
        if (!HandBackRules.IsCustomScheme(scheme)) throw new ArgumentException("A hand-back goes to the custom scheme of a native app (lower case letters, digits, '+', '-', '.'), never to a scheme on the short list of web, browser and dangerous ones.", nameof(scheme));
        if (!HandBackRules.IsHost(host)) throw new ArgumentException("The host of a hand-back address is a plain name (letters, digits, '-', '.', '_').", nameof(host));
        if (query is null || query.Any(q => string.IsNullOrEmpty(q.Name))) throw new ArgumentException("Every value of a hand-back address has a name.", nameof(query));
        var address = HandBackRules.Build(scheme, host, query);
        if (address.Length > HandBackRules.MaxLength) throw new ArgumentException("The hand-back address is too long.", nameof(query));
        return new(Kind.HandBack, address) { HandBackScheme = scheme };
    }

    /// <summary>
    /// A file as the answer to a post (decision 586): a download or a picture that the page's own form asks for. The page's guard has already run (the session, the permission, the origin and the form token), and the answer is the strict one of
    /// <c>FileAnswer</c> of the web module (<c>PageResult.File(FileAnswer.Bytes(data, "text/csv", "export.csv"))</c>): the headers of every file answer, an attachment when it has a name. A page that answers a GET with a
    /// file does it from its load, with <see cref="PageContext.File"/>.
    /// </summary>
    public static PageResult File(IFileAnswer answer) => new(Kind.File) { Answer = answer ?? throw new ArgumentNullException(nameof(answer)) };

    /// <summary>For <see cref="Kind.File"/>: the file to answer.</summary>
    internal IFileAnswer? Answer { get; private init; }

    /// <summary>For <see cref="Kind.HandBack"/>: the scheme, which the host of the page checks against the app's list.</summary>
    internal string? HandBackScheme { get; private init; }

    /// <summary>The page is rendered again with what was entered and each error at its field; the status is 422. The error must name its fields.</summary>
    public static PageResult ShowAgain(Error error) =>
        error.Fields is { Count: > 0 } ? new(Kind.ShowAgain, error: error) : throw new ArgumentException("Showing a form again needs an error with fields.", nameof(error));

    /// <summary>The request ends with this error (a status and a short text).</summary>
    public static PageResult Fail(Error error) => new(Kind.Fail, error: error);

    /// <summary>The usual answer to the error of a service: wrong fields show the form again, anything else fails.</summary>
    public static PageResult From(Error error) => error.Fields is { Count: > 0 } ? ShowAgain(error) : Fail(error);

    /// <summary>The status of the shown-again form: 429 for a lockout, else 422.</summary>
    internal int AgainStatus => Error is { Kind: ErrorKind.TooMany } ? StatusCodes.Status429TooManyRequests : StatusCodes.Status422UnprocessableEntity;
}
