using Base.Ui;

namespace DockerApp;

/// <summary>The short question when the backup before an update has no room (decision 187): a person may go on without the point; the yes posts the same form again with <c>skip=1</c>. A tool cannot say it.</summary>
public static class NoRoomDialog
{
    public static IComponent Of(string action, string cancel, string confirmKey, params (string Name, string Value)[] fields) =>
        new ConfirmDialog("backup.nospace.title", [new Muted("backup.nospace.text")], confirmKey, action, cancel, danger: false, icon: Ic.Left)
        { Fields = [.. fields.Select(f => (IComponent)new HiddenField(f.Name, f.Value)), new HiddenField("skip", "1")] };
}
