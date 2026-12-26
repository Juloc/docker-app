using Base.Service;

namespace Base.Ui;

/// <summary>
/// The window that floats over the pages of an app (decision 930): the app's answer to "is one open for this caller". Registered in the container as <b>one</b> provider (scoped or singleton) and asked once for each
/// whole page of a signed-in person, before the page is written, so the server writes the finished window and no script swaps it in. Null: nothing is written, the page is byte for byte as without a provider.
/// It should answer from one call of a service (the page's budget of trips counts it). A provider that throws shows no window and never breaks the page.
/// </summary>
public interface IFloatWindow
{
    ValueTask<FloatWindow?> OpenFor(RequestScope scope, Caller caller, CancellationToken ct);
}

/// <summary>The three states of a floating window: the plate at the bottom right, the whole content area, the bar. A phone shows the first two as the whole screen.</summary>
public enum FloatState { Open, Full, Small }

public enum WindowActionKind
{
    /// <summary>The main action (Send): the accent button, at the end of a phone's head.</summary>
    Main,
    /// <summary>A button with its name (a phone: its icon).</summary>
    Plain,
    /// <summary>An icon at the right of the foot (a phone: behind "⋮"): discard.</summary>
    Quiet,
}

/// <summary>
/// One action of a floating window. With <see cref="Href"/> it is a link; without, a button that sends the window's form (<see cref="FloatWindow.FormId"/>), to the form's own address or to <see cref="Action"/>,
/// with <see cref="Name"/> and <see cref="Value"/> when given.
/// </summary>
public sealed record WindowAction(string LabelKey, string Icon, WindowActionKind Kind = WindowActionKind.Plain)
{
    public string? Href { get; init; }
    public string? Action { get; init; }
    public string? Name { get; init; }
    public string? Value { get; init; }

    /// <summary>The name of a <see cref="FilePick.Field(string, string, bool, string)"/> in the body: the action opens that field's choice of files (and sends nothing). Without script it is not shown; the plain input stands in the body.</summary>
    public string? PickField { get; init; }

    /// <summary>The answer of this action is a question: with script it stands as a dialog over the page (<c>DialogHost.js</c>), without script it is the page it was. A redirect in answer closes it and loads the page again.</summary>
    public bool Dialog { get; init; }
}

/// <summary>What an <see cref="IFloatWindow"/> answers: the open window of this caller.</summary>
public sealed record FloatWindow
{
    /// <summary>Which window this is (a draft's id): 1 to 64 characters of letters, digits, dash, underscore. The kept state belongs to it, so another draft opens as open.</summary>
    public required string Key { get; init; }

    /// <summary>The text key of the head's title, or <see cref="TitleText"/> for words of the data.</summary>
    public string? TitleKey { get; init; }
    public string? TitleText { get; init; }

    /// <summary>The first line of the bar; without it the title.</summary>
    public string? BarTitle { get; init; }

    /// <summary>The second line of the bar (the subject).</summary>
    public string? Subtitle { get; init; }

    public string Icon { get; init; } = Ic.Draft;

    /// <summary>
    /// What stands in the window: the app's form. It must not carry <c>autofocus</c> here (a page load must not take the focus); the field the person starts in may be marked <c>data-first</c>, else it is the first one.
    /// </summary>
    public required IComponent Body { get; init; }

    public IReadOnlyList<WindowAction> Actions { get; init; } = [];

    /// <summary>A path of this server that takes a post with the field <c>next</c> (where to go back to), closes the window without discarding and redirects there. With <see cref="FormId"/> the post carries the form's fields too.</summary>
    public string? CloseHref { get; init; }

    /// <summary>
    /// The window is shown as its bar unless this browser brought it up (<c>ShowWindow</c>, or the person opened it from the bar); on a phone, where an open window covers the whole screen, only the page on which it was brought up
    /// shows it open. For a window that is kept on the server and so follows the person to every device. Off (the default): a window nothing is kept about is open.
    /// </summary>
    public bool ShrunkUnlessAsked { get; init; }

    /// <summary>The page of its own with the same body (<c>/compose</c>). On that page the window is not written.</summary>
    public string? PageHref { get; init; }

