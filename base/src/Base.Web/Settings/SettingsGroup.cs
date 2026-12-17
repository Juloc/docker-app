using System.Globalization;
using System.Text.Json;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Settings;

/// <summary>What kind of control a setting has in a <see cref="SettingsGroup"/>: a whole number in a range, an on-off switch, a short text, one of a few words, or a list (one value to a line, the setting is a JSON array of texts).</summary>
public enum SettingKind { Number, Switch, Text, Choice, List }

/// <summary>
/// One setting of a group, as the page shows it. The key is the key of a <see cref="SettingRule"/> the app declared (and its rule is what really decides what is stored: this only says how the field looks, OPS-03). <see cref="Default"/> is what the field
/// shows while nothing is stored (a number as text, <c>true</c> or <c>false</c> for a switch, a text, the value of a choice); saving an empty number or text takes the setting back to its default.
/// </summary>
public sealed record SettingField(string Key, SettingKind Kind, string LabelKey)
{
    public string? HintKey { get; init; }

    /// <summary>What the empty field shows, a text key (<c>Example: caddy:443</c>); of a number, text or list field.</summary>
    public string? PlaceholderKey { get; init; }

    /// <summary>A placeholder that is data, not a text: usually the default itself (<c>caddy:443</c>), shown in the empty field (encoded; <see cref="PlaceholderKey"/> wins when both are set).</summary>
    public string? PlaceholderValue { get; init; }
    public string Default { get; init; } = "";

    /// <summary>The range of a number (the browser's hint; the rule of the setting is the check).</summary>
    public int Min { get; init; }
    public int Max { get; init; } = int.MaxValue;

    /// <summary>The longest text.</summary>
    public int MaxLength { get; init; } = 200;

    public Choice[] Choices { get; init; } = [];

    /// <summary>The most lines of a list.</summary>
    public int MaxItems { get; init; } = 50;

    /// <summary>A list: several values of ONE setting, one to a line (a <c>TextList</c> rule). Empty takes the setting back to its default. With the rules given to <see cref="SettingsGroup.Read(FormData, IReadOnlyList{SettingField}, SettingRules, SettingScope)"/> the setting's own rule checks the lines.</summary>
    public static SettingField List(string key, string labelKey, int maxItems = 50, int maxLength = 200, string? hintKey = null) =>
        new(key, SettingKind.List, labelKey) { MaxItems = maxItems, MaxLength = maxLength, HintKey = hintKey };

    public static SettingField Number(string key, string labelKey, int min, int max, int @default, string? hintKey = null) =>
        new(key, SettingKind.Number, labelKey) { Min = min, Max = max, Default = @default.ToString(CultureInfo.InvariantCulture), HintKey = hintKey };

    public static SettingField Switch(string key, string labelKey, bool @default = false, string? hintKey = null) =>
        new(key, SettingKind.Switch, labelKey) { HintKey = hintKey, Default = @default ? "true" : "false" };

    public static SettingField Text(string key, string labelKey, int maxLength = 200, string @default = "", string? hintKey = null) =>
        new(key, SettingKind.Text, labelKey) { MaxLength = maxLength, Default = @default, HintKey = hintKey };

    public static SettingField OneOf(string key, string labelKey, Choice[] choices, string @default, string? hintKey = null) =>
        new(key, SettingKind.Choice, labelKey) { Choices = choices, Default = @default, HintKey = hintKey };
}

