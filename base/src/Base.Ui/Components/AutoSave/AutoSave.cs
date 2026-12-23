using System.Net;
using System.Text;

namespace Base.Ui;

/// <summary>
/// A settings form that saves at once (decision 877): no save button, <c>AutoSave.js</c> posts the form at each change to its own address (the same page, the same permission and the same form token as a press would have) and the server
/// answers a saved post with an empty 204. A save that fails says so and puts the old values back. Without script a plain save button stands in the form (<c>@media (scripting: none)</c>, AutoSave.css).
/// </summary>
internal static class AutoSave
{
    /// <summary>The marker on the form. <paramref name="reload"/> names the fields (space separated) whose change needs the page written again (language, density).</summary>
    public static void Mark(ref Html h, string reload)
    {
        h.Use("c/AutoSave.js");
        h.Set(Attr.Data("autosave"), reload);
    }

    private static string Raw(ref Html h, string key) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(h.Texts.Get(key)));

    /// <summary>The end of such a form: the save button of a page without script, the words of a failed save (shown by the script) and the word a screen reader hears when it is saved.</summary>
    public static void Tail(ref Html h, bool small = false)
    {
        h.Open(Tag.Div); h.Class("autosave-save"u8); if (!small) h.Class("form-actions"u8);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Primary, small, false); if (small) h.Class("sm"u8); h.Set(Attr.Type, "submit");
        ButtonLook.Content(ref h, "common.save", Ic.Check, small);
        ButtonLook.Inside(ref h, "common.save", Ic.Check, small);
        h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("autosave-failed"u8); h.Set(Attr.Data("autosave-failed"), ""); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden); h.T("save.failed"); h.Close(Tag.P);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.AriaLive, "polite"); h.Set(Attr.Data("autosave-said"), Raw(ref h, "save.done")); h.Close(Tag.Span);
    }
}
