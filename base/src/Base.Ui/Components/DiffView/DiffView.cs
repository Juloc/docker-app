namespace Base.Ui;

/// <summary>
/// The difference of two texts as lines on a grid (<c>.diff-view</c>): the number of the old and of the new line, a sign column (+ added, - removed; the sign and a label say it, the tint only helps), the text as text (SEC-05).
/// A run of unchanged lines longer than the context is one "N unchanged lines" row. The difference is computed on the server by <see cref="TextDiff"/>; a text too large to compare shows a note with both sizes. The numbers and signs
/// cannot be selected, so copying takes only the text. A long line scrolls sideways inside the box and never widens the page.
/// </summary>
public sealed class DiffView : IComponent
{
    private readonly TextDiffResult _diff;

    public DiffView(string? before, string? after) => _diff = TextDiff.Compute(before, after);

    public DiffView(TextDiffResult diff) => _diff = diff;

    /// <summary>A title above the box; it is also the box's name for a screen reader.</summary>
    public string? Title { get; init; }

    /// <summary>The unchanged lines kept around a change; a longer run of unchanged lines is folded.</summary>
    public int Context { get; init; } = 3;

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("diff-view"u8);
        if (Title is not null) { h.Open(Tag.Div); h.Class("diff-title"u8); h.Text(Title); h.Close(Tag.Div); }
        if (_diff.TooLarge)
        {
            h.Open(Tag.P); h.Class("diff-note"u8); h.Set(Attr.Role, "status");
            h.T("diff.toolarge", ("old", _diff.OldLines), ("new", _diff.NewLines));
            h.Close(Tag.P);
        }
        else if (_diff.Same)
        {
            h.Open(Tag.P); h.Class("diff-note"u8); h.T("diff.same"); h.Close(Tag.P);
        }
        else
        {
            h.Open(Tag.Div); h.Class("diff-box"u8); h.Class("mono"u8); h.Set(Attr.Role, "region"); h.Set(Attr.Tabindex, "0");
            if (Title is not null) h.Set(Attr.AriaLabel, Title); else h.AttrT(Attr.AriaLabel, "diff.label");
            h.Open(Tag.Div); h.Class("diff-grid"u8);
            foreach (var r in TextDiff.Fold(_diff.Rows, Context))
            {
                h.Open(Tag.Div); h.Class("diff-row"u8); h.Class(r.Kind switch { DiffKind.Added => "add"u8, DiffKind.Removed => "del"u8, DiffKind.Gap => "gap"u8, _ => "same"u8 });
                if (r.Kind == DiffKind.Gap)
                {
                    h.Open(Tag.Span); h.Class("diff-text"u8); h.Plural("diff.gap", r.Skipped); h.Close(Tag.Span);
                }
                else
                {
                    h.Open(Tag.Span); h.Class("diff-no"u8); h.Set(Attr.AriaHidden, "true"); if (r.OldNo > 0) h.Number(r.OldNo); h.Close(Tag.Span);
                    h.Open(Tag.Span); h.Class("diff-no"u8); h.Set(Attr.AriaHidden, "true"); if (r.NewNo > 0) h.Number(r.NewNo); h.Close(Tag.Span);
                    h.Open(Tag.Span); h.Class("diff-sign"u8);
                    if (r.Kind != DiffKind.Same) { h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, r.Kind == DiffKind.Added ? "diff.added" : "diff.removed"); h.Text(r.Kind == DiffKind.Added ? "+" : "-"); }
                    h.Close(Tag.Span);
                    h.Open(Tag.Span); h.Class("diff-text"u8); h.Text(r.Text); h.Close(Tag.Span);
                }
                h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