/// <summary>
/// A group of the installation's settings as one card with one form (1.0 step 7d; the 42 settings of a real app are edited in groups): every field is drawn from its <see cref="SettingField"/>, with what is stored now (the JSON of
/// <c>ReadInstallationSettings</c>) or its default, and <see cref="Read"/> turns the posted form back into the changes the service <c>SaveInstallationSettings</c> takes, whose rules decide what is stored. The field names are the setting keys, so an error
/// the service names for a key stands at that key's field. The page owns the address, the permission and the redirect:
/// <code>[Page("/settings/proxy", BasePermissions.Settings)] ... Post: var (input, error) = SettingsGroup.Read(form, Fields); if (error is not null) return PageResult.Again(error); var r = await c.Run(save, input!); ...</code>
/// </summary>
/// <param name="titleKey">The heading of the card (a text key).</param>
/// <param name="fields">The fields, in the order shown.</param>
/// <param name="stored">The stored settings by key as JSON (what the read service gave); a key that is not there shows the default.</param>
/// <param name="state">The state of the form of the page (<c>Page.Form</c>): what was entered and what was wrong.</param>
/// <param name="action">Where the form posts.</param>
public sealed class SettingsGroup(string titleKey, IReadOnlyList<SettingField> fields, IReadOnlyDictionary<string, string> stored, FormState state, string action) : IComponent
{
    /// <summary>The key of a text for the button that saves; "Save" by default.</summary>
    public string SaveKey { get; init; } = "common.save";

    /// <summary>
    /// The id of the card's form, for a page of several cards: it posts <c>_form</c> with it, so the page knows which card was sent, and only that card shows what was entered and its failure; the others keep their own values (see <see cref="Form.Id"/>).
    /// Null: a page of one card, as before.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>False: the group has no Save button of its own (the page's action pill saves it: <c>new Button(key, ButtonKind.Primary) { FormId = group.Id }</c>, so give the group an <see cref="Id"/>). The default is a button in the card.</summary>
    public bool Save { get; init; } = true;

    /// <summary>False: the fields stand in the form without a card or a title (a page that wraps the form itself). The default is a card with the title.</summary>
    public bool Card { get; init; } = true;

    /// <summary>What a field shows when it is drawn: the stored value, else its default (the JSON of a text is decoded; anything unreadable falls back to the default).</summary>
    internal string Shown(SettingField field) => Shown(stored, field);

