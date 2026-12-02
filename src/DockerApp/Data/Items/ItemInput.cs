using Base.Core;

namespace DockerApp.Items;

/// <summary>What the forms of an entry check, once, for the create and the update: the title is required and at most 200 long, the note is optional and at most 4000 long.</summary>
internal static class ItemInput
{
    public static (string Title, string Note, Validator Check) Clean(string title, string note)
    {
        var v = new Validator();
        return (v.Text("title", title, 200), v.OptionalText("note", note, 4000, multiline: true), v);
    }
}
