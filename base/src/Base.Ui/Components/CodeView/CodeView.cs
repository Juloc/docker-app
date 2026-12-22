namespace Base.Ui;

/// <summary>
/// A text file shown read only with line numbers (<c>.code-view</c>): one <c>li</c> of an ordered list per line, the text through the Html builder (encoded, SEC-05). The numbers are drawn by a CSS counter, so they are no text:
/// copying takes none along. A long line scrolls sideways inside the box and never widens the page. An optional title, an optional language word (only a class <c>lang-x</c>, no highlighting), a quiet "empty" line for an empty text,
/// and at most <see cref="MaxLines"/> lines with a note of how many more there are.
/// </summary>
public sealed class CodeView(string? text) : IComponent
{
    public const int DefaultMaxLines = 5000;

    /// <summary>A title above the box; it is also the box's name for a screen reader.</summary>
    public string? Title { get; init; }

    /// <summary>A language word such as <c>yaml</c> or <c>json</c> (letters, digits, dash); it becomes a class and a small tag, nothing is coloured.</summary>
    public string? Language { get; init; }

    /// <summary>The most lines written; the rest is counted in a note.</summary>
    public int MaxLines { get; init; } = DefaultMaxLines;

    public void Write(ref Html h)
    {
        var lang = Language is { Length: > 0 and <= 20 } l && l.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? l.ToLowerInvariant() : null;
        var lines = TextDiff.Lines(text ?? "");
        h.Open(Tag.Div); h.Class("code-view"u8); if (lang is not null) h.Class("lang-" + lang);
        if (Title is not null || lang is not null)
        {
            h.Open(Tag.Div); h.Class("code-head"u8);
            if (Title is not null) { h.Open(Tag.Span); h.Class("code-title"u8); h.Text(Title); h.Close(Tag.Span); }
            if (lang is not null) { h.Open(Tag.Span); h.Class("code-lang"u8); h.Text(lang); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        if (lines.Length == 0)
        {
            h.Open(Tag.P); h.Class("code-empty"u8); h.T("code.empty"); h.Close(Tag.P);
        }
        else
        {
            var shown = Math.Min(lines.Length, Math.Max(1, MaxLines));
            h.Open(Tag.Div); h.Class("code-box"u8); h.Set(Attr.Role, "region"); h.Set(Attr.Tabindex, "0");
            if (Title is not null) h.Set(Attr.AriaLabel, Title); else h.AttrT(Attr.AriaLabel, "code.label");
            h.Open(Tag.Ol); h.Class("code-lines"u8); h.Class("mono"u8);
            for (var i = 0; i < shown; i++) { h.Open(Tag.Li); h.Text(lines[i]); h.Close(Tag.Li); }
            h.Close(Tag.Ol);
            h.Close(Tag.Div);
            if (shown < lines.Length) { h.Open(Tag.P); h.Class("code-more"u8); h.Plural("code.more", lines.Length - shown); h.Close(Tag.P); }
        }
        h.Close(Tag.Div);
    }
}
