using Base.Ui;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Machine;

namespace DockerApp;

// STOPGAPS for the base (CODE-07): the parts of a dense admin page that the catalogue does not have yet: a dense table with a two-line row on a phone, the state tag, the row actions, the status strip, the day's load panel and the
// "needs a look" list. Each writes classes of the kit and of Assets/app.css only (no style, no script, COLOR-01); the base chief has been told (docs/V1-BUILD.md). When the base has them, these go and the base's parts take their place.

/// <summary>Numbers and sizes in the person's language: "9,4 GB", "180 MB", "3,1 MB/s", "18 %".</summary>
public static class Fmt
{
    private const double Mb = 1024 * 1024, Gb = 1024 * Mb;

    public static string Number(ref Html h, double value, int decimals)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Number(b, value, decimals, h.Texts.Format)]);
    }

    public static string Percent(ref Html h, double value) => Number(ref h, value, 0) + " %";

    /// <summary>A size: gigabytes from one gigabyte on, else megabytes; one decimal below ten.</summary>
    public static string Bytes(ref Html h, double bytes) =>
        bytes >= Gb || bytes / Mb >= 999.5 ? Number(ref h, bytes / Gb, bytes < 10 * Gb ? 1 : 0) + " GB" : Number(ref h, bytes / Mb, bytes < 10 * Mb ? 1 : 0) + " MB";

    /// <summary>A size in gigabytes whatever its size (two numbers of a pair stand in the same unit: "9,4 / 16 GB").</summary>
    public static string InGb(ref Html h, double bytes) => Number(ref h, bytes / Gb, bytes < 10 * Gb ? 1 : 0);

    public static string Rate(ref Html h, double bytesPerSecond) => Number(ref h, bytesPerSecond / Mb, bytesPerSecond < 10 * Mb ? 1 : 0) + " MB/s";
}

/// <summary>Text with a number made at write time (the person's language and decimals): a size, a percent.</summary>
public delegate string Make(ref Html h);

public sealed class Written(Make make) : IComponent
{
    public void Write(ref Html h) => h.Text(make(ref h));
}

/// <summary>
/// The state of a stack as a tag: the base's <c>StateTag</c> (KIT-05, decision 397) with the page's words and icon. The base's tag takes a key without a number, so a tag with a count
/// ("restarted 3 times") writes the same markup itself (a badge with its icon) until the base's tag takes words with a number.
/// </summary>
public static class StackTags
{
    public static IComponent Of(StackTag tag)
    {
        var state = tag.Kind switch { "ok" => "ok", "warn" => "warn", "danger" => "blocked", _ => "hidden" };
        return tag.Count > 0 ? new CountedTag(state, tag) : new Base.Ui.StateTag(state) { TextKey = tag.TextKey, Icon = tag.Icon };
    }

    /// <summary>The tag straight into the writer, for a cell of an explorer table: the base's <c>StateTag.Write</c> (one width, a word and an icon), or the counted tag.</summary>
    public static void Write(ref Html h, StackTag tag)
    {
        var state = tag.Kind switch { "ok" => "ok", "warn" => "warn", "danger" => "blocked", _ => "hidden" };
        if (tag.Count > 0) new CountedTag(state, tag).Write(ref h); else Base.Ui.StateTag.Write(ref h, state, tag.TextKey, null, tag.Icon);
    }

    private sealed class CountedTag(string state, StackTag tag) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); h.Class("badge"u8); h.Class(state == "ok" ? "ok"u8 : state == "warn" ? "warn"u8 : state == "blocked" ? "danger"u8 : "tertiary"u8);
            Icon.Write(ref h, tag.Icon);
            h.T(tag.TextKey, "n", tag.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.Close(Tag.Span);
        }
    }
}

/// <summary>The newer version of an image the catalog knows: an arrow and the version, or "current" when there is none.</summary>
public sealed class UpdateHint(string? latest) : IComponent
{
    public void Write(ref Html h)
    {
        if (latest is null) { h.Open(Tag.Span); h.Class("rm"u8); h.T("table.current"); h.Close(Tag.Span); return; }
        h.Open(Tag.Span); h.Class("dk-up"u8); Icon.Write(ref h, "up"); h.Text(latest); h.Close(Tag.Span);
    }
}

/// <summary>The bar over a list: a search (a form that asks, method get, so it works without script; <paramref name="keep"/> are the other words of the address that stay) and the chips. A STOPGAP (CODE-07).</summary>
public sealed class ListBar(string action, string? query, string searchKey, (string Name, string Value)[] keep, IComponent? chips) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("dk-bar"u8);
        h.Open(Tag.Form); h.Class("search"u8); h.Class("dk-search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, action); h.Set(Attr.Role, "search");
        Icon.Write(ref h, Ic.Search);
        foreach (var (name, value) in keep) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, query ?? ""); h.AttrT(Attr.Placeholder, searchKey); h.AttrT(Attr.AriaLabel, searchKey); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Form);
        chips?.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>A moment as "2 days ago" (the person's language); a dash for none.</summary>
public sealed class AgoText(DateTimeOffset? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (at is { } when) h.Ago(when); else h.Text("–");
    }
}