    /// <summary>The id of the app's form in <see cref="Body"/>.</summary>
    public string? FormId { get; init; }

    /// <summary>
    /// A path of this server the script posts the form <see cref="FormId"/> to, 0.8 s after typing stops and when the page is left. The page's ordinary <c>Post</c> answers it (a redirect counts as saved and is not followed).
    /// Without script the app's own save button does this.
    /// </summary>
    public string? SaveHref { get; init; }
}

/// <summary>The state of the window, kept in a session cookie of the app (<c>state.key</c>, and <c>.f</c> once after the person opened it). The value comes from outside, so it is read with care: anything else means "open".</summary>
public static class FloatWindows
{
    /// <summary>Where the state is posted.</summary>
    public const string Address = "/window";

    /// <summary>The header of the script's background save: the answer to such a post is 204 instead of a redirect.</summary>
    public const string SaveHeader = "X-Base-Save";

    /// <summary>How long a kept state lasts.</summary>
    internal static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    public static string CookieName(AppId app, bool https) => Cookies.Name(app, "window", https);

    public static bool IsKey(string? key) => key is { Length: > 0 and <= 64 } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static FloatState? State(string? word) => word switch { "open" => FloatState.Open, "full" => FloatState.Full, "small" => FloatState.Small, _ => null };

    private static string Word(FloatState state) => state switch { FloatState.Full => "full", FloatState.Small => "small", _ => "open" };

    internal static string Encode(FloatState state, string key, bool focus) => Word(state) + "." + key + (focus ? ".f" : "");

    /// <summary>
    /// The state of a window that is <see cref="FloatWindow.ShrunkUnlessAsked"/>: the bar, unless it was just brought up, or this browser holds a state for this very window and the screen is not a phone's.
    /// </summary>
    internal static FloatState Unasked(string? cookie, string key, FloatState state, bool focus, bool phone) =>
        focus || state == FloatState.Small || (!phone && cookie?.Split('.') is { Length: >= 2 } parts && parts[1] == key) ? state : FloatState.Small;

    /// <summary>What the cookie says about the window <paramref name="key"/>: a value of another window, or none, is "open" (and no focus). An empty key in the cookie (<c>ShowWindow</c>) fits any.</summary>
    internal static (FloatState State, bool Focus) Read(string? cookie, string key)
    {
        if (cookie is null || cookie.Length > 80) return (FloatState.Open, false);
        var parts = cookie.Split('.');
        if (parts.Length is < 2 or > 3 || State(parts[0]) is not { } state || (parts[1].Length > 0 && parts[1] != key)) return (FloatState.Open, false);
        return (state, parts.Length == 3 && parts[2] == "f");
    }
}

/// <summary>
/// The window itself (<c>b-window</c>), written by the server in one of its three states: a dialog that is not modal (the page under it stays usable), its head with the title and the buttons for the states, the app's
/// form, the actions, and the bar it shrinks to. The state buttons are plain posts to <see cref="FloatWindows.Address"/> (PAGE-01); <c>FloatWindow.js</c> changes the state in place, keeps what was typed
/// (<see cref="FloatWindow.SaveHref"/>), puts the focus into the first field when the person opens it and shrinks it on Escape. Rules in <c>FloatWindow.css</c>.
/// </summary>
public sealed class FloatWindowView(FloatWindow window, FloatState state) : IComponent
{
    private string StateForm => "cw-state-" + window.Key;

    /// <summary>The address to come back to after a state change or a close (the page the window stands on).</summary>
    public string Next { get; init; } = "/";

    /// <summary>The person has just opened it: the script puts the focus into the first field.</summary>
    public bool Focus { get; init; }

    /// <summary>In the flow instead of fixed to the window (the catalogue): the close button does nothing.</summary>
    public bool Inline { get; init; }

    private static readonly Attr DataState = Attr.Data("state"), DataFocus = Attr.Data("focus"), DataSave = Attr.Data("save"), DataForm = Attr.Data("form"),
        DataSaved = Attr.Data("saved"), DataUnsaved = Attr.Data("unsaved"), DataPick = Attr.Data("pick");

