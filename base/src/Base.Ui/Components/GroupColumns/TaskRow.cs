namespace Base.Ui;

/// <summary>
/// A task as a raised row of <see cref="GroupColumns"/> (or of a list of the update rows' material): the <see cref="TickCell"/> with its ring, and something small at the end (an avatar). The whole row opens the task's link;
/// the ring is its own key. Use <see cref="TickCell.Calm"/> for the quiet meta line.
/// </summary>
public sealed class TaskRow(TickCell cell, IComponent? end = null) : IComponent
{
    public void Write(ref Html h)
    {
        if (cell.Dialog) h.Use("c/TaskSheet.js");      // the task opens over this page
        h.Use("c/UpdateRow.css");
        h.Use("c/GroupColumns.css");
        h.Open(Tag.Li); h.Class("task-li"u8);
        h.Open(Tag.Div); h.Class("row"u8); h.Class("task-row"u8);
        cell.Write(ref h);
        if (end is not null) { h.Open(Tag.Span); h.Class("task-end"u8); end.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Close(Tag.Li);
    }
}
