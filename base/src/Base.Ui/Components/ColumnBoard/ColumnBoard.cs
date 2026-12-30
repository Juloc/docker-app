using System.Globalization;

namespace Base.Ui;

/// <summary>What a column of a <see cref="ColumnBoard"/> is in time: the past lies above on a phone (newest nearest), now is where a phone opens.</summary>
public enum BoardTime { Any, Past, Now }

/// <summary>One column of a <see cref="ColumnBoard"/>: its head and its cards.</summary>
/// <param name="key">The column's name in the page: its id (with <see cref="ColumnBoard.Groups"/> "g-" and the key) and the key its scroll is remembered under (<c>data-col</c>).</param>
/// <param name="title">The words of the head.</param>
/// <param name="cards">The rows, each writing its own <c>li</c> (<see cref="TaskRow"/> with <see cref="TaskRow.Card"/>).</param>
public sealed class BoardColumn(string key, IComponent title, IReadOnlyList<IComponent> cards)
{
    public string Key => key;
    public IComponent Title => title;
    public IReadOnlyList<IComponent> Cards => cards;

    /// <summary>What stands before the title (a <see cref="CatMark"/> of size Medium).</summary>
    public IComponent? Lead { get; init; }

    /// <summary>Quiet words after the title (a day's date).</summary>
    public IComponent? Sub { get; init; }

    /// <summary>The number after the title; null: none.</summary>
    public int? Count { get; init; }

    /// <summary>A key at the end of the head.</summary>
    public IComponent? End { get; init; }

    public BoardTime Time { get; init; }

    /// <summary>The line under the cards that leads to the rest (its words and address); null: none.</summary>
    public (IComponent Words, string Href)? More { get; init; }

    /// <summary>The <see cref="More"/> line stands only on a phone (in a board of <see cref="ColumnBoard.Groups"/>, which shows five cards there).</summary>
    public bool MorePhoneOnly { get; init; }

    /// <summary>A quiet line in place of no cards; null: none.</summary>
    public IComponent? Empty { get; init; }
}

/// <summary>
/// Columns of task cards in one tray. From 900 px the page is as high as the window, the columns stand side by side and each scrolls for itself, the board sideways when they do not fit (the next one is cut, so it shows);
/// on a phone the columns stand under one another and only the page scrolls: it opens at the column <see cref="BoardTime.Now"/>, the past lies above it with the newest nearest. In a <see cref="TabPanel"/> with <see cref="TabPanel.Fill"/> the panel is the tray.
/// </summary>
public sealed class ColumnBoard(params BoardColumn[] columns) : IComponent
{
    /// <summary>One column per group (not per time): on a phone each shows its first five cards, then its <see cref="BoardColumn.More"/>; more than four columns have a width of their own.</summary>
    public bool Groups { get; init; }

    /// <summary>Rows above the board (what a last run did): each writes its own <c>li</c>; null: none.</summary>
    public IComponent? Above { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ColumnBoard.css");
        h.Use("c/TaskCard.css");
        if (Above is not null) { h.Open(Tag.Ul); h.Class("cboard-above"u8); Above.Write(ref h); h.Close(Tag.Ul); }
        h.Open(Tag.Div); h.Class("cboard-frame"u8);
        // the number of columns is said up front: while a long page still arrives, the first columns have their width
        var n = "cb-n" + columns.Length.ToString(CultureInfo.InvariantCulture);
        h.Open(Tag.Div); h.Class("board"u8); h.Class("swipe"u8); h.Class("cols"u8); h.Class("cboard"u8);
        if (!Groups) h.Class(n);
        else { h.Class("cb-groups"u8); if (columns.Length <= 4) { h.Class("cb-few"u8); h.Class(n); } }
        var rest = false;
        foreach (var c in columns)
        {
            // what follows the past is at least a screen high, so now can stand at the top of a phone
            if (!Groups && !rest && c.Time != BoardTime.Past) { h.Open(Tag.Div); h.Class("cb-rest"u8); rest = true; }
            Column(ref h, c);
        }
        if (!Groups)
        {
            if (!rest) { h.Open(Tag.Div); h.Class("cb-rest"u8); }
            h.Close(Tag.Div);
        }
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Div);
        new RowEnds().Write(ref h);
        h.Close(Tag.Div);
    }

    private void Column(ref Html h, BoardColumn c)
    {
        h.Open(Tag.Section); h.Class("cb-col"u8); if (c.Time == BoardTime.Past) h.Class("cb-past"u8); else if (c.Time == BoardTime.Now) h.Class("cb-now"u8); h.Set(Attr.Id, Groups ? "g-" + c.Key : c.Key);
        h.Open(Tag.Div); h.Class("cb-head"u8);
        c.Lead?.Write(ref h);
        h.Open(Tag.H2); c.Title.Write(ref h); h.Close(Tag.H2);
        if (c.Sub is not null) { h.Open(Tag.Small); c.Sub.Write(ref h); h.Close(Tag.Small); }
        if (c.Count is { } count) { h.Open(Tag.Small); h.Text(count.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Small); }
        c.End?.Write(ref h);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("cb-scroll"u8); h.Set(Attr.Data("col"), c.Key);
        if (c.Cards.Count > 0)
        {
            h.Open(Tag.Ul); h.Class("task-cards"u8);
            foreach (var card in c.Cards) card.Write(ref h);
            h.Close(Tag.Ul);
        }
        if (c.More is { } more) new El(Tag.A, more.Words).Class(c.MorePhoneOnly ? "cb-more cb-phone" : "cb-more").Set(Attr.Href, more.Href).Write(ref h);
        c.Empty?.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>A quiet line that says why something is set aside (a resting category), with the key that changes it at its end. The same key alone in a column's head is <see cref="EndBox"/>.</summary>
public sealed class NoteLine(IComponent lead, IComponent words, IComponent? end = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ColumnBoard.css");
        h.Open(Tag.Div); h.Class("note-line"u8);
        lead.Write(ref h); words.Write(ref h); end?.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>What stands at the end of its line or head: a box that takes the room before it.</summary>
public sealed class EndBox(IComponent content) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ColumnBoard.css");
        h.Open(Tag.Div); h.Class("line-end"u8);
        content.Write(ref h);
        h.Close(Tag.Div);
    }
}
