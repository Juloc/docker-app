namespace Base.Ui;

/// <summary>
/// One fact of an opened task as a key: an icon, what it is, and its value at the right. With <see cref="Href"/> the whole line leads to where the fact is changed (a dialog by default, a link to that page without script); without it the line is
/// plain (nothing to press).
/// </summary>
/// <param name="IconName">An <see cref="Ic"/> name.</param>
/// <param name="TextKey">The text key of what the fact is.</param>
/// <param name="Value">The value as it is now.</param>
/// <param name="Href">Where it is changed, or null.</param>
public sealed record TaskFact(string IconName, string TextKey, IComponent Value, string? Href = null)
{
    /// <summary>The address opens as a dialog over the page (<c>data-dialog</c>). Default true.</summary>
    public bool Dialog { get; init; } = true;

    /// <summary>The value is in the danger ink (a day that has passed).</summary>
    public bool Danger { get; init; }
}

/// <summary>
/// Words of an opened task that are changed where they stand (decision 1031): its title, its note. The field looks like the text; leaving it saves (<see cref="AutoSave"/>: the form posts to <paramref name="Action"/> and the page answers a saved
/// post with a redirect). Without script the form has a save key.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Name">The name the words are posted under.</param>
/// <param name="Value">The words as they are now.</param>
/// <param name="LabelKey">The text key that names the field for a screen reader; an empty field shows it as its placeholder.</param>
/// <param name="MaxLength">The most characters.</param>
public sealed record TaskWords(string Action, string Name, string Value, string LabelKey, int MaxLength)
{
    /// <summary>The hidden fields of the post.</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];
}

/// <summary>One step or line of an opened task: its tick, its words and the key that takes it away.</summary>
/// <param name="Title">The words (data, written escaped); the tick's label gets them as <c>title</c>.</param>
/// <param name="Done">Ticked: struck through and quiet.</param>
/// <param name="Action">Where the tick posts (also to take it back), or null: nothing to press, an icon says whether it is done.</param>
/// <param name="LabelKey">The text key of the tick's label for a screen reader (needed with an <paramref name="Action"/>).</param>
public sealed record TaskStep(string Title, bool Done = false, string? Action = null, string LabelKey = "")
{
    /// <summary>The hidden fields of the tick's post.</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>A small key at the end (an icon-only button), or null.</summary>
    public IComponent? Drop { get; init; }
}

/// <summary>
/// The body of an opened task (in a <see cref="DialogCard"/> or a page): what it is at the left, its facts in a set-in box at the right from 640 px of its own width, one under the other below. <see cref="Steps"/> is the compact list of its
/// steps, 44 px a line. With <see cref="Acts"/> the keys stand in one line above it, with <see cref="Title"/> and <see cref="Note"/> its words are changed where they stand (decision 1031). Everything works without script.
/// </summary>
/// <param name="main">The note, the steps, the field for a new step.</param>
/// <param name="facts">The facts, in the page's order.</param>
public sealed class TaskSheet(IReadOnlyList<IComponent> main, IReadOnlyList<TaskFact> facts) : IComponent
{
    /// <summary>What one does with the task, in one line above it (done, move): buttons with an icon, the main one first.</summary>
    public IReadOnlyList<IComponent> Acts { get; init; } = [];

    /// <summary>The act that stands alone at the right end of that line (delete); on a phone its icon alone.</summary>
    public IComponent? LastAct { get; init; }

    /// <summary>The task's title as a field; null: the page or the dialog shows it.</summary>
    public TaskWords? Title { get; init; }

    /// <summary>One small key at the end of the title's line (a star), level with its first line; only with <see cref="Title"/>. Null for none.</summary>
    public IComponent? TitleEnd { get; init; }

