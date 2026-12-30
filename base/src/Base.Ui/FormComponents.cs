using Base.Service;

namespace Base.Ui;

/// <summary>
/// A form that is sent by the browser itself: method post, and a hidden field with the session's token (SEC-04), which the server compares before it
/// runs anything. No script sends or checks it (PAGE-01). The children are laid out in a column.
/// </summary>
public sealed class Form(string action, params IComponent[] children) : IComponent
{
    private static readonly Attr EnctypeAttr = Attr.Of("enctype");

    /// <summary>The layout class of the form: <c>stack</c> (a column) by default; the door's forms use <c>auth-form</c>; empty for none (a small form of one button).</summary>
    public string Layout { get; init; } = "stack";

    /// <summary>The id of the form, so a button outside it (the foot of a dialog) can send it with <c>form="id"</c>.</summary>
    public string? Id { get; init; }

    /// <summary>
    /// The purpose of the critical step this form posts to (the <c>StepUp</c> of its service): then the button of the form IS the confirmation of that step (decision 465, AUTH-15) and the person presses once. A form that does not say so is answered with "Really?" on the same page (decision 762, <see cref="ReallyStep"/>). The button must name the action ("Install") and the page
    /// must show what it does (the words <c>stepup.for.&lt;purpose&gt;</c> or the page's own question). It counts only for a service that declares this very purpose, for a person's session, with the form token and the own origin; never for another purpose.
    /// </summary>
    public string? Confirms { get; init; }

    /// <summary>A form that only asks (a search, a filter): method get, no token, and what is typed lands in the address.</summary>
    public bool Get { get; init; }

    /// <summary>The names of the parts of the page this form swaps in place after it posts in the background (decision 731, <see cref="Swap"/>). Null: a plain form. Not for a form that only asks (<see cref="Get"/>).</summary>
    public IReadOnlyList<string>? SwapParts { get; init; }

    /// <summary>The form posts as <c>multipart/form-data</c> (<c>enctype</c>): needed for a form with a file input, a <see cref="FileDrop"/> field or a <see cref="FilePick"/> field, else the browser sends only the names of the files. The session's token still comes first.</summary>
    public bool Multipart { get; init; }

    /// <summary>A settings form that saves at once, without a save button (decision 877, <see cref="AutoSave"/>). Its page answers a post as ever (a redirect on success, the form again on a mistake).</summary>
    public bool Autosave { get; init; }

    /// <summary>With <see cref="Autosave"/>: the names of the fields (space separated) whose change needs the page written again, such as the language.</summary>
    public string Reload { get; init; } = "";

    /// <summary>A form for a larger edit (a dialog, a page of its own): leaving with unsaved changes asks first (decision 877, <c>LeaveGuard.js</c>).</summary>
    public bool Guard { get; init; }

    /// <summary>The browser sends this form itself, also from a dialog over the page (<c>data-native</c>, DialogHost.js): for a step that must be a whole page load (a switch of the account, decision 1156).</summary>
    public bool Native { get; init; }

    /// <summary>The form of a page of its own (<see cref="FormPage{T}"/>): a post of it is a step that was sent, whatever its address (<c>data-own-form</c>, Return.js, decision 1061).</summary>
    internal bool Own { get; init; }

    public void Write(ref Html h)
    {
        var swap = !Get && Swap.Open(ref h, SwapParts);
        Begin(ref h, action, Layout, Id, Get, autosave: Autosave ? Reload : null, guard: Guard, multipart: Multipart, own: Own, native: Native);
        if (!Get && Confirms is { } purpose) WriteConfirms(ref h, purpose);
        // a form with an id says which form it is in its post, so a page of several forms knows which one was sent and the others keep their own values (FormState)
        if (!Get && Id is not null) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, FormState.FormField); h.Set(Attr.Value, Id); }
        // a failure that belongs to no field ("this name is taken") stands at the top of the form that was posted (else the first form of the page), in words (FORM-02), unless the page took it into its own hands (read Form.Problem)
        if (!Get && h.Posted?.ClaimNotice(Id) is { } problem) Notice.Danger(new ProblemText(problem)).Write(ref h);
        var outer = h.FormId;
        h.FormId = Get ? null : Id;
        foreach (var child in children) child.Write(ref h);
        h.FormId = outer;
        if (Autosave) AutoSave.Tail(ref h);
        if (Guard) DiscardQuestion(ref h);
        h.Close(Tag.Form);
        if (swap) h.Close(Tag.BSwap);
    }

    /// <summary>The question "Discard changes?" in the base's own small dialog, which <c>LeaveGuard.js</c> copies out of the form when someone leaves it unsaved.</summary>
    private static void DiscardQuestion(ref Html h)
    {
        h.Open(Tag.Template); h.Set(Attr.Data("discard"), "");
        h.Open(Tag.Dialog); h.Class("sheet"u8); h.Class("size-s"u8); h.Class("blocking"u8); h.Set(Attr.AriaLabelledBy, "discard-title");
        h.Open(Tag.Div); h.Class("sheet-head"u8); h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, "discard-title"); h.T("discard.title"); h.Close(Tag.H2); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8); h.Open(Tag.P); h.T("discard.text"); h.Close(Tag.P); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-foot"u8); h.Open(Tag.Div); h.Class("sheet-foot-end"u8);
        DiscardKey(ref h, ButtonKind.Neutral, "discard.keep", Ic.X, "keep");
        DiscardKey(ref h, ButtonKind.Confirm, "discard.yes", Ic.Trash, "drop");
        h.Close(Tag.Div); h.Close(Tag.Div);
        h.Close(Tag.Dialog);
        h.Close(Tag.Template);
    }

    private static void DiscardKey(ref Html h, ButtonKind kind, string textKey, string icon, string what)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, kind, false, false); h.Set(Attr.Type, "button"); h.Set(Attr.Data("discard-" + what), "");
        ButtonLook.Content(ref h, textKey, icon, false);
        ButtonLook.Inside(ref h, textKey, icon, false);
        h.Close(Tag.Button);
    }

    /// <summary>The hidden field that names the purpose of the step the form posts to, so its button is the step's confirmation (decision 465). For a small form written straight into the writer (a row's button).</summary>
    internal static void WriteConfirms(ref Html h, string purpose)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, StepUpRule.ButtonField); h.Set(Attr.Value, purpose);
    }

    /// <summary>Opens a form and writes its hidden token. For a component that writes its own markup (a button of a row): it closes the form itself.</summary>
    internal static void Begin(ref Html h, string action, string layout, string? id = null, bool get = false, bool dialog = false, bool newTab = false, bool multipart = false, string? autosave = null, bool guard = false, bool own = false, bool native = false)
    {
        h.Open(Tag.Form); if (layout.Length > 0) h.Class(layout);
        if (id is not null) h.Set(Attr.Id, id);
        h.Set(Attr.Method, get ? "get" : "post"); h.Set(Attr.Action, action);
        if (multipart && !get) h.Set(EnctypeAttr, "multipart/form-data");
        if (dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        if (newTab) h.NewTab();
        // the attributes of the form itself, before the first field is written
        if (autosave is not null) AutoSave.Mark(ref h, autosave);
        if (guard) { h.Use("c/LeaveGuard.js"); h.Set(Attr.Data("guard"), h.Posted is { Unsaved: true } ? "changed" : ""); }
        if (own) h.Flag(Attr.Data("own-form"));
        if (native) h.Flag(Attr.Data("native"));
        if (!get && h.FormToken is { } token) Token(ref h, token);
    }

    /// <summary>The form with an address that is made per row (<paramref name="start"/>, the id, <paramref name="end"/>), without building a string.</summary>
    internal static void Begin(ref Html h, string layout, string start, Guid id, string end)
    {
        h.Open(Tag.Form); if (layout.Length > 0) h.Class(layout);
        h.Set(Attr.Method, "post"); h.SetUrl(Attr.Action, start, id, end);
        if (h.FormToken is { } token) Token(ref h, token);
    }

    /// <summary>The form of a row with a short text key instead of an id (<see cref="Html.IsRowKey"/>).</summary>
    internal static void Begin(ref Html h, string layout, string start, string key, string end)
    {
        h.Open(Tag.Form); if (layout.Length > 0) h.Class(layout);
        h.Set(Attr.Method, "post"); h.SetUrl(Attr.Action, start, key, end);
        if (h.FormToken is { } token) Token(ref h, token);
    }

    private static void Token(ref Html h, string token)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, RequestChecks.TokenField); h.Set(Attr.Value, token);
    }
}

