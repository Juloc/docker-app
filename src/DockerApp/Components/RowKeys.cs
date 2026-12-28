using Base.Ui;

namespace DockerApp;

/// <summary>
/// The keys of a list row as the server writes them, so they stand with the first picture and without script (rule 30). Every key is one button of the page's ONE small form (<see cref="Form"/>): it holds the token and the way back once, and a key
/// says only where it posts, so a row stays light. The look is base's row button (<c>btn tbl quiet icon-only</c>, the same classes <see cref="RowAction"/> writes).
/// // STOPGAP until base has a row button that sends a form standing elsewhere (CODE-07): <see cref="RowAction.Post(ref Html, string, Guid, string, string, string, RowKind, string, string, string, string?)"/> writes a whole form with token per key.
/// </summary>
public static class RowKeys
{
    private const string FormId = "row-keys";

    /// <summary>The page's one form for the keys of its rows; <paramref name="here"/> is where a key comes back to.</summary>
    public static IComponent Form(string here) => new Unseen(new Base.Ui.Form("/go", new HiddenField("next", here)) { Id = FormId, Layout = "" });

    /// <summary>The form has nothing to show: hidden, so it takes no gap above the list. The keys name it by its id and send it all the same.</summary>
    private sealed class Unseen(IComponent form) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.Div); h.Set(Attr.Hidden, ""); form.Write(ref h); h.Close(Tag.Div); }
    }

    public static void Post(ref Html h, Guid id, string what, string labelKey, string icon, RowKind kind = RowKind.Quiet)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("tbl"u8); h.Class("quiet"u8); h.Class("icon-only"u8); if (kind == RowKind.Danger) h.Class("danger-ink"u8);
        h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, FormId); h.SetUrl(Attr.FormAction, "/go/", id, "/" + what);
        h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Button);
    }
}
