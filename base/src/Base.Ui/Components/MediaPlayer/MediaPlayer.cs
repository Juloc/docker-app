namespace Base.Ui;

/// <summary>
/// A video or a sound of THIS server in the browser's own player (decision 884): <c>&lt;video controls preload="metadata" playsinline&gt;</c> or <c>&lt;audio controls preload="metadata"&gt;</c>, with the browser's own controls (no
/// controls of our own, no script) and a "Download" link inside as the fallback for a browser that cannot play it. <c>src</c> is an address checked like every address (<see cref="Html.IsSafeUrl"/>); the file's type is the
/// server's to send (<c>Content-Type</c> with <c>nosniff</c>), and <c>default-src 'self'</c> already lets the page load it from its own origin only. <paramref name="label"/> is plain text (the name of the file) that names the player
/// for a screen reader. The video is at most as wide as its box, as high as its picture, on a dark stage in both themes (<c>MediaPlayer.css</c>).
/// </summary>
public sealed class MediaPlayer : IComponent
{
    private readonly bool _video;
    private readonly string _src, _label;

    private MediaPlayer(bool video, string src, string label)
    {
        if (string.IsNullOrWhiteSpace(src)) throw new ArgumentException("A player needs an address.", nameof(src));
        if (!Html.IsSafeUrl(src)) throw new ArgumentException("The address of a player has a scheme that is not allowed (only relative, http and https).", nameof(src));
        if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("A player has a label.", nameof(label));
        _video = video; _src = src; _label = label;
    }

    /// <summary>A video player for <paramref name="src"/>.</summary>
    public static MediaPlayer Video(string src, string label) => new(true, src, label);

    /// <summary>A sound player for <paramref name="src"/>.</summary>
    public static MediaPlayer Audio(string src, string label) => new(false, src, label);

    public void Write(ref Html h)
    {
        h.Open(_video ? Tag.Video : Tag.Audio); h.Class(_video ? "media-video"u8 : "media-audio"u8);
        h.Flag(Attr.Controls); h.Set(Attr.Preload, "metadata"); if (_video) h.Flag(Attr.Playsinline);
        h.Set(Attr.Src, _src); h.Set(Attr.AriaLabel, _label);
        h.Open(Tag.A); h.Set(Attr.Href, _src); h.Flag(Attr.Download); h.T("common.download"); h.Close(Tag.A);
        h.Close(_video ? Tag.Video : Tag.Audio);
    }
}