/// <summary>
/// The kind of control of a <see cref="FormControl"/>. <c>Code</c> (decision 840) is a multi-line field for code, a config file or a command: a textarea like <c>Multiline</c> in the fixed-width face (<c>mono</c>),
/// 8 rows, with the browser's helpers off (spellcheck, autocapitalize, autocorrect, autocomplete) and no soft wrapping (<c>wrap="off"</c>, the field scrolls sideways). New kinds are appended so the numbers stay.
/// </summary>
public enum ControlKind { Text, Multiline, Password, Number, Date, Search, Month, Time, Code }

/// <summary>
/// A field of a form, named FormControl because the rule test of the error codes reads every call of a method ending in Field as an error code: the label ABOVE its control (FORM-01), the control, a hint line and under it the error in words (FORM-02). The value is what the person entered when the
/// page answers a failed post, else the starting value. The error comes from the same state, so every wrong field of one post shows at once; the first wrong field asks for the focus (<c>autofocus</c>).
/// </summary>
public sealed class FormControl : IComponent
{
    private static readonly Attr PwControls = Attr.Of("aria-controls");
    private readonly string _name, _labelKey, _start;
    private string _id;
    private readonly FormState _state;
    private readonly ControlKind _kind;
    private int _maxLength;
    private int? _rows;
    private bool _labelHidden, _required, _echo = true, _raw, _autofocus, _reveal, _first, _dial;
    private static readonly Attr DataFirst = Attr.Data("first");
    private string? _placeholderKey, _autocomplete, _inputmode, _class, _capitalize, _hintKey, _min, _max, _pattern, _unit;
    private (string Name, string Value)[]? _hintWords, _placeholderWords;
    private IReadOnlyList<string>? _suggestions;

    /// <param name="name">The name of the field in the post.</param>
    /// <param name="labelKey">The text key of the label.</param>
    /// <param name="state">The state of the form (<c>Page.Form</c>).</param>
    /// <param name="maxLength">The longest text the server takes, also given to the browser; 0 for no hint.</param>
    /// <param name="start">The value shown when nothing was entered yet.</param>
    public FormControl(string name, string labelKey, FormState state, ControlKind kind = ControlKind.Text, int maxLength = 0, string start = "")
    {
        _name = name;
        _labelKey = labelKey;
        _state = state;
        _kind = kind;
        _maxLength = maxLength;
        _start = start;
        _id = "f-" + name;
    }

    /// <summary>The id of the input, when two forms of one page have a field of the same name (both would be <c>f-name</c>, and a label would name the wrong input). Also the id the hint and the error refer to.</summary>
    public FormControl Id(string id) { _id = id; return this; }

    /// <summary>
    /// The label is only for screen readers and the field shows it as its placeholder (FORM-01 as the door has always done it); <paramref name="placeholderKey"/> names a longer
    /// text for the placeholder (an example of what to type).
    /// </summary>
    public FormControl LabelHidden(string? placeholderKey = null) { _labelHidden = true; _placeholderKey = placeholderKey ?? _labelKey; return this; }

    /// <summary>What a field wants, said in its placeholder (0.x: "explain in the placeholder, keep the label short"); the label stays above (FORM-01).</summary>
    public FormControl Placeholder(string key) { _placeholderKey = key; _placeholderWords = null; return this; }

    /// <summary>A placeholder with words of the data in it (<c>Default: {value}</c>): each value fills its <c>{name}</c> and is encoded by the writer.</summary>
    public FormControl Placeholder(string key, params (string Name, string Value)[] words) { _placeholderKey = key; _placeholderWords = words; return this; }

    /// <summary>A placeholder that is a value of the data (the default of a setting, <c>caddy:443</c>): written as the text <c>form.placeholder_value</c> (<c>{value}</c>), so it is encoded and needs no key of its own.</summary>
    public FormControl PlaceholderValue(string value) => Placeholder("form.placeholder_value", ("value", value));

    /// <summary>A line under the control that explains it (<c>field-hint</c>).</summary>
    public FormControl Hint(string key) { _hintKey = key; _hintWords = null; return this; }

    /// <summary>A hint with words of the data in it (<c>At most {n} characters</c>): each value fills its <c>{name}</c> and is encoded by the writer.</summary>
    public FormControl Hint(string key, params (string Name, string Value)[] words) { _hintKey = key; _hintWords = words; return this; }

    /// <summary>A hint with numbers in it (<c>At most {n} characters</c>).</summary>
    public FormControl Hint(string key, params (string Name, int Value)[] numbers) { _hintKey = key; _hintWords = FieldFrame.Words(numbers); return this; }

    /// <summary>The smallest and largest value of a number or a date, for the browser.</summary>
    /// <summary>The field the person starts in when this form stands in the floating window (<c>data-first</c>): a multiline text gets the cursor at its very top. Without the window it changes nothing.</summary>
    public FormControl First() { _first = true; return this; }

    /// <summary>A time (<see cref="ControlKind.Time"/>) chosen on the clock face (<see cref="ClockPick"/>): the field is a key that says the time and opens the face; without script the native field.</summary>
    public FormControl Dial() { _dial = true; return this; }

    public FormControl Range(string? min, string? max) { _min = min; _max = max; return this; }

    /// <summary>What the browser may fill in (<c>autocomplete</c>) and which keyboard a phone shows (<c>inputmode</c>).</summary>
    public FormControl Hints(string? autocomplete = null, string? inputmode = null) { _autocomplete = autocomplete; _inputmode = inputmode; return this; }

    /// <summary>A name, a code: no capital letter on its own (or the given mode, <c>characters</c> for a code in capitals), no spell check.</summary>
    public FormControl Raw(string capitalize = "none") { _raw = true; _capitalize = capitalize; return this; }

    /// <summary>An extra class of the input (<c>code</c>: the typed code is big and in the middle).</summary>
    public FormControl InputClass(string name) { _class = name; return this; }

