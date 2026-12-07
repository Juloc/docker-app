namespace Base.Ui;

/// <summary>
/// The way to arrange folders without script (decision 392, PAGE-01): the form of one folder (its name, a box for every app, save, delete) and the form for a new one, each a post with the form token (SEC-04) to the desktop page,
/// which hands the fields to <c>ChangeDesk</c> as kind <c>folder</c> (<c>DeskChange.FromForm</c>). A folder holds exactly the boxes that are checked: checking one adds the app, unchecking takes it out, and one app left means no folder.
/// The same change the script makes by dragging.
/// </summary>
internal static class FolderForms
{
    /// <param name="name">The folder's name, or null for the form of a new folder.</param>
    /// <param name="members">The apps the folder holds now.</param>
    public static void Write(ref Html h, string action, string? name, IReadOnlyList<AppEntry> all, IReadOnlyList<AppEntry> members)
    {
        var isNew = name is null;
        h.Open(Tag.Details); h.Class(isNew ? "grid-new"u8 : "fo-edit"u8);
        h.Open(Tag.Summary); h.T(isNew ? "grid.new_folder" : "grid.edit_folder"); h.Close(Tag.Summary);
        Form.Begin(ref h, action, "stack");
        Hidden(ref h, "kind", "folder");
        if (!isNew) Hidden(ref h, "was", name!);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "text"); h.Set(Attr.NameOf, "name"); h.Set(Attr.Maxlength, "40"); h.Flag(Attr.Required); h.AttrT(Attr.AriaLabel, "grid.folder_name");
        if (isNew) h.AttrT(Attr.Value, "grid.folder_new"); else h.Set(Attr.Value, name!);
        h.Close(Tag.Input);
        h.Open(Tag.Div); h.Class("grid-pick"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "grid.folder_apps");
        foreach (var app in all)
        {
            h.Open(Tag.Label); h.Class("check"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "apps"); h.Set(Attr.Value, app.Id);
            foreach (var m in members) if (m.Id == app.Id) { h.Flag(Attr.Checked); break; }
            h.Open(Tag.Span); h.Text(app.Name); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("grid-form-foot"u8);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Primary, false, false); h.Set(Attr.Type, "submit"); h.T(isNew ? "grid.folder_make" : "grid.folder_save"); h.Close(Tag.Button);
        if (!isNew)
        {
            h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.QuietDanger, false, false); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "delete"); h.Set(Attr.Value, "1"); h.Flag(Attr.FormNoValidate); h.T("grid.folder_delete"); h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Form);
        h.Close(Tag.Details);
    }

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }
}
