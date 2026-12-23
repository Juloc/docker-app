using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The connect form of the Paperless reader: the person's own token, never written back. With a stored token an empty field keeps it. It posts <c>token</c> to <paramref name="action"/>.
/// </summary>
public sealed class PaperlessConnectForm(FormState state, string action, bool hasToken) : IComponent
{
    public void Write(ref Html h)
    {
        var field = new FormControl("token", "paperless.connect.token", state, ControlKind.Password, 200).Raw().NoEcho().Hints("off").Hint(hasToken ? "paperless.connect.keep" : "paperless.connect.hint");
        if (!hasToken) field.Required();
        new Card("paperless.connect.title",
            new Form(action, field, new El(Tag.Div, Button.Primary("paperless.connect.save", Ic.Link)).Class("form-actions")) { Id = "paperless-connect" }).Write(ref h);
    }
}

/// <summary>A find of the preview, as the search form shows it.</summary>
public sealed record PaperlessFindLine(string Type, string Title, DateOnly? Created, bool AlreadyHere);

/// <summary>
/// The search form of one kind: the pattern of the document types, an optional text, "save" and "preview", and the preview under them. It posts <c>kind</c>, <c>enabled</c> (unchanged), <c>pattern</c>, <c>text</c> and, for the preview button,
/// <c>preview=1</c> to <paramref name="action"/>.
/// </summary>
public sealed class PaperlessSearchForm(FormState state, string action, string kind, string titleKey, string pattern, string text, bool enabled) : IComponent
{
    /// <summary>What a preview found; null before a preview.</summary>
    public IReadOnlyList<PaperlessFindLine>? Preview { get; init; }

    /// <summary>How many match in all.</summary>
    public int PreviewCount { get; init; }

    public void Write(ref Html h)
    {
        new Card(titleKey,
            new Form(action,
                new HiddenField("kind", kind),
                new HiddenField("enabled", enabled ? "1" : "0"),
                new FormControl("pattern", "paperless.search.pattern", state, ControlKind.Text, 300, pattern).Id("paperless-pattern-" + kind).Raw().Hint("paperless.search.pattern_hint"),
                new FormControl("text", "paperless.search.text", state, ControlKind.Text, 100, text).Id("paperless-text-" + kind).Hint("paperless.search.text_hint"),
                new El(Tag.Div, Button.Primary("common.save", Ic.Check), new Button("paperless.search.preview", ButtonKind.Tonal) { Name = "preview", Value = "1", IconName = Ic.Eye }).Class("form-actions"))
            { Id = "paperless-search-" + kind },
            new Found(Preview, PreviewCount)).Write(ref h);
    }

    private sealed class Found(IReadOnlyList<PaperlessFindLine>? items, int count) : IComponent
    {
        public void Write(ref Html h)
        {
            if (items is null) return;
            if (items.Count == 0) { Notice.Info("paperless.search.none").Write(ref h); return; }
            h.Open(Tag.P); h.Class("field-hint"u8);
            h.T("paperless.search.count", ("shown", items.Count.ToString(CultureInfo.InvariantCulture)), ("n", count.ToString(CultureInfo.InvariantCulture)));
            h.Close(Tag.P);
            h.Open(Tag.Ul); h.Class("list"u8);
            foreach (var item in items)
            {
                h.Open(Tag.Li); h.Open(Tag.Div); h.Class("row"u8); h.Class("wrap"u8);
                h.Open(Tag.Div); h.Class("g"u8);
                h.Open(Tag.Span); h.Class("rn"u8); h.Text(item.Title); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("rm"u8); h.Text(item.Type);
                if (item.Created is { } day) { if (item.Type.Length > 0) h.Text(" · "); h.ShortDate(day); }
                h.Close(Tag.Span);
                h.Close(Tag.Div);
                if (item.AlreadyHere) Badge.Ok("paperless.search.here").Write(ref h);
                h.Close(Tag.Div); h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
        }
    }
}
