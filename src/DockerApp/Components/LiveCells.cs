using Base.Ui;

namespace DockerApp;

/// <summary>
/// The words of one live cell of an explorer table (base decision 446, <c>Table.Live</c>): the plain text and, for a state tag, its state and the app's icon (base decision 448). The table writes it into the cell (<see cref="Write"/>) and the watcher sends the same value as
/// <c>LiveHub.PublishCell</c>, so the first paint and the update are the same words by construction. The base's script sets a cell as text, so a live cell is plain words, never markup (SEC-05).
/// </summary>
public readonly record struct LiveText(string Text, string? State = null, string? Icon = null)
{
    public static readonly LiveText None = new("–");

    public void Write(ref Html h)
    {
        if (State is null) h.Text(Text); else StateTag.Write(ref h, State, null, Text, Icon);
    }

    /// <summary>The words of a text key with its number in the person's language ("{n}" is replaced), for a cell that is plain text.</summary>
    public static string Words(ref Html h, string key, long n = 0) => h.Plain(key).Replace("{n}", n.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>The state tag of a stack or a container: the base's state for its kind and the words (with the count of "restarted 3 times").</summary>
    public static LiveText Tag(ref Html h, DockerApp.Machine.StackTag tag) =>
        new(Words(ref h, tag.TextKey, tag.Count), tag.Kind switch { "ok" => "ok", "warn" => "warn", "danger" => "blocked", _ => "hidden" }, tag.Icon);
}

/// <summary>
/// The notice "list changed, reload" (base decision 446 sends only values of cells, so a container that came or went is the page's to say): hidden until the stream's event <c>rows</c> carries another number of containers than the page was written
/// with. It takes no room in the page until it shows (fixed), so nothing jumps.
/// </summary>
public sealed class LiveRows(string stream, int containers, string reload) : IComponent
{
    private static readonly Attr DataRows = Attr.Data("rows"), DataStream = Attr.UrlOf("data-stream");

    public void Write(ref Html h)
    {
        h.Use("p/LiveRows.js");
        h.Open(Tag.P); h.Class("live-changed"u8); h.Set(DataRows, containers.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(DataStream, stream); h.Set(Attr.Role, "status");
        h.Open(Tag.A); h.Set(Attr.Href, reload); h.T("live.changed"); h.Close(Tag.A);
        h.Close(Tag.P);
    }
}
