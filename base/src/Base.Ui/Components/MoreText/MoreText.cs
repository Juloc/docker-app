namespace Base.Ui;

/// <summary>
/// A long text of the data (a description, a note, a log line) cut after <c>lines</c> lines, with "more" and "less". It is the text in a paragraph that the stylesheet cuts (<c>line-clamp</c>) and the browser's own
/// <c>&lt;details&gt;</c> with a summary "more" beside it: opening it lifts the cut (<c>:has</c>), so it works WITHOUT script (PAGE-01), by mouse, touch and keyboard, and a screen reader hears the summary as expanded or collapsed.
/// The cut holds its room from the first paint, so nothing moves when the page is ready. The page cannot know how a line breaks, so a text shorter than <see cref="MinLength"/> characters is written whole without the link;
/// the default (70 characters for each line) errs on the side of showing "more" a little early rather than hiding text that cannot be reached.
/// </summary>
public sealed class MoreText(string text, int lines = 3) : IComponent
{
    /// <summary>The length from which the text is cut and has its link; the default is 70 characters for each line.</summary>
    public int? MinLength { get; init; }

    public void Write(ref Html h)
    {
        if (lines is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(lines), "A text is cut after 1 to 6 lines.");
        var cut = text.Length >= (MinLength ?? lines * 70);
        h.Open(Tag.Div); h.Class("more-text"u8);
        h.Open(Tag.P); h.Class("more-clip"u8); if (cut) h.Class(ClassOf(lines)); h.Text(text); h.Close(Tag.P);
        if (cut)
        {
            h.Open(Tag.Details); h.Class("more-toggle"u8);
            h.Open(Tag.Summary);
            h.Open(Tag.Span); h.Class("more-on"u8); h.T("more.more"); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("more-off"u8); h.T("more.less"); h.Close(Tag.Span);
            h.Close(Tag.Summary);
            h.Close(Tag.Details);
        }
        h.Close(Tag.Div);
    }

    private static ReadOnlySpan<byte> ClassOf(int n) => n switch { 1 => "lines-1"u8, 2 => "lines-2"u8, 3 => "lines-3"u8, 4 => "lines-4"u8, 5 => "lines-5"u8, _ => "lines-6"u8 };
}
