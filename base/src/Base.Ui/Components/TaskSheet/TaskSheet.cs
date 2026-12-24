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
/// steps, 44 px a line. Everything works without script.
/// </summary>
/// <param name="main">The note, the steps, the field for a new step.</param>
/// <param name="facts">The facts, in the page's order.</param>
public sealed class TaskSheet(IReadOnlyList<IComponent> main, IReadOnlyList<TaskFact> facts) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/TaskSheet.css");
        h.Open(Tag.Div); h.Class("task-sheet"u8);
        h.Open(Tag.Div); h.Class("ts-body"u8);
        if (main.Count > 0)
        {
            h.Open(Tag.Div); h.Class("ts-main"u8);
            foreach (var part in main) part.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("ts-facts"u8);
        foreach (var f in facts) Fact(ref h, f);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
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
        h.Open(Tag.Span); h.Class("ts-value"u8); f.Value.Write(ref h); h.Close(Tag.Span);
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
