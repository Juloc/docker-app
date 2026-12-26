namespace Base.Ui;

/// <summary>The kind of a note: <c>Plain</c> is a line without a kind (only its words, no mark and no word); the others have a coloured tile and their word.</summary>
public enum UpdateNoteKind { Plain, New, Better, Fixed, Security }

/// <summary>One note of a version: a short head and, if there is one, a sentence under it (both the app's words, encoded).</summary>
public sealed record UpdateNoteLine(UpdateNoteKind Kind, string Head, string? Text);

/// <summary>
/// What is new in a version. Written by itself it is a card (the detail page, <c>id="notes"</c>); given to an <see cref="UpdateRow"/> it is the popover behind the small key at the name (the browser's own popover: it opens and
/// closes with the keyboard and with Escape, without script). The title is the app's ("Neu in 2.3.0" on the card, "Finanzen 2.3.0" in a row). Without lines nothing is written. At most 12 lines of 300 characters are
/// written; all words are encoded. Texts: <c>updatenotes.*</c>.
/// </summary>
public sealed class UpdateNotes(string title, IReadOnlyList<UpdateNoteLine> lines) : IComponent
{
    private const int MostLines = 12, MostChars = 300;
    private string? _image;

    /// <summary>The day of the version (words of the app); null writes none.</summary>
    public string? Date { get; init; }

    /// <summary>The picture at the head of the popover (a path of this server); null draws the symbol of <see cref="Symbol"/> in a tile.</summary>
    public string? ImageHref { get => _image; init => _image = value is null || Base.Service.RequestChecks.IsOwnImagePath(value) ? value : throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(ImageHref)); }

    public string Symbol { get; init; } = Ic.Refresh;

    /// <summary>Whether there is anything to show (a row writes no key without).</summary>
    internal bool Any => lines.Count > 0;

    public void Write(ref Html h)
    {
        if (!Any) return;
        h.Use("c/UpdateNotes.css");
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("nt-card"u8); h.Set(Attr.Id, "notes");
        h.Open(Tag.Div); h.Class("nt-h"u8);
        h.Open(Tag.H2); h.Class("ct"u8); h.Text(title); h.Close(Tag.H2);
        if (Date is not null) { h.Open(Tag.Span); h.Class("muted"u8); h.Text(Date); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        WriteList(ref h);
        h.Close(Tag.Section);
    }

    /// <summary>The key behind the name of a row and its popover. A browser without popovers gets a link to the notes of the detail page instead.</summary>
    internal void WriteKey(ref Html h, string id, string detailHref)
    {
        h.Use("c/UpdateNotes.css");
        h.Open(Tag.Button); h.Class("nt-key"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, id);
        h.AttrT(Attr.AriaLabel, "updatenotes.open", ("title", title)); h.AttrT(Attr.Title, "updatenotes.whats_new");
        Icon.WriteSmall(ref h, Ic.Clipboard);
        h.Close(Tag.Button);
        h.Open(Tag.A); h.Class("nt-link"u8); h.Set(Attr.Href, detailHref.Split('#')[0] + "#notes"); h.AttrT(Attr.AriaLabel, "updatenotes.open", ("title", title)); h.AttrT(Attr.Title, "updatenotes.whats_new");
        Icon.WriteSmall(ref h, Ic.Clipboard);
        h.Close(Tag.A);
    }

    internal void WritePopover(ref Html h, string id)
    {
        h.Use("c/UpdateRow.css");       // the picture
        h.Open(Tag.Div); h.Class("nt-pop"u8); h.Set(Attr.Id, id); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "dialog"); h.Set(Attr.AriaLabelledBy, id + "-t");
        h.Open(Tag.Div); h.Class("nt-ph"u8);
        UpdatePicture.Write(ref h, _image, Symbol);
        h.Open(Tag.Div);
        h.Open(Tag.B); h.Set(Attr.Id, id + "-t"); h.Text(title); h.Close(Tag.B);
        if (Date is not null) { h.Open(Tag.Span); h.Text(Date); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Quiet, iconOnly: true, wide: false); h.Set(Attr.Type, "button");
        h.Set(Attr.PopoverTarget, id); h.Set(Attr.PopoverTargetAction, "hide"); h.AttrT(Attr.AriaLabel, "common.close"); h.AttrT(Attr.Title, "common.close");
        Icon.Write(ref h, Ic.X);
        h.Close(Tag.Button);
        h.Close(Tag.Div);
        WriteList(ref h);
        h.Close(Tag.Div);
    }

    private void WriteList(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("nt"u8);
        foreach (var line in lines.Take(MostLines))
        {
            var head = Cut(line.Head, MostChars);
            var text = line.Text is null ? null : Cut(line.Text, MostChars - head.Length);
            var (cls, icon, word) = Of(line.Kind);
            h.Open(Tag.Li); h.Class(cls);
            h.Open(Tag.Span); h.Class("nt-ic"u8); h.Set(Attr.AriaHidden, "true"); if (icon is not null) Icon.Write(ref h, icon); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("nt-t"u8);
            if (head.Length > 0) { var bold = line.Kind != UpdateNoteKind.Plain; h.Open(bold ? Tag.B : Tag.Span); h.Text(head); h.Close(bold ? Tag.B : Tag.Span); }
            if (text is { Length: > 0 }) { h.Open(Tag.Span); h.Text(text); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            if (word is not null) { h.Open(Tag.Span); h.Class("nt-k"u8); h.T(word); h.Close(Tag.Span); }
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }

    private static (string Class, string? Icon, string? Word) Of(UpdateNoteKind kind) => kind switch
    {
        UpdateNoteKind.New => ("nt-new", Ic.Plus, "updatenotes.kind_new"),
        UpdateNoteKind.Better => ("nt-better", Ic.TrendUp, "updatenotes.kind_better"),
        UpdateNoteKind.Fixed => ("nt-fixed", Ic.Bug, "updatenotes.kind_fixed"),
        UpdateNoteKind.Security => ("nt-security", Ic.Shield, "updatenotes.kind_security"),
        _ => ("nt-plain", null, null),
    };

    // never in the middle of a pair of characters
    private static string Cut(string value, int most) => most <= 0 ? "" : value.Length <= most ? value : value[..(char.IsHighSurrogate(value[most - 1]) ? most - 1 : most)];
}