    internal static string Shown(IReadOnlyDictionary<string, string> stored, SettingField field)
    {
        if (!stored.TryGetValue(field.Key, out var json)) return field.Default;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind switch
            {
                JsonValueKind.String => doc.RootElement.GetString() ?? field.Default,
                JsonValueKind.Number => doc.RootElement.GetRawText(),
                JsonValueKind.Array => string.Join('\n', doc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString())),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => field.Default,
            };
        }
        catch (JsonException) { return field.Default; }
    }

    /// <summary>The control of one field, as every group and <see cref="SettingsForm"/> draws it.</summary>
    internal static IComponent Control(SettingField f, IReadOnlyDictionary<string, string> stored, FormState state)
    {
        var shown = Shown(stored, f);
        return f.Kind switch
        {
            SettingKind.Switch => new FormSwitch(f.Key, f.LabelKey, state, shown == "true", f.HintKey),
            SettingKind.Choice => Hinted(new FormSelect(f.Key, f.LabelKey, state, f.Choices, shown) { Dropdown = f.Choices.Length > 4 }, f.HintKey),
            SettingKind.Number => Hinted(Holding(new FormControl(f.Key, f.LabelKey, state, ControlKind.Number, start: shown).Range(f.Min.ToString(CultureInfo.InvariantCulture), f.Max == int.MaxValue ? null : f.Max.ToString(CultureInfo.InvariantCulture)).Hints(inputmode: "numeric"), f), f.HintKey),
            SettingKind.List => Hinted(Holding(new FormControl(f.Key, f.LabelKey, state, ControlKind.Multiline, 0, shown), f), f.HintKey),
            _ => Hinted(Holding(new FormControl(f.Key, f.LabelKey, state, ControlKind.Text, f.MaxLength, shown), f), f.HintKey),
        };
    }

    public void Write(ref Html h)
    {
        var controls = new List<IComponent>(fields.Count + 1);
        foreach (var f in fields) controls.Add(Control(f, stored, state));
        if (Save) controls.Add(new El(Tag.Div, Button.Primary(SaveKey, Ic.Check)).Class("form-actions"));
        var problem = new ProblemNotice(Id is null || state.WasPosted(Id) ? state.Problem : null);
        var form = new Form(action, controls.ToArray()) { Id = Id };
        if (Card) new Card(titleKey, problem, form).Write(ref h);
        else { problem.Write(ref h); form.Write(ref h); }
    }

    private static FormControl Holding(FormControl control, SettingField f) =>
        f.PlaceholderKey is { } key ? control.Placeholder(key) : f.PlaceholderValue is { Length: > 0 } value ? control.PlaceholderValue(value) : control;

    private static FormControl Hinted(FormControl control, string? hintKey) => hintKey is null ? control : control.Hint(hintKey);

    private static FormSelect Hinted(FormSelect select, string? hintKey) => hintKey is null ? select : select.Hint(hintKey);

    /// <summary>
    /// The posted form as the changes the service takes: a switch is on when it was posted and off when it was not; a number or a text that is empty takes the setting back to its default; a number that is no whole number, or a choice that is not one of
    /// the options, stands at its field. The range of a number and the length of a text are the rule's check (the service answers an error for the key when it refuses). Returns the input, or the error to show again.
    /// </summary>
    public static (SaveSettingsInput? Input, Error? Error) Read(FormData form, IReadOnlyList<SettingField> fields) => Read(form, fields, null, SettingScope.Instance);

    /// <summary>
    /// The same, and with the rules of the app given, every change is also asked of the rule of its key (the one that really decides, OPS-03): so every wrong field of the card is named at once, whatever the reason (a kind that does not fit, a line the rule refuses, a range), and nothing
    /// of the card is saved (FORM-02). A list is split into its lines (blank lines fall away, each line trimmed); more lines than <see cref="SettingField.MaxItems"/> or a longer one than <see cref="SettingField.MaxLength"/> is wrong at the field.
    /// </summary>
    public static (SaveSettingsInput? Input, Error? Error) Read(FormData form, IReadOnlyList<SettingField> fields, SettingRules? rules, SettingScope scope)
    {
        var changes = new List<SettingChange>(fields.Count);
        var wrong = new Dictionary<string, string>();
        foreach (var f in fields)
        {
            var text = f.Kind == SettingKind.List ? form.Get(f.Key) : form.Get(f.Key).Trim();
            var before = changes.Count;
            switch (f.Kind)
            {
                case SettingKind.Switch:
                    changes.Add(SettingChange.Flag(f.Key, text == "1"));
                    break;
                case SettingKind.Number:
                    if (text.Length == 0) changes.Add(SettingChange.Reset(f.Key));
                    else if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) wrong[f.Key] = Validator.NotValid;
                    else if (n < f.Min || n > f.Max) wrong[f.Key] = Validator.OutOfRange;
                    else changes.Add(new SettingChange(f.Key, n.ToString(CultureInfo.InvariantCulture)));
                    break;
                case SettingKind.Choice:
                    if (f.Choices.Any(c => c.Value == text)) changes.Add(SettingChange.Text(f.Key, text));
                    else wrong[f.Key] = Validator.NotValid;
                    break;
                case SettingKind.List:
                    var lines = new List<string>();
                    foreach (var line in text.Split('\n'))
                        if (line.Trim() is { Length: > 0 } item) lines.Add(item);
                    if (lines.Count == 0) changes.Add(SettingChange.Reset(f.Key));
                    else if (lines.Count > f.MaxItems) wrong[f.Key] = Validator.TooLong;
                    else if (lines.Any(l => l.Length > f.MaxLength)) wrong[f.Key] = Validator.TooLong;
                    else changes.Add(SettingChange.List(f.Key, lines));
                    break;
                default:
                    if (text.Length == 0) changes.Add(SettingChange.Reset(f.Key));
                    else if (text.Length > f.MaxLength) wrong[f.Key] = Validator.TooLong;
                    else changes.Add(SettingChange.Text(f.Key, text));
                    break;
            }
            // the rule of the key has the last word: a change that reads well but that the rule refuses stands at its field now, with the others, not one by one after the save
            if (rules is not null && changes.Count > before && changes[^1].Json is { } json && !wrong.ContainsKey(f.Key))
            {
                var rule = rules.Find(scope, f.Key);
                string? ok = null;
                if (rule is not null)
                {
                    try { using var doc = JsonDocument.Parse(json); ok = rule.Normalize(doc.RootElement.Clone()); }
                    catch (JsonException) { }
                }
                if (ok is null) { wrong[f.Key] = Validator.NotValid; changes.RemoveAt(changes.Count - 1); }
            }
        }
        if (wrong.Count > 0) return (null, new Error(ErrorKind.Invalid, "invalid", "Please check the marked fields.", wrong));
        return (new SaveSettingsInput(changes), null);
    }
}

