namespace Base.Ui;

/// <summary>The size of a form dialog: <c>Small</c> (a few fields, one column) is the standard width, 720 px on a computer (decision 829); <c>Large</c> (a whole definition; the body may use <see cref="DialogCols"/>) is wider. Only a question (<c>DialogCard</c> size 's') is the small 480 px sheet.</summary>
public enum FormSize { Small, Large }

/// <summary>A dialog that has a way back (the page body takes its address as the page's way back, DIALOG-01).</summary>
internal interface IClosesTo
{
    string CloseHref { get; }
}

/// <summary>
/// The page pattern for editing and adding (docs/PLAN-UI-LAYER.md, step 6): one form in a dialog, the default for every edit. <typeparamref name="T"/> is what the form edits (a row, a view, a plain record, or <c>object</c> when there is
/// none); <c>fields</c> turns it into the controls, so the page keeps the fields with their keys and rules and the pattern keeps everything else: one column, one save (UI-26), the foot (Cancel, then the main button at the right,
/// optionally a Delete set apart at the left), the form's id so the foot can send it, and the hidden fields (a version, a return address). Problems stand at the field and on top of the form (<see cref="Form"/>).
/// It is a <see cref="DialogCard"/> inside: small is the standard dialog (720 px), large the large one; on a phone it is a sheet or a page like every dialog. Nothing in it sets a look; the values live in the tokens and the dialog's own rules.
/// </summary>
public sealed class FormDialog<T>(string titleKey, string action, string closeHref, T model, Func<T, IEnumerable<IComponent>> fields) : IComponent, IClosesTo
{
    public FormSize Size { get; init; }

    /// <summary>The form posts as <c>multipart/form-data</c> (a file input, a <see cref="FilePick"/> field in it).</summary>
    public bool Multipart { get; init; }

    /// <summary>The text key of the main button (default "Save").</summary>
    public string SubmitKey { get; init; } = "common.save";

    /// <summary>The icon of the main button.</summary>
    public string SubmitIcon { get; init; } = Ic.Check;

    /// <summary>The id of the form, which the main button names; prefer an id of your own when a page holds more than one form.</summary>
    public string FormId { get; init; } = "form-dialog";

    /// <summary>The dialog stands over the page it came from (<see cref="DialogCard.Over"/>).</summary>
    public bool Over { get; init; }

    /// <summary>Words of the page that fill places of the title.</summary>
    public (string Name, string Value)[]? TitleValues { get; init; }

    /// <summary>Fields that travel with the post and are not shown (a version, the place to go back to).</summary>
    public IReadOnlyList<(string Name, string Value)> Hidden { get; init; } = [];

    /// <summary>What stands bottom left, set apart: the Delete button. It stays out of the form.</summary>
    public IComponent[] Start { get; init; } = [];

    /// <summary>The address the cross and Cancel lead to.</summary>
    public string CloseHref => closeHref;

    /// <summary>The model the form edits.</summary>
    public T Model => model;

    /// <summary>The size as <see cref="DialogCard"/> knows it.</summary>
    internal char SizeCode => Size == FormSize.Large ? 'l' : 'm';

    /// <summary>The children of the form: what <c>fields</c> makes of the model, then the hidden fields.</summary>
    internal IComponent[] Children()
    {
        var list = new List<IComponent>(fields(model));
        foreach (var (name, value) in Hidden) list.Add(new HiddenField(name, value));
        return [.. list];
    }

    public void Write(ref Html h) =>
        new DialogCard(titleKey, closeHref,
            [new Form(action, Children()) { Id = FormId, Layout = "stack", Guard = true, Multipart = Multipart }],
            Start,
            [new LinkButton(closeHref, "common.cancel", ButtonKind.Neutral) { IconName = Ic.X }, new Button(SubmitKey, ButtonKind.Primary) { FormId = FormId, IconName = SubmitIcon }],
            SizeCode) { Over = Over, TitleValues = TitleValues }.Write(ref h);
}

/// <summary>
/// The same for long work (a form of several parts, an upload) that gets a page of its own with the way back: one form in one column, the one save in the page head (UI-26), the same fields and hidden fields as
/// <see cref="FormDialog{T}"/>. A page calls <c>FormPage&lt;T&gt;.Into(page)</c>; the pattern sets the title, the way back and the narrow layout.
/// </summary>
public sealed class FormPage<T>(string titleKey, string action, string backHref, T model, Func<T, IEnumerable<IComponent>> fields)
{
    public string SubmitKey { get; init; } = "common.save";
    public string SubmitIcon { get; init; } = Ic.Check;
    public string FormId { get; init; } = "form-page";

    /// <summary>A heading that is a text of the page (the title of the thing); null: <c>titleKey</c> is the heading.</summary>
    public string? TitleText { get; init; }

    public IReadOnlyList<(string Name, string Value)> Hidden { get; init; } = [];

    /// <summary>The model the form edits.</summary>
    public T Model => model;

    /// <summary>The children of the form: what <c>fields</c> makes of the model, then the hidden fields.</summary>
    internal IComponent[] Children()
    {
        var list = new List<IComponent>(fields(model));
        foreach (var (name, value) in Hidden) list.Add(new HiddenField(name, value));
        return [.. list];
    }

    /// <summary>Writes the page: heading, way back, one narrow column with the form, and the one save at the right of the heading.</summary>
    public PageBody Into(PageBody page)
    {
        if (TitleText is not null) page.TitleOf(TitleText); else page.Title(titleKey);
        return page.Back(backHref).Layout("narrow stack")
            .Action(new Button(SubmitKey, ButtonKind.Primary) { FormId = FormId, IconName = SubmitIcon })
            .Add(new Form(action, Children()) { Id = FormId, Layout = "stack", Guard = true, Own = true });
    }
}
