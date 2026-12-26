namespace Base.Ui;

/// <summary>The colour of a <see cref="SwipeAction"/>'s ground.</summary>
public enum SwipeTone
{
    Accent,
    Danger,
}

/// <summary>What a swipe on a row does: the value the selection form is sent with, its word (a text key), its colour and, if wanted, its icon.</summary>
public readonly record struct SwipeAction(string Value, string TextKey, SwipeTone Tone = SwipeTone.Accent, string? IconName = null);

/// <summary>
/// Gestures on the rows of a list (<see cref="SplitList.Gestures"/>; made for any list whose items hold a check box of a form): a swipe to the right or the left, a long press (480 ms) or Ctrl/Shift click that chooses. The script only ticks
/// the boxes of the form <see cref="FormId"/> and sends that form, with <see cref="ActionName"/> = the action's value; it never sends anything itself. The app makes the form (<see cref="Form.Id"/>), its buttons and the bar
/// (<see cref="ActionBar.SelectionForm"/>), so without script all of it stays reachable through the selection; a destructive action must be one the app can undo. A finger that starts within 24 px of the window's edge never swipes,
/// and a list scrolls as always (<c>touch-action: pan-y</c>).
/// </summary>
public sealed class RowGestures(string formId)
{
    /// <summary>The id of the selection form.</summary>
    public string FormId => formId;

    /// <summary>The name of the rows' check boxes (their value is the row's id).</summary>
    public string TickName { get; init; } = "m";

    /// <summary>The name of the value that says what a swipe asks.</summary>
    public string ActionName { get; init; } = "do";

    /// <summary>Swiped to the right.</summary>
    public SwipeAction? Right { get; init; }

    /// <summary>Swiped to the left.</summary>
    public SwipeAction? Left { get; init; }

    /// <summary>The element of the gestures after the list <paramref name="listId"/>: the grounds behind the rows stand in templates, written by the server.</summary>
    internal void Write(ref Html h, string listId)
    {
        h.Use("c/RowGestures.css");
        h.Use("c/RowGestures.js");
        h.Open(Tag.BRowGestures); h.Set(Attr.Data("list"), listId); h.Set(Attr.Data("form"), formId); h.Set(Attr.Data("act"), ActionName); h.Set(Attr.Hidden, "");
        Ground(ref h, Right, "right");
        Ground(ref h, Left, "left");
        h.Close(Tag.BRowGestures);
    }

    private static void Ground(ref Html h, SwipeAction? action, string side)
    {
        if (action is not { } a) return;
        h.Open(Tag.Template); h.Set(Attr.Data("side"), side); h.Set(Attr.Data("value"), a.Value);
        h.Open(Tag.Span); h.Class("rg-under"u8); h.Class(side == "right" ? "rg-right"u8 : "rg-left"u8); h.Class(a.Tone == SwipeTone.Danger ? "rg-danger"u8 : "rg-accent"u8); h.Set(Attr.AriaHidden, "true");
        if (a.IconName is not null) Icon.WriteSmall(ref h, a.IconName);
        h.Open(Tag.Span); h.T(a.TextKey); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Template);
    }
}