    /// <summary>
    /// The field of a six-digit code (the code of an authenticator app): ONE real input, so a phone's autofill and a paste work, with <c>autocomplete=one-time-code</c>, <c>inputmode=numeric</c>, <c>maxlength=6</c> and
    /// a pattern of six digits. A typed code is big, in the middle and in the mono font (<c>.input.code</c>, no script). Not for a recovery code, which is longer and not numeric.
    /// </summary>
    public FormControl Code()
    {
        _class = "code"; _autocomplete = "one-time-code"; _inputmode = "numeric"; _pattern = "[0-9]{6}"; _maxLength = 6; _raw = true; _capitalize = "none";
        return this;
    }

    /// <summary>
    /// A time of day in 24 hours, written <c>HH:MM</c> (a plain text field, never the browser's time control, which shows AM or PM by the device): the numeric keyboard of a phone, five characters and the pattern <c>[0-2][0-9]:[0-5][0-9]</c>
    /// for the browser; the server checks the value again (the pattern is only a hint, FORM-02).
    /// </summary>
    public FormControl Clock()
    {
        _inputmode = "numeric"; _pattern = "[0-2][0-9]:[0-5][0-9]"; _maxLength = 5; _raw = true; _capitalize = "none"; _autocomplete = "off";
        return this;
    }

    public FormControl Required() { _required = true; return this; }

    /// <summary>
    /// Values the person may pick or ignore, offered by the browser while typing (a <c>datalist</c> with the id <c>&lt;control id&gt;-list</c>, tied by <c>list</c>); only for a text field. The values are written as attribute values, so
    /// they are encoded and never markup (SEC-05); an empty list writes nothing. Two forms with a field of one name give each its own <see cref="Id"/>, so their lists differ.
    /// </summary>
    public FormControl Suggestions(IReadOnlyList<string> values)
    {
        if (_kind != ControlKind.Text) throw new InvalidOperationException($"The field '{_name}' is not a text field: only a text field has suggestions.");
        _suggestions = values;
        return this;
    }

    /// <summary>
    /// A password field with an eye at its end that shows what was typed. The eye is a plain button; the script of the kit turns the field to text and back, so without script there is no eye (the style hides it until the kit's script has
    /// marked it) and the field is the plain password field. Only for a password.
    /// </summary>
    public FormControl Reveal()
    {
        if (_kind != ControlKind.Password) throw new InvalidOperationException($"The field '{_name}' is not a password: only a password has an eye.");
        _reveal = true;
        return this;
    }

    /// <summary>
    /// The amount a form is about: the field stands large, its figures at the end, and <paramref name="unit"/> (a currency sign, already in the page's words) stands beside it. A phone shows the keys for figures. Only for a text field,
    /// because what was typed ("1.234,50") is read by the app in the person's language.
    /// </summary>
    public FormControl Amount(string unit)
    {
        if (_kind != ControlKind.Text) throw new InvalidOperationException($"The field '{_name}' is not a text field: only a text field is an amount.");
        _unit = unit;
        _inputmode ??= "decimal";
        _autocomplete ??= "off";
        return this;
    }

    /// <summary>
    /// A multiline field (<see cref="ControlKind.Multiline"/> or <see cref="ControlKind.Code"/>) that starts <paramref name="rows"/> lines high and still grows with its words; 2 to 16, a number outside is taken as the nearer end
    /// (decision 1131). Without it the field is as high as its words. In a composing window the field takes the room that is left, with or without it.
    /// </summary>
    public FormControl Rows(int rows)
    {
        if (_kind is not (ControlKind.Multiline or ControlKind.Code)) throw new InvalidOperationException($"The field '{_name}' is not a multiline field: only that has rows.");
        _rows = Math.Clamp(rows, 2, 16);
        return this;
    }

    public FormControl Autofocus() { _autofocus = true; return this; }

    /// <summary>The value is never written back into the page, even when the form is shown again (a password, a code: they must be typed anew).</summary>
    public FormControl NoEcho()
    {
        _echo = false;
        return this;
    }

    public void Write(ref Html h)
    {
        var error = _state.Error(_name);
        var value = _echo ? _state.ValueIn(h.FormId, _name, _start) : "";
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Label); if (h.TakeRowLabel(_labelKey) || _labelHidden) h.Class("sr-only"u8); h.Set(Attr.For, _id); h.T(_labelKey); h.Close(Tag.Label);
        var focus = _autofocus || (error is not null && _state.ClaimFocus());
        if (_kind is ControlKind.Multiline or ControlKind.Code)
        {
            var code = _kind == ControlKind.Code;
            h.Open(Tag.Textarea); h.Class("textarea"u8); if (code) h.Class("mono"u8); if (_rows is not null) h.Class("as-rows"u8); h.Set(Attr.Id, _id); h.Set(Attr.NameOf, _name);
            h.Set(Attr.Rows, _rows?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? (code ? "8" : "4"));
            if (code)
            {
                // the helpers of the browser change code (quotes, capitals, words): off; one line stays one line (wrap off)
                if (!_raw) { h.Set(Attr.Autocapitalize, "off"); h.Set(Attr.Spellcheck, "false"); }
                h.Set(Attr.Autocorrect, "off"); h.Set(Attr.Wrap, "off");
                if (_autocomplete is null) h.Set(Attr.Autocomplete, "off");
            }
            Common(ref h, error, focus);
            h.Text("\n"); // a browser drops the first line break of a textarea, so one is written that it may drop
            h.Text(value);
            h.Close(Tag.Textarea);
        }
        else
        {
            if (_kind == ControlKind.Search) { h.Open(Tag.Div); h.Class("search"u8); Icon.Write(ref h, Ic.Search); }
            if (_reveal) { h.Use("kit.js"); h.Open(Tag.Div); h.Class("input-group"u8); h.Class("pw"u8); }
            if (_unit is not null) { h.Open(Tag.Div); h.Class("amount-field"u8); }
            if (_dial && _kind == ControlKind.Time) ClockPick.Begin(ref h, value, _placeholderKey ?? "clock.empty", false);
            if (_kind == ControlKind.Date) { DatePickerOpen(ref h); DateRange.WriteField(ref h, value, null, _placeholderKey ?? "datepicker.empty", _id, _hintKey, error); }
            h.Open(Tag.Input); h.Class("input"u8); if (_class is not null) h.Class(_class);
            h.Set(Attr.Id, _id); h.Set(Attr.NameOf, _name);
            h.Set(Attr.Type, _kind switch { ControlKind.Password => "password", ControlKind.Number => "number", ControlKind.Date => "date", ControlKind.Month => "month", ControlKind.Time => "time", ControlKind.Search => "search", _ => "text" });
            h.Set(Attr.Value, value);
            if (_min is not null) h.Set(Attr.Min, _min);
            if (_max is not null) h.Set(Attr.Max, _max);
            if (_suggestions is { Count: > 0 }) h.Set(Attr.List, _id + "-list");
            Common(ref h, error, focus);
            h.Close(Tag.Input);
            if (_suggestions is { Count: > 0 })
            {
                h.Open(Tag.Datalist); h.Set(Attr.Id, _id + "-list");
                foreach (var v in _suggestions) { h.Open(Tag.Option); h.Set(Attr.Value, v); h.Close(Tag.Option); }
                h.Close(Tag.Datalist);
            }
            if (_kind == ControlKind.Date) h.Close(Tag.BDate);
            if (_dial && _kind == ControlKind.Time) h.Close(Tag.BClockPick);
            if (_unit is not null) { h.Open(Tag.Span); h.Class("amount-unit"u8); h.Text(_unit); h.Close(Tag.Span); h.Close(Tag.Div); }
            if (_kind == ControlKind.Search) h.Close(Tag.Div);
            if (_reveal)
            {
                h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("field-h"u8); h.Class("icon-only"u8); h.Class("pw-eye"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaPressed, "false"); h.Set(PwControls, _id); h.AttrT(Attr.AriaLabel, "form.password.show"); h.AttrT(Attr.Title, "form.password.show");
                Icon.Write(ref h, Ic.Eye, "pw-on"); Icon.Write(ref h, "eye-off", "pw-off");
                h.Close(Tag.Button);
                h.Close(Tag.Div);
            }
        }
        FieldFrame.End(ref h, _id, _hintKey, error, _hintWords);
    }

    /// <summary>The date picker of the base (<c>b-date</c>, <c>DatePicker.js</c>): with script a text to type a day into, in the page's language, with a calendar, that keeps the ISO value in this input; without script the native field works.</summary>
    private void DatePickerOpen(ref Html h) => DateRange.OpenPicker(ref h, _placeholderKey ?? "datepicker.empty", false);

    private void Common(ref Html h, string? error, bool focus)
    {
        if (_placeholderKey is not null) { if (_placeholderWords is { } words) h.AttrT(Attr.Placeholder, _placeholderKey, words); else h.AttrT(Attr.Placeholder, _placeholderKey); }
        if (_autocomplete is not null) h.Set(Attr.Autocomplete, _autocomplete);
        if (_inputmode is not null) h.Set(Attr.Inputmode, _inputmode);
        if (_pattern is not null) h.Set(Attr.Pattern, _pattern);
        if (_raw) { h.Set(Attr.Autocapitalize, _capitalize!); h.Set(Attr.Spellcheck, "false"); }
        if (_required) h.Flag(Attr.Required);
        if (focus) h.Flag(Attr.Autofocus);
        if (_first) h.Flag(DataFirst);
        if (_maxLength > 0) h.Set(Attr.Maxlength, _maxLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        FieldFrame.Described(ref h, _id, _hintKey, error);
    }
}

