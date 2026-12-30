namespace Base.Ui;

/// <summary>
/// A task as a raised row of <see cref="GroupColumns"/> (or of a list of the update rows' material): the <see cref="TickCell"/> with its ring, and something small at the end (an avatar). The whole row opens the task's link;
/// the ring is its own key. Use <see cref="TickCell.Calm"/> for the quiet meta line.
/// </summary>
public sealed class TaskRow(TickCell cell, IComponent? end = null) : IComponent
{
    /// <summary>
    /// The row is a card of its own (in a <see cref="TaskCards"/>, a <see cref="ColumnBoard"/> or <see cref="TaskDays"/>): ring at the top, title, the facts under it with their label as a plain word beside its icon on a tint,
    /// the end pinned to the top right (in a column narrower than 250 px beside the facts). false (the default): the raised row of a well.
    /// </summary>
    public bool Card { get; init; }

    public void Write(ref Html h)
    {
        if (cell.Dialog) h.Use("c/TaskSheet.js");      // the task opens over this page
        h.Use("c/UpdateRow.css");
        h.Use("c/GroupColumns.css");
        if (Card) h.Use("c/TaskCard.css");
        h.Open(Tag.Li); h.Class("task-li"u8); if (Card) h.Class("as-card"u8);
        h.Open(Tag.Div); h.Class("row"u8); h.Class("task-row"u8); if (Card) h.Class("as-card"u8);
        cell.Write(ref h, Card);
        if (end is not null) { h.Open(Tag.Span); h.Class("task-end"u8); end.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Close(Tag.Li);
    }
}

/// <summary>The list of task cards (<see cref="TaskRow.Card"/>) under one another, outside a board: a single row that is a part of its own, a short list on a page.</summary>
public sealed class TaskCards(params IComponent[] rows) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/TaskCard.css");
        h.Open(Tag.Ul); h.Class("task-cards"u8);
        foreach (var row in rows) row.Write(ref h);
        h.Close(Tag.Ul);
    }
}