/// <summary>A column of a <see cref="DenseTable{T}"/>: its header text, whether it is a number (right), whether a phone leaves it out, and whether only a wide screen (1024 px and more) shows it.</summary>
public readonly record struct DenseCol(string HeaderKey, bool Num = false, bool PhoneHide = false, bool Wide = false);

/// <summary>One row of a <see cref="DenseTable{T}"/>: the link (none: the name stands plain) and name of its first cell, the other cells in the order of the columns, the actions cell, and what a phone shows instead of the cells (a tag at the right and a line of words under the name). A row whose first cell is a time says what it is on a phone in <c>PhoneTitle</c> (the history).</summary>
public sealed record DenseRow(string? Href, IComponent Name, IComponent[] Cells, IComponent? Actions, IComponent? PhoneTag, IComponent? PhoneLine, IComponent? PhoneTitle = null);

/// <summary>
/// A dense table (no data-label on the cells: a phone shows only the two-line row, so they were weight on a long list): small rows, many columns, every second row tinted (no lines). Under 600 px a row is the kit's two-line row: the name with its tag, and one muted line. The first column is the name (a link); the columns that follow are
/// <paramref name="columns"/>; the last cell is the row's actions. <paramref name="rows"/> are made by <paramref name="make"/>. A STOPGAP (CODE-07).
/// </summary>
public sealed class DenseTable<T>(string labelKey, string nameHeaderKey, DenseCol[] columns, IReadOnlyList<T> rows, Func<T, DenseRow> make, bool actions = true) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("table-wrap"u8);
        h.Open(Tag.Table); h.Class("table"u8); h.Class("dense"u8); h.Class("cards"u8); h.Class("tight"u8); h.Class("m2t"u8); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Thead); h.Open(Tag.Tr);
        h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.T(nameHeaderKey); h.Close(Tag.Th);
        foreach (var c in columns)
        {
            h.Open(Tag.Th); h.Set(Attr.Scope, "col"); Classes(ref h, c); h.T(c.HeaderKey); h.Close(Tag.Th);
        }
        if (actions) { h.Open(Tag.Th); h.Class("c-act"u8); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("table.actions"); h.Close(Tag.Span); h.Close(Tag.Th); }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        foreach (var item in rows)
        {
            var row = make(item);
            h.Open(Tag.Tr);
            h.Open(Tag.Td); h.Class("c-name"u8);
            if (row.Href is not null) { h.Open(Tag.A); h.Set(Attr.Href, row.Href); }
            if (row.PhoneTitle is not null) { h.Open(Tag.Span); h.Class("m-orig"u8); row.Name.Write(ref h); h.Close(Tag.Span); }
            else { h.Open(Tag.B); row.Name.Write(ref h); h.Close(Tag.B); }
            if (row.Href is not null) h.Close(Tag.A);
            if (row.PhoneTag is not null || row.PhoneLine is not null || row.PhoneTitle is not null)
            {
                h.Open(Tag.Span); h.Class("m2"u8);
                if (row.PhoneTitle is not null) { h.Open(Tag.B); h.Class("m2-t"u8); row.PhoneTitle.Write(ref h); h.Close(Tag.B); }
                if (row.PhoneTag is not null) { h.Open(Tag.Span); h.Class("m2-b"u8); row.PhoneTag.Write(ref h); h.Close(Tag.Span); }
                if (row.PhoneLine is not null) { h.Open(Tag.Span); h.Class("m2-x"u8); row.PhoneLine.Write(ref h); h.Close(Tag.Span); }
                h.Close(Tag.Span);
            }
            h.Close(Tag.Td);
            for (var i = 0; i < columns.Length; i++)
            {
                h.Open(Tag.Td); Classes(ref h, columns[i]);
                if (i < row.Cells.Length) row.Cells[i].Write(ref h);
                h.Close(Tag.Td);
            }
            if (actions) { h.Open(Tag.Td); h.Class("c-act"u8); row.Actions?.Write(ref h); h.Close(Tag.Td); }
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table); h.Close(Tag.Div);
    }

    private static void Classes(ref Html h, DenseCol c)
    {
        if (c.Num) h.Class("num"u8);
        if (c.PhoneHide) h.Class("m-hide"u8);
        if (c.Wide) h.Class("dk-x"u8);
    }
}
