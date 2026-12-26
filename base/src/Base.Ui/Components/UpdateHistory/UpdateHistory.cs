using Base.Service;

namespace Base.Ui;

/// <summary>One update that is over, a row of <see cref="UpdateHistory"/>: what, which version, when (words of the app, "yesterday · 03:12") and whether it was put back. All words are encoded.</summary>
public sealed record UpdatePast(string Name, string? Version, string When, bool PutBack)
{
    private readonly string? _image;

    /// <summary>The family picture (a path of this server, <c>IsOwnImagePath</c>); null draws the symbol of <see cref="Symbol"/> in a tile.</summary>
    public string? ImageHref { get => _image; init => _image = value is null || RequestChecks.IsOwnImagePath(value) ? value : throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(ImageHref)); }

    /// <summary>The symbol of the tile when there is no picture; default the update sign.</summary>
    public string Symbol { get; init; } = Ic.Refresh;
}

/// <summary>
/// The card "Recently" under the lists of an updates page, in the same material as <see cref="UpdateList"/> (a set-in well with raised rows): the last updates with their result, newest first in the order the app gives them: picture, name and version, when, and a tag "updated" (ok) or "put back" (warn).
/// Without rows it writes nothing. Texts: <c>updatehistory.*</c>.
/// </summary>
public sealed class UpdateHistory(IReadOnlyList<UpdatePast> rows) : IComponent
{
    public void Write(ref Html h)
    {
        if (rows.Count == 0) return;
        h.Use("c/UpdateRow.css");       // the picture of a row
        h.Use("c/UpdateHistory.css");
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("ur-group"u8); h.Class("ur-past"u8);
        h.Open(Tag.H2); h.Class("ct"u8); h.T("updatehistory.title"); h.Close(Tag.H2);
        h.Open(Tag.Ul); h.Class("list"u8); h.Class("ur-list"u8);
        foreach (var row in rows)
        {
            h.Open(Tag.Li);
            h.Open(Tag.Div); h.Class("row"u8);
            UpdatePicture.Write(ref h, row.ImageHref, row.Symbol);
            h.Open(Tag.Div); h.Class("g"u8);
            h.Open(Tag.Span); h.Class("rn"u8); h.Text(row.Name);
            if (row.Version is not null) { h.Gap(); h.Open(Tag.Span); h.Class("ur-v"u8); h.Text(row.Version); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("rm"u8); h.Text(row.When); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Open(Tag.Span); h.Class("row-end"u8);
            if (row.PutBack) Badge.WarnTone(ref h, "updatehistory.put_back", "refund");
            else Badge.Ok("updatehistory.updated").Write(ref h);
            h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }
}
