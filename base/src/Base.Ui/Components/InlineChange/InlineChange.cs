namespace Base.Ui;

/// <summary>
/// The new text with only the part that changed marked: the start and the end both texts share stay plain, the differing middle of the new text is in <c>&lt;mark&gt;</c> (a rename "Film (2020).mkv" to "Film (2020) [1080p].mkv" marks " [1080p]").
/// With <see cref="ShowOld"/> it writes the old text and marks what was taken out. Equal texts are plain text; a middle that is empty (only text taken out of the new one) marks nothing. The texts are always written as text (SEC-05).
/// This is the inline cousin of <see cref="DiffView"/> (lines); it compares the shared start and end only, so it never reorders anything.
/// </summary>
public sealed class InlineChange(string? oldText, string? newText) : IComponent
{
    /// <summary>Write the old text with the part that is gone marked, instead of the new text with the part that is new (the "before" column).</summary>
    public bool ShowOld { get; init; }

    public void Write(ref Html h)
    {
        var a = oldText ?? "";
        var b = newText ?? "";
        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        if (start > 0 && start < a.Length && start < b.Length && char.IsHighSurrogate(a[start - 1])) start--;   // never split a surrogate pair
        var end = 0;
        while (end < a.Length - start && end < b.Length - start && a[a.Length - 1 - end] == b[b.Length - 1 - end]) end++;
        if (end > 0 && char.IsLowSurrogate(a[a.Length - end]) && end < a.Length - start) end--;
        var text = ShowOld ? a : b;
        // a mark never cuts a word or a number: it grows to whole runs of letters or of digits ("1080p" to "720p" marks "720", not "72")
        if (text.Length - start - end > 0)
        {
            while (start > 0 && SameRun(text[start - 1], text[start])) start--;
            while (end > 0 && SameRun(text[text.Length - end - 1], text[text.Length - end])) end--;
        }
        h.Open(Tag.Span); h.Class("inline-change"u8);
        h.Text(text.AsSpan(0, start));
        if (text.Length - start - end > 0)
        {
            h.Open(Tag.Mark); h.Text(text.AsSpan(start, text.Length - start - end)); h.Close(Tag.Mark);
        }
        h.Text(text.AsSpan(text.Length - end));
        h.Close(Tag.Span);
    }

    private static bool SameRun(char x, char y) => (char.IsLetter(x) && char.IsLetter(y)) || (char.IsDigit(x) && char.IsDigit(y));
}
