namespace Base.Ui;

/// <summary>
/// A round button that ticks a row off in one tap (<c>tickButton()</c> of 0.x): 44 px to press, a 26 px ring in the ink of the accent; hovered it shows the tick, done it is filled. Here it is a small POST form
/// (with the session's token) whose one button posts the state it asks for, <c>done=true</c> or <c>done=false</c>; the page that answers reads it with <see cref="Wanted"/>, changes the row and redirects back, so the result is
/// what the server says and the button needs no script. <paramref name="labelKey"/> says what it does, for a screen reader; the button is <c>aria-pressed</c> while done.
/// </summary>
public sealed class TickButton(string action, bool done, string labelKey) : IComponent
{
    /// <summary>The name of the posted field.</summary>
    public const string Field = "done";

    /// <summary>Fields that travel with the post (which row, where to go back to).</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>What the person asked for: true to mark done, false to take the mark off. Anything but <c>true</c> is false.</summary>
    public static bool Wanted(FormData form) => form.Get(Field) == "true";

    /// <summary>The words of the data in the text of the label (<c>{title}</c>: "Tick off {title}"), each encoded. The array is the page's.</summary>
    public (string Name, string Value)[]? LabelValues { get; init; }

    /// <summary>The address a done row posts to instead (a remove, an undo): the button is then the filled box and posts no <c>done</c> field. Null: it posts <c>done=false</c> to <c>action</c>.</summary>
    public string? DoneAction { get; init; }

    /// <summary>The names of the parts of the page to swap in place after the tick posts in the background (decision 731, <see cref="Swap"/>); null: the form posts and the page loads again.</summary>
    public IReadOnlyList<string>? SwapParts { get; init; }

    /// <summary>Optional key written as <c>data-swap-focus</c> on the button (the row's id): when the post moves the row inside a swapped part, the script puts the focus on the button with the same key (<see cref="Swap.FocusAttr"/>). Null: nothing is written.</summary>
    public string? SwapFocus { get; init; }

    public void Write(ref Html h) => Write(ref h, action, done, labelKey, DoneAction, LabelValues, Fields, SwapParts, SwapFocus);

    /// <summary>Straight into the writer, for a row of a list (no object per row): the form to <paramref name="action"/> (or <paramref name="doneAction"/> for a done row), the hidden <paramref name="fields"/> and the button. <paramref name="labelValues"/> fill the label's places.</summary>
    public static void Write(ref Html h, string action, bool done, string labelKey, string? doneAction = null, scoped ReadOnlySpan<(string Name, string Value)> labelValues = default, scoped ReadOnlySpan<(string Name, string Value)> fields = default, IReadOnlyList<string>? swapParts = null, string? swapFocus = null)
    {
        var swap = Swap.Open(ref h, swapParts);
        var remove = done && doneAction is not null;
        Form.Begin(ref h, remove ? doneAction! : action, "");
        foreach (var f in fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        Button(ref h, done, labelKey, labelValues, !remove, swapFocus);
        h.Close(Tag.Form);
        if (swap) h.Close(Tag.BSwap);
    }

    /// <summary>For a row of a list: the form with an address made of a start, the row's id and an end (no string per row), and the button.</summary>
    public static void Write(ref Html h, string start, Guid id, string end, bool done, string labelKey)
    {
        Form.Begin(ref h, "", start, id, end);
        Button(ref h, done, labelKey, default, true, null);
        h.Close(Tag.Form);
    }

    private static void Button(ref Html h, bool done, string labelKey, scoped ReadOnlySpan<(string Name, string Value)> values, bool withField, string? swapFocus)
    {
        if (withField) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, Field); h.Set(Attr.Value, done ? "false" : "true"); }
        h.Open(Tag.Button); h.Class("tick-button"u8); if (done) h.Class("done"u8);
        h.Set(Attr.Type, "submit");
        if (!string.IsNullOrEmpty(swapFocus)) h.Set(Swap.FocusAttr, swapFocus);
        if (values.IsEmpty) { h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey); }
        else { h.AttrT(Attr.AriaLabel, labelKey, values); h.AttrT(Attr.Title, labelKey, values); } h.Set(Attr.AriaPressed, done ? "true" : "false");
        Icon.WriteSmall(ref h, Ic.Check);
        h.Close(Tag.Button);
    }
}