/// <summary>What every control of a form shares: the box with the class <c>invalid</c>, the hint line and the error in words with its mark (FORM-02).</summary>
internal static class FieldFrame
{
    public static void Begin(ref Html h, string? error)
    {
        h.Open(Tag.Div); h.Class("field"u8); if (error is not null) h.Class("invalid"u8);
    }

    /// <summary>The attributes that tie a control to its hint and its error, for a screen reader.</summary>
    public static void Described(ref Html h, string id, string? hintKey, string? error)
    {
        if (error is not null) h.Set(Attr.AriaInvalid, "true");
        if (error is not null && hintKey is not null) h.Set(Attr.AriaDescribedBy, id + "-hint " + id + "-error");
        else if (error is not null) h.Set(Attr.AriaDescribedBy, id + "-error");
        else if (hintKey is not null) h.Set(Attr.AriaDescribedBy, id + "-hint");
    }

    /// <summary>Numbers as the words of a hint (made once, when the page builds its frame).</summary>
    public static (string Name, string Value)[] Words((string Name, int Value)[] numbers)
    {
        var words = new (string Name, string Value)[numbers.Length];
        for (var i = 0; i < words.Length; i++) words[i] = (numbers[i].Name, numbers[i].Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return words;
    }

    /// <summary>The words of an error a service names by a code: its own, or those of "not valid" for a code without words, so that a new code never breaks the page.</summary>
    internal static string ErrorKey(in Html h, string error) => h.Texts.Has("form.error." + error) ? "form.error." + error : "form.error.invalid";

    public static void End(ref Html h, string id, string? hintKey, string? error, (string Name, string Value)[]? words = null)
    {
        if (hintKey is not null)
        {
            h.Open(Tag.P); h.Class("field-hint"u8); h.Set(Attr.Id, id + "-hint");
            if (words is { Length: > 0 }) h.T(hintKey, words); else h.T(hintKey);
            h.Close(Tag.P);
        }
        if (error is not null)
        {
            var key = ErrorKey(in h, error);
            h.Open(Tag.P); h.Class("field-error"u8); h.Set(Attr.Id, id + "-error"); Icon.WriteSmall(ref h, Ic.Alert);
            h.Open(Tag.Span); h.T(key); h.Close(Tag.Span);
            h.Close(Tag.P);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// An option of a choice: the value that is posted and the key of its text. <paramref name="Text"/> is for a choice whose words are not a text of the base but of the app or of the data (the name of a role, written in the
/// language of the page by the caller): it is written, encoded, in place of the key. <paramref name="Sub"/>, <paramref name="Badge"/> and <paramref name="Group"/> are words of the data (written encoded) that only a
/// <see cref="FormSelect"/> with <c>Dropdown</c> or <c>Search</c> shows: a second line under the label, a quiet tag at the right, and the header of the group the option stands in (options with the same group
/// next to each other form one group).
/// </summary>
public readonly record struct Choice(string Value, string TextKey, string? IconName = null, string? Text = null, string? Sub = null, string? Badge = null, string? Group = null);

/// <summary>
/// A choice in the look of <c>.select</c> (FORM-01: label above, hint, error in words). It is a native <c>select</c>, so the browser's own list opens and it works without script. With
/// <see cref="Dropdown"/>, with <see cref="Search"/>, or by itself from eight real choices on, a <c>&lt;b-dropdown&gt;</c> wraps the select and, with script, the base's own list takes the browser's place: a sheet on a phone, hanging at
/// the button on a wide screen, with a search field that filters as you type (the 0.x <c>dropdown()</c>). The select stays the value of the form either way, and holds the same room. The chosen
/// value is what was entered, else <paramref name="start"/>.
/// </summary>
public sealed class FormSelect(string name, string labelKey, FormState state, Choice[] choices, string start = "") : IComponent
{
    private static readonly Attr DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataSearch = Attr.Data("search"), DataIcon = Attr.Data("icon"), DataSearchLabel = Attr.Data("search-label"), DataNothing = Attr.Data("nothing"), DataSub = Attr.Data("sub"), DataBadge = Attr.Data("badge"), DataAny = Attr.Data("any"), DataChosen = Attr.Data("chosen"), DataPrefix = Attr.Data("prefix"), DataLabel = Attr.Data("label"), DataFit = Attr.Data("fit"), DataNeutral = Attr.Data("neutral"), DataN = Attr.Data("n");

    private string? _hintKey;
    private (string Name, string Value)[]? _hintWords;
    public FormSelect Hint(string key) { _hintKey = key; _hintWords = null; return this; }

    /// <summary>A hint with words of the data in it (<c>{name}</c> in the text, encoded by the writer).</summary>
    public FormSelect Hint(string key, params (string Name, string Value)[] words) { _hintKey = key; _hintWords = words; return this; }

    /// <summary>A hint with numbers in it.</summary>
    public FormSelect Hint(string key, params (string Name, int Value)[] numbers) { _hintKey = key; _hintWords = FieldFrame.Words(numbers); return this; }

    /// <summary>The base's own list instead of the browser's (with script). Good for a choice the browser's list shows badly; without script nothing changes.</summary>
    public bool Dropdown { get; init; }

    /// <summary>
    /// A search field in the list. Null, the default: the field is there from 8 real choices on (<see cref="FilterBar.SearchFrom"/>; a choice with an empty value, "none" or "any", is not counted), so no page can forget it.
    /// True: always. False: never, a deliberate opt-out. A search implies <see cref="Dropdown"/>; without script the browser's own select stays (decision 1062).
    /// </summary>
    public bool? Search { get; init; }

    private bool Searches => Search ?? choices.Count(static c => c.Value.Length > 0) >= FilterBar.SearchFrom;

    /// <summary>
    /// Several choices from the list (a <c>select multiple</c>; with <see cref="Dropdown"/> the base's list shows a check box per entry and stays open, the field says "any", the chosen names or "n chosen"). The ticked values are
    /// <see cref="Chosen"/>; the post carries one value per tick under the same name (<see cref="CheckList"/> reads them as well). Without script the browser's own list box works.
    /// </summary>
    public bool Multiple { get; init; }

    /// <summary>For <see cref="Multiple"/>: the values that are chosen (the page reads them from its own address).</summary>
    public IReadOnlyCollection<string>? Chosen { get; init; }

    /// <summary>The id of the select, when one page writes two controls of the same name (the same filter in a bar and in a sheet); default <c>f-name</c>.</summary>
    public string? Id { get; init; }

    /// <summary>The label stands inside the field ("State: All") instead of above it: with script the dropdown writes the label before its value and the label element is only for a screen reader; without script the label stays above.</summary>
    public bool LabelInside { get; init; }

    /// <summary>The label is for a screen reader only: the field stands beside the thing it is about and in one line with it.</summary>
    public bool HideLabel { get; init; }

    /// <summary>A label that is plain text (a name the app gives or another app told, not a text of a catalogue): written escaped instead of looking up <c>labelKey</c>, like <see cref="FormCheck.PlainLabel"/>. Never markup (SEC-05).</summary>
    public string? PlainLabel { get; init; }

    /// <summary>A field of a filter bar (<see cref="FilterBar"/>): the field says its symbol and which names are chosen, as many as fit, or its own name.</summary>
    internal FieldWords? Words { get; init; }

    // several choices: what is chosen stands at the top of the list (also without script), the rest keeps its order; a list in groups keeps its order
    private Choice[] Shown => Multiple && Chosen is { Count: > 0 } && !choices.Any(static c => c.Group is not null) ? [.. choices.Where(c => Chosen.Contains(c.Value)), .. choices.Where(c => !Chosen.Contains(c.Value))] : choices;

    /// <summary>
    /// The text of the several-choices field, the same rule as Dropdown.js (<c>chosenText</c>): the names joined while they are short, else "first +n", else "n chosen". A rule of length and not of measuring, so the server writes it and
    /// the script changes nothing when the page has loaded.
    /// </summary>
    internal static string ChosenText(IReadOnlyList<string> names, string any, string chosen)
    {
        if (names.Count == 0) return any;
        var joined = string.Join(", ", names);
        if (names.Count == 1 || joined.Length <= NamesFit) return joined;
        var first = names[0] + " +" + (names.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return first.Length <= NamesFit ? first : chosen.Replace("{n}", names.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private const int NamesFit = 18;

    // the button in the look of a field, written finished (Dropdown.js only wires it); without script the stylesheet shows the select instead
    private void WriteButton(ref Html h, string id, string chosen, string? error)
    {
        var shown = Shown;
        Choice? selected = null;
        List<string> names = [];
        foreach (var c in shown)
        {
            if (Multiple) { if (Chosen is not null && Chosen.Contains(c.Value)) names.Add(c.Text ?? h.Plain(c.TextKey)); }
            else if (c.Value == chosen) selected = c;
        }
        if (!Multiple && selected is null && shown.Length > 0) selected = shown[0];      // what the browser would pick
        var none = Multiple ? names.Count == 0 : selected is null;
        var text = Multiple ? ChosenText(names, h.Plain("dropdown.any"), h.Plain("dropdown.chosen")) : selected is { } one ? one.Text ?? h.Plain(one.TextKey) : "";
        var sub = Multiple ? null : selected?.Sub;
        h.Open(Tag.Button); h.Class("dd-button"u8); h.Set(Attr.Type, "button");     // the combobox attributes come with the script that makes it one (Dropdown.js): nothing seen, and the page stays small
        if (names.Count > 1) h.Set(Attr.Title, string.Join(", ", names));
        FieldFrame.Described(ref h, id, _hintKey, error);
        h.Open(Tag.Span); h.Class("dd-value"u8); if (sub is not null) h.Class("two"u8); if (none) h.Class("none"u8);
        if (LabelInside)
        {
            h.Open(Tag.Span); h.Class("dd-prefix"u8); h.Text((PlainLabel ?? h.Plain(labelKey)) + ": "); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("dd-v"u8); h.Text(text); h.Close(Tag.Span);
        }
        else h.Text(text);
        if (sub is not null) { h.Open(Tag.Span); h.Class("dd-sub"u8); h.Text(sub); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Button);
    }

    // the button of a filter bar's field, the same as Dropdown.js (#paintWords): the symbol, then the names that fit, or the field's name while nothing is chosen; the title and what a screen reader hears always name the field
    private void WriteWords(ref Html h, FieldWords words, string id, string chosen)
    {
        var label = PlainLabel ?? h.Plain(labelKey);
        List<string> names = [];
        foreach (var c in choices)
            if (Multiple ? Chosen is not null && Chosen.Contains(c.Value) : c.Value == chosen && chosen != words.Neutral) names.Add(c.Text ?? h.Plain(c.TextKey));
        var (head, tail) = names.Count > 0 ? FitNames.Fit(names, words.Fit) : (label, "");
        var full = names.Count > 0 ? label + ": " + string.Join(", ", names) : label;
        h.Open(Tag.Button); h.Class("dd-button"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Title, full); h.Set(Attr.AriaLabel, full);
        FieldFrame.Described(ref h, id, _hintKey, null);
        h.Open(Tag.Span); h.Class("fb-sign"u8); Icon.WriteSmall(ref h, words.IconName); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("dd-value"u8); if (names.Count == 0) h.Class("none"u8);
        h.Open(Tag.Span); h.Class("dd-v"u8); h.Text(head); h.Close(Tag.Span);
        if (tail.Length > 0) { h.Open(Tag.Span); h.Class("dd-n"u8); h.Text(tail); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Button);
    }

    public void Write(ref Html h)
    {
        var id = Id ?? "f-" + name;
        var error = state.Error(name);
        var chosen = state.ValueIn(h.FormId, name, start);
        var search = Searches;
        var scripted = Dropdown || search;
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Label); if (LabelInside) h.Class("in-label"u8); if (HideLabel || !LabelInside && PlainLabel is null && h.TakeRowLabel(labelKey)) h.Class("sr-only"u8); h.Set(Attr.For, id); if (PlainLabel is null) h.T(labelKey); else h.Text(PlainLabel); h.Close(Tag.Label);
        if (scripted)
        {
            h.Use("c/Dropdown.js");
            h.Open(Tag.BDropdown); h.Class("dd"u8); h.Set(DataIcons, h.Icons.File);
            if (LabelInside && Words is null) { if (PlainLabel is null) h.AttrT(DataPrefix, labelKey); else h.Set(DataPrefix, PlainLabel); }
            if (Words is { } w)
            {
                if (PlainLabel is null) h.AttrT(DataLabel, labelKey); else h.Set(DataLabel, PlainLabel);
                h.Set(DataFit, w.Fit.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (!Multiple) h.Set(DataNeutral, w.Neutral);
            }
            if (h.Icons.Filled) h.Set(DataPack, "filled");
            if (search) h.Flag(DataSearch);
            h.AttrT(DataSearchLabel, "dropdown.search"); h.AttrT(DataNothing, "dropdown.nothing");
            if (Multiple && Words is null) { h.AttrT(DataAny, "dropdown.any"); h.AttrT(DataChosen, "dropdown.chosen"); }
            if (Words is { } words) WriteWords(ref h, words, id, chosen); else WriteButton(ref h, id, chosen, error);
        }
        h.Open(Tag.Select); h.Class("select"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name);
        if (Multiple) h.Flag(Attr.Multiple);
        if (error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
        FieldFrame.Described(ref h, id, _hintKey, error);
        string? group = null;
        var shown = Shown;
        foreach (var c in shown)
        {
            if (c.Group != group)
            {
                if (group is not null) h.Close(Tag.Optgroup);
                group = c.Group;
                if (group is not null) { h.Open(Tag.Optgroup); h.Set(Attr.Label, group); }
            }
            h.Open(Tag.Option); h.Set(Attr.Value, c.Value); if (Multiple ? Chosen is not null && Chosen.Contains(c.Value) : c.Value == chosen) h.Flag(Attr.Selected);
            if (Words is not null && Multiple) h.Set(DataN, Array.IndexOf(choices, c).ToString(System.Globalization.CultureInfo.InvariantCulture));
            state.WhenAttr(ref h, name, c.Value);
            if (search && c.IconName is not null) h.Set(DataIcon, c.IconName);      // the list draws it; without a search the option is as it always was
            if (c.Sub is not null) h.Set(DataSub, c.Sub);
            if (c.Badge is not null) h.Set(DataBadge, c.Badge);
            if (c.Text is not null) h.Text(c.Text); else h.T(c.TextKey);
            h.Close(Tag.Option);
        }
        if (group is not null) h.Close(Tag.Optgroup);
        h.Close(Tag.Select);
        if (scripted) h.Close(Tag.BDropdown);
        FieldFrame.End(ref h, id, _hintKey, error, _hintWords);
    }
}

/// <summary>
/// A check box with its text (<c>.check</c>): a real box, so it posts <c>1</c> when ticked and nothing when not. After a failed post it shows what was entered.
/// </summary>
public sealed class FormCheck(string name, string labelKey, FormState state, bool start = false) : IComponent
{
    /// <summary>A label that is plain text (a name the app gives, not a text of a catalogue): written escaped instead of looking up <c>labelKey</c>. Never markup (SEC-05).</summary>
    public string? PlainLabel { get; init; }

    /// <summary>The id of the form this box belongs to when it stands outside it (the <c>form</c> attribute), like <see cref="Button.FormId"/>; null: the form around it.</summary>
    public string? FormId { get; init; }

    /// <summary>The box cannot be ticked now: never ticked, <c>disabled</c>, so it posts nothing (decision 1057). Why belongs beside it.</summary>
    public bool Disabled { get; init; }

    public void Write(ref Html h)
    {
        var on = !Disabled && (state.Owns(FormId ?? h.FormId) ? state.ValueIn(FormId ?? h.FormId, name) == "1" : start);
        FieldFrame.Begin(ref h, state.Error(name));
        h.Open(Tag.Label); h.Class("check"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, "1"); if (FormId is not null) h.Set(Attr.FormId, FormId); if (Disabled) h.Flag(Attr.Disabled); if (on) h.Flag(Attr.Checked); state.WhenAttr(ref h, name, "1");
        h.Open(Tag.Span); if (PlainLabel is null) h.T(labelKey); else h.Text(PlainLabel); h.Close(Tag.Span);
        h.Close(Tag.Label);
        FieldFrame.End(ref h, "f-" + name, null, state.Error(name));
    }
}

/// <summary>A switch with its text and an optional hint (<c>switchField()</c> of 0.x): a real check box that posts <c>1</c> when on.</summary>
public sealed class FormSwitch(string name, string labelKey, FormState state, bool start = false, string? hintKey = null) : IComponent
{
    /// <summary>Words of the page for the places of the label (<c>{app}</c> in the text); null: the label has none.</summary>
    public (string Name, string Value)[]? Words { get; init; }

    /// <summary>The label is for a screen reader only: the switch stands beside the thing it is about (a row, a tile), so the eye needs no word, and the label says which one ("Access to Calendar").</summary>
    public bool HideLabel { get; init; }

    public void Write(ref Html h)
    {
        var on = state.Owns(h.FormId) ? state.ValueIn(h.FormId, name) == "1" : start;
        h.Open(Tag.Label); h.Class("switch"u8); h.Class("reverse"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, "1"); if (on) h.Flag(Attr.Checked); state.WhenAttr(ref h, name, "1");
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("switch-text"u8); if (HideLabel) h.Class("sr-only"u8);
        h.Open(Tag.Span); if (Words is { } words) h.T(labelKey, words); else h.T(labelKey); h.Close(Tag.Span);
        if (hintKey is not null) { h.Open(Tag.Span); h.Class("field-hint"u8); h.T(hintKey); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}

/// <summary>
/// A slider for a number in a range (airy look, 1.3): a real <c>input type="range"</c>, so it posts and works with the keyboard without script; its bar is a groove filled up to the knob from the first byte, and with script (<c>kit.js</c>) while the knob moves. The label stands above
/// (FORM-01). The value is what was entered, else <paramref name="start"/>; the browser keeps it inside the range.
/// </summary>
public sealed class FormSlider(string name, string labelKey, FormState state, int min, int max, int start, int step = 1) : IComponent
{
    public void Write(ref Html h)
    {
        var id = "f-" + name;
        var error = state.Error(name);
        var value = state.ValueIn(h.FormId, name, start.ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.Use("kit.js");
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Label); h.Set(Attr.For, id); h.T(labelKey); h.Open(Tag.B); h.Class("rv"u8); h.Text(value); h.Close(Tag.B); h.Close(Tag.Label);
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, max > min && double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var at) && double.IsFinite(at) ? (int)Math.Round((Math.Clamp(at, min, max) - min) * 100 / (max - min)) : 0);
        h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "range"); h.Set(Attr.Value, value);
        h.Set(Attr.Min, min.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.Max, max.ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.Set(Attr.Step, step.ToString(System.Globalization.CultureInfo.InvariantCulture));
        FieldFrame.Described(ref h, id, null, error);
        h.Close(Tag.Input);
        FieldFrame.End(ref h, id, null, error);
    }
}

/// <summary>A choice of a few options side by side (<c>segmented()</c> of 0.x), as radio buttons: the arrow keys and a form work without script.</summary>
public sealed class FormSegmented(string name, string labelKey, FormState state, Choice[] choices, string start = "") : IComponent
{
    /// <summary>
    /// Nothing need be chosen (decision 1044): with an empty start no part is marked, and a second press on the chosen part takes the choice back (<c>b-maybe</c>). The post then carries an empty value, the same as no value: it means "nothing
    /// chosen". Without script a plain radio button "none" stands under the parts. Null (the default): one is always chosen; else the text key of that "none".
    /// </summary>
    public string? NoneKey { get; init; }

    public void Write(ref Html h)
    {
        var chosen = state.ValueIn(h.FormId, name, start);
        h.Open(Tag.Div); h.Class("field"u8);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        if (NoneKey is not null) { h.Use("c/MaybeChoice.css"); h.Use("c/MaybeChoice.js"); h.Open(Tag.BMaybe); }
        h.Open(Tag.Div); h.Class("mini"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Span); h.Class("thumb"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        foreach (var c in choices)
        {
            h.Open(Tag.Label);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, c.Value); if (c.Value == chosen) h.Flag(Attr.Checked); state.WhenAttr(ref h, name, c.Value);
            h.Open(Tag.Span);
            if (c.IconName is not null) Icon.WriteSmall(ref h, c.IconName);
            if (c.Text is not null) h.Text(c.Text); else h.T(c.TextKey);      // words of the data (a name the app gives) or a text key
            h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        if (NoneKey is not null)
        {
            h.Open(Tag.Label); h.Class("maybe-none"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, ""); if (!Array.Exists(choices, c => c.Value == chosen)) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.T(NoneKey); h.Close(Tag.Span);
            h.Close(Tag.Label);
            h.Close(Tag.BMaybe);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The sizes of a button: normal (40), small (<c>sm</c>), large (<c>lg</c>, 46: dock, pill, door), compact (<c>cmp</c>, 32: a status line), as high as a field (<c>field-h</c>) or as the bar it stands in (<c>bar-h</c>). The table's row has its own (<c>tbl</c>, written by the table).</summary>
public enum ButtonSize { Normal, Small, Large, Compact, FieldHigh, BarHigh }

public enum ButtonKind { Tonal, Primary, Quiet, Danger, QuietDanger, Outline, Neutral, Confirm }

/// <summary>The classes 0.x gives a button of each kind (<c>btn</c>, <c>btn go</c>, <c>btn ghost</c>, ...).</summary>
internal static class ButtonLook
{
    public static void Classes(ref Html h, ButtonKind kind, bool iconOnly, bool wide)
    {
        h.Class("btn"u8);
        switch (kind)
        {
            case ButtonKind.Primary: h.Class("go"u8); break;
            case ButtonKind.Quiet: h.Class("ghost"u8); break;
            case ButtonKind.Danger: h.Class("dgo"u8); break;
            case ButtonKind.Confirm: h.Class("dgo"u8); h.Class("solid"u8); break;          // solid red: the question of a confirmation dialog is the whole page
            case ButtonKind.QuietDanger: h.Class("ghost"u8); h.Class("dgo"u8); break;
            case ButtonKind.Outline: h.Class("outline"u8); break;
            case ButtonKind.Neutral: h.Class("neutral"u8); break;
        }
        if (iconOnly) h.Class("icon-only"u8);
        if (wide) { h.Class("wide"u8); h.Class("lg"u8); }                          // the full row is the large size (the door, a flow's end)
    }

    public static void SizeClass(ref Html h, ButtonSize size)
    {
        switch (size)
        {
            case ButtonSize.Small: h.Class("sm"u8); break;
            case ButtonSize.Large: h.Class("lg"u8); break;
            case ButtonSize.Compact: h.Class("cmp"u8); break;
            case ButtonSize.FieldHigh: h.Class("field-h"u8); break;
            case ButtonSize.BarHigh: h.Class("bar-h"u8); break;
        }
    }

    /// <summary>A button inside a menu is a line of the menu (<c>menu-item</c>, danger in red), not a button.</summary>
    public static void MenuClasses(ref Html h, ButtonKind kind)
    {
        h.Class("menu-item"u8);
        if (kind is ButtonKind.Danger or ButtonKind.QuietDanger or ButtonKind.Confirm) h.Class("danger"u8);
    }

    public static void MenuInside(ref Html h, string labelKey, string? icon, (string Name, string Value)[]? words)
    {
        if (icon is not null) Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("grow"u8); if (words is null) h.T(labelKey); else h.T(labelKey, words); h.Close(Tag.Span);
    }

    /// <summary>The content of a button: its icon and its label; an icon-only button has the label for a screen reader as <c>aria-label</c> and <c>title</c> instead.</summary>
    public static void Content(ref Html h, string labelKey, string? icon, bool iconOnly, (string Name, string Value)[]? words = null)
    {
        if (!iconOnly) return;
        if (words is null) { h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey); }
        else { h.AttrT(Attr.AriaLabel, labelKey, words); h.AttrT(Attr.Title, labelKey, words); }
    }

    /// <summary>Whether the button draws its icon above 18 px (and so takes the 24 px drawing, decision 925): a key of the top bar or the dock, and an icon-only button of normal size or larger.</summary>
    public static bool Large(bool iconOnly, ButtonSize size, string? extra) =>
        extra?.Contains("top-act", StringComparison.Ordinal) == true || iconOnly && size is not (ButtonSize.Small or ButtonSize.Compact) && extra?.EndsWith(" sm", StringComparison.Ordinal) != true;

    public static void Inside(ref Html h, string labelKey, string? icon, bool iconOnly, (string Name, string Value)[]? words = null, bool slot = false, bool large = false)
    {
        if (icon is not null) { if (large) Icon.Write(ref h, icon); else Icon.WriteSmall(ref h, icon); }
        if (iconOnly) return;
        if (slot) { h.Open(Tag.Span); h.Class("act-label"u8); }
        if (words is null) h.T(labelKey); else h.T(labelKey, words);
        if (slot) h.Close(Tag.Span);
    }
}

/// <summary>
/// A button that sends its form. The label is a text key; <paramref name="primary"/> is the accent look (or give a <see cref="ButtonKind"/>). With an icon, both stay (on a phone too);
/// icon only keeps the label for a screen reader. A button outside its form (the foot of a dialog) names it with <see cref="FormId"/>.
/// </summary>
public sealed class Button(string labelKey, ButtonKind kind) : IComponent
{
    // the old call: Use Button.Primary(key) or Button.Tonal(key) (UI layer step 5). Not [Obsolete] yet, since the apps treat warnings as errors; it gets the attribute once they have moved
    public Button(string labelKey, bool primary = true) : this(labelKey, primary ? ButtonKind.Primary : ButtonKind.Tonal) { }

    /// <summary>Made with a name: the accent look (the main action of a form).</summary>
    public static Button Primary(string labelKey, string? icon = null) => new(labelKey, ButtonKind.Primary) { IconName = icon };
    public static Button Tonal(string labelKey, string? icon = null) => new(labelKey, ButtonKind.Tonal) { IconName = icon };
    public static Button Quiet(string labelKey, string? icon = null) => new(labelKey, ButtonKind.Quiet) { IconName = icon };
    public static Button Danger(string labelKey, string? icon = null) => new(labelKey, ButtonKind.Danger) { IconName = icon };
    public static Button QuietDanger(string labelKey, string? icon = null) => new(labelKey, ButtonKind.QuietDanger) { IconName = icon };
    public static Button Outline(string labelKey, string? icon = null) => new(labelKey, ButtonKind.Outline) { IconName = icon };
    public static Button Neutral(string labelKey, string? icon = null) => new(labelKey, ButtonKind.Neutral) { IconName = icon };

    /// <summary>The full-width button of the door (<c>wide</c>).</summary>
    public bool Wide { get; init; }

    /// <summary>The size of the button (the normal one unless a place needs another: the full row <see cref="Wide"/> is large).</summary>
    public ButtonSize Size { get; init; }
    public string? IconName { get; init; }
    public bool IconOnly { get; init; }
    public string? FormId { get; init; }

    /// <summary>
    /// The button sends its form to this address instead of the form's own (<c>formaction</c>): the secondary step of a form or a dialog ("Save and add another", "Save as draft"). It must be a path of this server (a
    /// token of the form must never travel to another one); anything else throws. The form's session token (SEC-04) is the form's and travels as always.
    /// </summary>
    public string? FormAction { get; init; }

    /// <summary>Words of the data that fill places of the label (<c>Sign in with {name}</c>); each is encoded.</summary>
    public (string Name, string Value)[]? Words { get; init; }

    /// <summary>The button posts this name and value with its form (which of several buttons was pressed).</summary>
    public string? Name { get; init; }
    public string? Value { get; init; }

    /// <summary>The button sends the form without the browser's check of the required fields (<c>formnovalidate</c>): a button that only asks the server to show the form again with another choice (the first start's choice of the way without script), not one that saves it.</summary>
    public bool NoValidate { get; init; }

    /// <summary>The button cannot be pressed now (<c>disabled</c>): a move up on the first row. It fades like every disabled control.</summary>
    public bool Disabled { get; init; }

    /// <summary>A rare action: a page's action bar keeps it behind the ⋮ from the start, as a normal menu line; elsewhere it changes nothing.</summary>
    public bool InMenu { get; init; }

    internal ButtonKind Kind => kind;
    internal string LabelKey => labelKey;

    public void Write(ref Html h) => WriteSlot(ref h, IconOnly, null);

    /// <summary>The button as the top bar and the selection bar write it (<see cref="PageActions"/>): <paramref name="extra"/> is a class; with <paramref name="slot"/> the label stays in a span the stylesheet shows on a computer and hides on a phone (the label is still the button's name for a screen reader).</summary>
    internal void WriteSlot(ref Html h, bool iconOnly, string? extra, bool slot = false, bool menu = false, ButtonKind? as_ = null, bool tip = false)
    {
        h.Open(Tag.Button);
        if (menu) { ButtonLook.MenuClasses(ref h, kind); if (extra is not null) h.Class(extra); } else { ButtonLook.Classes(ref h, as_ ?? kind, iconOnly, Wide); if (!Wide) ButtonLook.SizeClass(ref h, Size); if (extra is not null) h.Class(extra); }
        h.Set(Attr.Type, "submit");
        if (FormId is not null) h.Set(Attr.FormId, FormId);
        if (FormAction is not null)
        {
            if (!RequestChecks.IsLocalPath(FormAction)) throw new ArgumentException("The address a button posts to is a path of this server.", nameof(FormAction));
            h.Set(Attr.FormAction, FormAction);
        }
        if (Name is not null) { h.Set(Attr.NameOf, Name); h.Set(Attr.Value, Value ?? ""); }
        if (NoValidate) h.Flag(Attr.FormNoValidate);
        if (Disabled) h.Flag(Attr.Disabled);
        if (menu) { ButtonLook.MenuInside(ref h, labelKey, IconName, Words); h.Close(Tag.Button); return; }
        ButtonLook.Content(ref h, labelKey, IconName, iconOnly, Words);
        if (tip && !iconOnly) h.AttrT(Attr.Title, labelKey);
        ButtonLook.Inside(ref h, labelKey, IconName, iconOnly, Words, slot, ButtonLook.Large(iconOnly, Size, extra));
        h.Close(Tag.Button);
    }
}

/// <summary>
/// The short line a page shows once after an action ("Saved", "{changed} changed", "Done. Undo"). It is a text KEY (with whole numbers and one link of the own server, <see cref="HintCookie"/>) the previous request left in a short-lived cookie; a key that is not a
/// known text writes nothing. The page pipeline places it, a page does not.
/// </summary>
public sealed class Hint : IComponent
{
    private readonly string? _key;
    private readonly (string Name, int Value)[] _values = [];
    private readonly HintAction? _action;
    private readonly string? _name;
    private readonly bool _problem;

    public Hint(string? key) => _key = key;

    /// <summary>A hint with whole numbers in its text (<c>{changed}</c>, <c>{kept}</c>) and, perhaps, one link of the own server ("Undo"); see <see cref="HintCookie"/>.</summary>
    private Hint(HintData data) { _key = data.Key; _values = data.Values; _action = data.Action; _name = data.Name; _problem = data.Problem; }

    /// <summary>The hint the cookie carried (checked by <see cref="HintCookie.Decode"/>); none for null.</summary>
    public static Hint Of(HintData? data) => data is null ? new Hint((string?)null) : new Hint(data);

    // the cookie is the browser's: a text whose places the values do not fill is not written (a tampered cookie must not fail the page); {name} is filled only by a name the page asked for (decision 571)
    private bool Fills(in Html h, string key, bool name)
    {
        var rest = h.Texts.Get(key).AsSpan();
        while (!rest.IsEmpty)
        {
            var open = rest.IndexOf((byte)'{');
            var close = open < 0 ? -1 : rest[open..].IndexOf((byte)'}');
            if (open < 0 || close < 0) return true;
            var place = System.Text.Encoding.ASCII.GetString(rest.Slice(open + 1, close - 1));
            if (!(name && place == HintNames.Place) && !_values.Any(v => v.Name == place)) return false;
            rest = rest[(open + close + 1)..];
        }
        return true;
    }

    // the numbers and the name for one text: the name is written as text, so it is escaped (SEC-05)
    private static (string Name, string Value)[] WordsOf((string Name, int Value)[] values, string name) =>
        [(HintNames.Place, name), .. values.Select(v => (v.Name, v.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))];

    public void Write(ref Html h)
    {
        if (_key is null || !h.Texts.Has(_key)) return;
        // a text with {name} shows the name when the page got one; else the text "<key>.plain" (decision 571), and none of them means nothing is written
        var key = _key;
        var named = _name is not null && Fills(h, key, true);
        if (!named && !Fills(h, key, false))
        {
            key = _key + HintNames.PlainSuffix;
            if (!h.Texts.Has(key) || !Fills(h, key, false)) return;
        }
        var action = _action is { } a && h.Texts.Has(a.LabelKey) && RequestChecks.IsLocalPath(a.Href) ? a : (HintAction?)null;
        // the region of the 0.x toasts (fixed above the menu); without script nothing removes the line, so the stylesheet fades it out after a few seconds (pages.css; later when it has a link)
        h.Use("c/Toast.css");
        h.Open(Tag.Div); h.Class("toasts"u8); h.Set(Attr.Role, "region"); h.Set(Attr.AriaLive, "polite"); h.AttrT(Attr.AriaLabel, "toast.region");
        h.Open(Tag.Div); h.Class("toast"u8); if (_problem) h.Class("danger"u8); else h.Class("ok"u8); h.Class("hint"u8); if (action is not null) h.Class("has-action"u8); h.Set(Attr.Role, _problem ? "alert" : "status");
        Toast.Sign(ref h, _problem ? Ic.Alert : Ic.Check, !_problem);
        h.Open(Tag.Span); h.Class("toast-text"u8);
        if (named) h.T(key, WordsOf(_values, _name!));
        else if (_values.Length > 0) h.T(key, _values);
        else h.T(key);
        h.Close(Tag.Span);
        if (action is { } link) Toast.WriteAction(ref h, link);
        if (_problem) Toast.CloseKey(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