    /// <summary>The note as a field, also when there is none yet; null: a note stands in <c>main</c>.</summary>
    public TaskWords? Note { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TaskSheet.css");
        var words = Title is not null || Note is not null;
        var root = words ? Tag.BTaskSheet : Tag.Div;
        h.Open(root); h.Class("task-sheet"u8);
        if (words) { h.Use("c/TaskSheet.js"); h.Class("words"u8); h.Set(Attr.Data("rest"), ""); }      // opened to be read: no field takes the focus (DialogHost.js)
        if (Acts.Count > 0 || LastAct is not null)
        {
            if (Acts.Count > 2) h.Use("c/TaskKeys.css");
            h.Open(Tag.Div); h.Class("ts-acts"u8);
            foreach (var a in Acts) a.Write(ref h);
            if (LastAct is not null) { h.Open(Tag.Span); h.Class("ts-last"u8); SheetFoot.Key(ref h, LastAct, start: true); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("ts-body"u8);
        if (main.Count > 0 || Title is not null || Note is not null)
        {
            h.Open(Tag.Div); h.Class("ts-main"u8);
            if (Title is not null && TitleEnd is not null)
            {
                h.Open(Tag.Div); h.Class("ts-head"u8);
                Words(ref h, Title, "ts-title"u8);
                h.Open(Tag.Div); h.Class("ts-end"u8); TitleEnd.Write(ref h); h.Close(Tag.Div);
                h.Close(Tag.Div);
            }
            else if (Title is not null) Words(ref h, Title, "ts-title"u8);
            if (Note is not null) Words(ref h, Note, "ts-note"u8);
            foreach (var part in main) part.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("ts-facts"u8);
        foreach (var f in facts) Fact(ref h, f);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(root);
    }

    private static void Words(ref Html h, TaskWords w, ReadOnlySpan<byte> look)
    {
        Form.Begin(ref h, w.Action, "ts-edit", autosave: "");
        foreach (var (name, value) in w.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        h.Open(Tag.Textarea); h.Class(look); h.Set(Attr.NameOf, w.Name); h.Set(Attr.Rows, "1"); h.Set(Attr.Maxlength, w.MaxLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.AttrT(Attr.AriaLabel, w.LabelKey); h.AttrT(Attr.Placeholder, w.LabelKey); h.Text("\n"); h.Text(w.Value); h.Close(Tag.Textarea);
        AutoSave.Tail(ref h, small: true);
        h.Close(Tag.Form);
    }

    /// <summary>The field for a new step at the end of the steps, for <c>main</c>: one line, Enter adds it. <paramref name="focus"/>: the cursor stands in it when the card comes back after a step was added, so the next one can be typed.</summary>
    public static IComponent NewStep(string action, string name, string labelKey, int maxLength, bool focus = false, params (string Name, string Value)[] fields) => new StepField(action, name, labelKey, maxLength, focus, fields);

    private sealed class StepField(string action, string name, string labelKey, int maxLength, bool focus, (string Name, string Value)[] fields) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("c/TaskSheet.css");
            Form.Begin(ref h, action, "ts-new");
            foreach (var (n, v) in fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, n); h.Set(Attr.Value, v); }
            h.Open(Tag.Input); h.Set(Attr.Type, "text"); h.Set(Attr.NameOf, name); h.Set(Attr.Maxlength, maxLength.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.Autocomplete, "off"); h.Flag(Attr.Required);
            h.AttrT(Attr.Placeholder, labelKey); h.AttrT(Attr.AriaLabel, labelKey); if (focus) h.Flag(Attr.Autofocus);
            h.Close(Tag.Form);
        }
    }

    /// <summary>The small heading over the steps, for <c>main</c>.</summary>
    public static IComponent Heading(string textKey) => new StepHeading(textKey);

    private sealed class StepHeading(string textKey) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.H3); h.Class("ts-heading"u8); h.T(textKey); h.Close(Tag.H3); }
    }

    private static void Fact(ref Html h, TaskFact f)
    {
        var key = f.Href is not null;
        h.Open(key ? Tag.A : Tag.Div); h.Class("ts-fact"u8);
        if (key)
        {
            h.Set(Attr.Href, f.Href!);
            if (f.Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        }
        Icon.WriteSmall(ref h, f.IconName);
        h.Open(Tag.Span); h.Class("ts-name"u8); h.T(f.TextKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("ts-value"u8); if (f.Danger) h.Class("late-text"u8); f.Value.Write(ref h); h.Close(Tag.Span);
        h.Close(key ? Tag.A : Tag.Div);
    }

    /// <summary>The steps of a task as a compact list, for <c>main</c>.</summary>
    public static IComponent Steps(IReadOnlyList<TaskStep> steps) => new StepList(steps);

    private sealed class StepList(IReadOnlyList<TaskStep> steps) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("c/TaskSheet.css");
            h.Open(Tag.Ul); h.Class("ts-steps"u8);
            foreach (var s in steps)
            {
                h.Open(Tag.Li); h.Class("ts-step"u8); if (s.Done) h.Class("done"u8);
                if (s.Action is { } to) TickButton.Write(ref h, s.Done ? "" : to, s.Done, s.LabelKey, s.Done ? to : null, [("title", s.Title)], s.Fields);
                else { h.Open(Tag.Span); h.Class("ts-mark"u8); Icon.WriteSmall(ref h, s.Done ? Ic.CheckCircle : Ic.Clock); h.Close(Tag.Span); }
                h.Open(Tag.Span); h.Class("ts-words"u8); h.Text(s.Title); h.Close(Tag.Span);
                s.Drop?.Write(ref h);
                h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
        }
    }
}
