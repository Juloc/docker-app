using System.Globalization;

namespace Base.Ui;

/// <summary>How the box of a <see cref="TickRow"/> stands: on, off, or partly on.</summary>
public enum TickState { On, Off, Partly }

/// <summary>
/// One row with its own box (decision 990). The box is a submit button of the form <see cref="FormId"/> (<see cref="Name"/>, <see cref="Value"/>), so without script a press posts it and the page is written again; the rest of
/// the row is a link to <see cref="Href"/> (opens what the row names). <see cref="Lead"/> a letter or symbol, <see cref="Title"/>, a second line, a short text at the end.
/// </summary>
public sealed record TickRow(string Key, string Title)
{
    public TickState State { get; init; } = TickState.On;
    public string? Name { get; init; }
    public string Value { get; init; } = "";
    public string? FormId { get; init; }
    public string CheckLabel { get; init; } = "";
    public string? Href { get; init; }
    public IComponent? Lead { get; init; }
    public string? Line { get; init; }
    /// <summary>A small mark before the second line (an icon), when it says something of its own.</summary>
    public string? LineIcon { get; init; }
    public string? End { get; init; }
    public bool Current { get; init; }
    /// <summary>A part of this server that answers what the row opens: <c>TriPane.js</c> puts it into the third area (the link stays for without script).</summary>
    public string? Pane { get; init; }
    /// <summary>More space for a figure at the end (in a bold figure).</summary>
    public bool Strong { get; init; }
    public bool Unread { get; init; }
    public bool Dimmed => State == TickState.Off;
    /// <summary>What the row counts while it is on (<c>TickRows.js</c> adds them).</summary>
    public int Count { get; init; } = 1;
}

/// <summary>
/// Rows to tick off (<c>new TickRows("rows", "tidy.mails", rows)</c>): a list of <see cref="TickRow"/>. It goes on with the base's endless pager (<see cref="Pager.Into"/> names <paramref name="id"/>). With script
/// (<c>TickRows.js</c>) a press on a box posts in the background and the row is greyed or lit at once; the event <c>tickrow</c> (detail: the answer) lets the page count along.
/// </summary>
public sealed class TickRows(string id, string labelKey, IReadOnlyList<TickRow> rows) : IComponent
{
    private static readonly Attr DataKey = Attr.Data("key"), DataCount = Attr.Data("count"), DataPane = Attr.Data("pane");

    public void Write(ref Html h)
    {
        h.Use("c/TickRows.css");
        h.Use("c/TickRows.js");
        h.Open(Tag.BTickRows); h.Open(Tag.Ul); h.Class("tickrow-list"u8); h.Set(Attr.Id, id); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var r in rows) Row(ref h, r);
        h.Close(Tag.Ul); h.Close(Tag.BTickRows);
    }

    private static void Row(ref Html h, TickRow r)
    {
        h.Open(Tag.Li); h.Class("tickrow"u8); if (r.Dimmed) h.Class("off"u8); if (r.Unread) h.Class("unread"u8); if (r.Current) h.Class("current"u8); if (r.Strong) h.Class("strong"u8);
        if (r.Pane is not null) h.Set(DataPane, r.Pane);
        h.Set(DataKey, r.Key); h.Set(DataCount, r.Count.ToString(CultureInfo.InvariantCulture));
        if (r.Name is not null)
        {
            h.Open(Tag.Button); h.Class("tickrow-box"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, r.Name); h.Set(Attr.Value, r.Value);
            if (r.FormId is not null) h.Set(Attr.FormId, r.FormId);
            h.Set(Attr.Role, "checkbox"); h.Set(Attr.AriaChecked, r.State switch { TickState.On => "true", TickState.Off => "false", _ => "mixed" });
            h.Set(Attr.AriaLabel, r.CheckLabel);
            h.Open(Tag.Span); Icon.WriteSmall(ref h, r.State == TickState.Partly ? Ic.Minus : Ic.Check); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        var tag = r.Href is null ? Tag.Div : Tag.A;
        h.Open(tag); h.Class("tickrow-body"u8);
        if (r.Href is not null) h.Set(Attr.Href, r.Href);
        if (r.Current) h.Set(Attr.AriaCurrent, "true");
        if (r.Lead is not null) r.Lead.Write(ref h);
        h.Open(Tag.Span); h.Class("tickrow-text"u8);
        h.Open(Tag.B); h.Text(r.Title); h.Close(Tag.B);
        if (r.Line is not null) { h.Open(Tag.Span); h.Class("tickrow-line"u8); if (r.LineIcon is { } icon) Icon.WriteSmall(ref h, icon); h.Text(r.Line); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        if (r.End is not null) { h.Open(Tag.Span); h.Class("tickrow-end"u8); h.Text(r.End); h.Close(Tag.Span); }
        h.Close(tag);
        h.Close(Tag.Li);
    }
}