    public void Write(ref Html h)
    {
        var w = window;
        if (!FloatWindows.IsKey(w.Key)) throw new ArgumentException("A window key is 1 to 64 characters of letters, digits, dash, underscore.");
        Local(w.CloseHref); Local(w.PageHref); Local(w.SaveHref); Local(Next);
        foreach (var a in w.Actions) if (a.PickField is not null && (a.Href is not null || !FilePick.NameOk(a.PickField))) throw new ArgumentException("A file action names a pick field and has no address.");
        if (w.FormId is null && (w.SaveHref is not null || w.Actions.Any(a => a.Href is null && a.PickField is null))) throw new ArgumentException("A window whose actions or saving use its form names it (FormId).");

        h.Use("c/FloatWindow.js"); h.Use("c/FloatKeys.css"); h.Use("c/FloatField.css");
        h.Open(Tag.BWindow); h.Class("cw"u8); if (Inline) h.Class("cw-inline"u8);
        h.Set(DataState, state == FloatState.Full ? "full" : state == FloatState.Small ? "small" : "open");
        if (Focus) h.Flag(DataFocus);
        if (w.SaveHref is not null) { h.Set(DataSave, w.SaveHref); h.Set(DataForm, w.FormId!); h.AttrT(DataSaved, "window.saved"); h.AttrT(DataUnsaved, "window.unsaved"); }

        Form.Begin(ref h, FloatWindows.Address, "cw-state", StateForm);
        Hidden(ref h, "key", w.Key);
        Hidden(ref h, "next", Next);
        h.Close(Tag.Form);

        h.Open(Tag.Section); h.Class("cw-win"u8); h.Set(Attr.Role, "dialog"); h.Set(Attr.AriaModal, "false"); h.Set(Attr.AriaLabelledBy, "cw-title-" + w.Key);
        h.Open(Tag.H2); h.Class("cw-title"u8); h.Set(Attr.Id, "cw-title-" + w.Key); Title(ref h); h.Close(Tag.H2);
        h.Open(Tag.P); h.Class("cw-saved"u8); h.Set(Attr.Role, "status"); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("cw-ctl"u8);
        StateButton(ref h, "small", "window.shrink", "cw-shrink", Ic.Minus, Ic.Down);
        StateButton(ref h, "full", "window.full", "cw-tofull", Ic.Expand, null);
        StateButton(ref h, "open", "window.restore", "cw-toopen", Ic.Collapse, null);
        if (w.CloseHref is not null) CloseButton(ref h, w);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("cw-body"u8); h.Class("stack"u8); w.Body.Write(ref h); h.Close(Tag.Div);
        if (w.Actions.Count > 0) Actions(ref h, w);
        h.Close(Tag.Section);

        h.Open(Tag.Button); h.Class("cw-bar"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, StateForm); h.Set(Attr.NameOf, "state"); h.Set(Attr.Value, "open");
        Icon.WriteSmall(ref h, w.Icon);
        h.Open(Tag.Span); h.Class("cw-bar-text"u8);
        h.Open(Tag.B); if (w.BarTitle is not null) h.Text(w.BarTitle); else Title(ref h); h.Close(Tag.B);
        if (w.Subtitle is not null) { h.Open(Tag.Span); h.Text(w.Subtitle); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Up);
        h.Close(Tag.Button);
        h.Close(Tag.BWindow);
    }

    private void Title(ref Html h)
    {
        if (window.TitleText is not null) h.Text(window.TitleText);
        else h.T(window.TitleKey ?? throw new ArgumentException("A window has a TitleKey or a TitleText."));
    }