/// <summary>One card of a <see cref="SettingsForm"/>: a title (a text key) and its fields; <see cref="NoteKey"/> is a short line under the card (a hint that belongs to the group, not to a field).
/// The note may hold words of the data (<see cref="NoteWords"/>, as <see cref="Say"/>) and end in one link to a page of this app (<see cref="NoteLinkKey"/> is the text of the link, <see cref="NoteHref"/> its path; a path that is not of this server writes no link).</summary>
public sealed record SettingsSection(string TitleKey, IReadOnlyList<SettingField> Fields)
{
    public string? NoteKey { get; init; }
    public (string Name, string Value)[] NoteWords { get; init; } = [];
    public string? NoteLinkKey { get; init; }
    public string? NoteHref { get; init; }

    internal IComponent Note()
    {
        var text = new Say(NoteKey!, NoteWords);
        if (NoteLinkKey is null || !RequestChecks.IsLocalPath(NoteHref)) return new El(Tag.P, text).Class("field-hint");
        return new El(Tag.P, text, new Text(" "), new El(Tag.A, new T(NoteLinkKey)).Set(Attr.Href, NoteHref!)).Class("field-hint");
    }
}

/// <summary>
/// Several groups of settings under ONE form (UI-26, UI-27): a card for each <see cref="SettingsSection"/>, the field names are the setting keys, so <see cref="SettingsGroup.Read(FormData, IReadOnlyList{SettingField})"/> takes the fields of all sections at once
/// (<c>sections.SelectMany(s => s.Fields)</c>). With <see cref="Save"/> false the page's action pill saves it: <c>new ActionBar { Pill = true, ... new Button("common.save", ButtonKind.Primary) { FormId = SettingsForm.DefaultId } }</c>; without script the pill is still a button of the page.
/// </summary>
/// <param name="sections">The cards, in the order shown.</param>
/// <param name="stored">The stored settings by key as JSON (the read service's answer).</param>
/// <param name="state">The state of the form of the page.</param>
/// <param name="action">Where the form posts.</param>
public sealed class SettingsForm(IReadOnlyList<SettingsSection> sections, IReadOnlyDictionary<string, string> stored, FormState state, string action) : IComponent
{
    public const string DefaultId = "settings-form";

    /// <summary>The id of the form, which the pill's button names with <c>FormId</c>.</summary>
    public string Id { get; init; } = DefaultId;

    /// <summary>False (the default): no button in the form, the page's action pill saves. True: one Save button at the end of the form.</summary>
    public bool Save { get; init; }

    /// <summary>The key of the text of the button that saves (when <see cref="Save"/>).</summary>
    public string SaveKey { get; init; } = "common.save";

    public void Write(ref Html h)
    {
        var parts = new List<IComponent>(sections.Count * 2 + 2) { new ProblemNotice(state.Problem) };
        foreach (var section in sections)
        {
            var controls = new List<IComponent>(section.Fields.Count);
            foreach (var f in section.Fields) controls.Add(SettingsGroup.Control(f, stored, state));
            parts.Add(new Card(section.TitleKey, new El(Tag.Div, controls.ToArray()).Class("stack")));
            if (section.NoteKey is not null) parts.Add(section.Note());
        }
        if (Save) parts.Add(new El(Tag.Div, Button.Primary(SaveKey, Ic.Check)).Class("form-actions"));
        new Form(action, parts.ToArray()) { Id = Id }.Write(ref h);
    }
}
