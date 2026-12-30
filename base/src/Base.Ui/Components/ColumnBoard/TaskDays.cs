using System.Globalization;

namespace Base.Ui;

/// <summary>One day of <see cref="TaskDays"/>: its date (<c>data-day</c>, so a <see cref="Pager"/> lets a day go on across two pages), the words of its head and its entries (<see cref="TaskCards"/>, or a part of its own around one).</summary>
public sealed record TaskDay(DateOnly Day, IComponent Title, IReadOnlyList<IComponent> Entries);

/// <summary>Task cards by day in one tray (what is done, newest first). With room (640 px of its own width) an entry is one line: title, label and the other facts in columns of their own. From 900 px the tray fills the window as a <see cref="ColumnBoard"/> does.</summary>
/// <param name="id">The id of the list of days, the pager's <c>Into</c>.</param>
public sealed class TaskDays(string id, IReadOnlyList<TaskDay> days) : IComponent
{
    /// <summary>What stands under the days, in the tray (the <see cref="Pager"/>).</summary>
    public IComponent? Foot { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ColumnBoard.css");         // the page as high as the window
        h.Use("c/TaskCard.css");
        h.Use("c/TaskDays.css");
        h.Open(Tag.Div); h.Class("task-tray"u8);
        h.Open(Tag.Div); h.Class("task-days"u8); h.Set(Attr.Id, id);
        foreach (var day in days)
        {
            h.Open(Tag.Section); h.Class("day"u8); h.Set(Attr.Data("day"), day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            h.Open(Tag.H2); day.Title.Write(ref h); h.Close(Tag.H2);
            h.Open(Tag.Div); h.Class("day-rows"u8);
            foreach (var e in day.Entries) e.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
        Foot?.Write(ref h);
        h.Close(Tag.Div);
    }
}