    private static void Local(string? path)
    {
        if (path is not null && !RequestChecks.IsLocalPath(path)) throw new ArgumentException($"'{path}' is not a path of this server.");
    }

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }

    private void StateButton(ref Html h, string value, string labelKey, string cls, string icon, string? phoneIcon)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Quiet, true, false); h.Class(cls);
        h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, StateForm); h.Set(Attr.NameOf, "state"); h.Set(Attr.Value, value);
        ButtonLook.Content(ref h, labelKey, icon, true);
        if (phoneIcon is null) Icon.Write(ref h, icon);
        else
        {
            h.Open(Tag.Span); h.Class("cw-wide"u8); Icon.Write(ref h, icon); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("cw-phone"u8); Icon.Write(ref h, phoneIcon); h.Close(Tag.Span);
        }
        h.Close(Tag.Button);
    }

    // with the app's form named, closing sends its fields to the close address, so nothing typed is lost even without script; else a small form of its own
    private void CloseButton(ref Html h, FloatWindow w)
    {
        if (!Inline && w.FormId is null)
        {
            Form.Begin(ref h, w.CloseHref!, "cw-close", "cw-close");
            h.Close(Tag.Form);
        }
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Quiet, true, false); h.Class("cw-x"u8);
        ButtonLook.Content(ref h, "window.close", Ic.X, true);
        if (Inline) h.Set(Attr.Type, "button");
        else
        {
            h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, w.FormId ?? "cw-close"); h.Set(Attr.FormAction, w.CloseHref!); h.Flag(Attr.FormNoValidate);
            h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, Next);
        }
        Icon.Write(ref h, Ic.X);
        h.Close(Tag.Button);
    }

    private static void Actions(ref Html h, FloatWindow w)
    {
        h.Open(Tag.Div); h.Class("cw-acts"u8);
        foreach (var a in w.Actions) if (a.Kind == WindowActionKind.Main) Act(ref h, w, a);
        foreach (var a in w.Actions) if (a.Kind == WindowActionKind.Plain) Act(ref h, w, a);
        var quiet = w.Actions.Where(a => a.Kind == WindowActionKind.Quiet).ToList();
        if (quiet.Count > 0)
        {
            h.Open(Tag.Span); h.Class("cw-quiet"u8);
            foreach (var a in quiet) Act(ref h, w, a);
            h.Close(Tag.Span);
            // a phone's head has no room for them: the same actions behind "⋮"
            h.Use("c/Menu.js");
            h.Open(Tag.BMenu); h.Class("cw-more"u8);
            Menu.Begin(ref h, false);
            h.Open(Tag.Summary); ButtonLook.Classes(ref h, ButtonKind.Quiet, true, false); h.AttrT(Attr.AriaLabel, "window.more"); h.AttrT(Attr.Title, "window.more"); Icon.Write(ref h, Ic.More); h.Close(Tag.Summary);
            h.Open(Tag.Div); h.Class("menu"u8);
            foreach (var a in quiet) Act(ref h, w, a, menu: true);
            h.Close(Tag.Div);
            h.Close(Tag.Details);
            h.Close(Tag.BMenu);
        }
        h.Close(Tag.Div);
    }

    private static void Act(ref Html h, FloatWindow w, WindowAction a, bool menu = false)
    {
        var tag = a.Href is null ? Tag.Button : Tag.A;
        var quiet = a.Kind == WindowActionKind.Quiet;
        h.Open(tag);
        if (menu) h.Class("menu-item"u8);
        else
        {
            ButtonLook.Classes(ref h, a.Kind == WindowActionKind.Main ? ButtonKind.Primary : quiet ? ButtonKind.Quiet : ButtonKind.Tonal, quiet, false);
            h.Class(a.Kind == WindowActionKind.Main ? "cw-main" : "cw-act");
        }
        if (a.Href is not null) h.Set(Attr.Href, a.Href);
        else if (a.PickField is not null) { h.Class("cw-pick"u8); h.Set(Attr.Type, "button"); h.Set(DataPick, "pick-" + a.PickField); }
        else
        {
            h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, w.FormId!);
            if (a.Action is not null) { Local(a.Action); h.Set(Attr.FormAction, a.Action); }
            if (a.Name is not null) { h.Set(Attr.NameOf, a.Name); h.Set(Attr.Value, a.Value ?? ""); }
            if (a.Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        }
        if (!menu) ButtonLook.Content(ref h, a.LabelKey, a.Icon, quiet);
        if (quiet && !menu) Icon.Write(ref h, a.Icon); else Icon.WriteSmall(ref h, a.Icon);
        if (menu) { h.Open(Tag.Span); h.T(a.LabelKey); h.Close(Tag.Span); }
        else if (!quiet) { h.Open(Tag.Span); h.Class("cw-label"u8); h.T(a.LabelKey); h.Close(Tag.Span); }
        h.Close(tag);
    }
}
