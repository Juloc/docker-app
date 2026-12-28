using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// When a picture of a media part is loaded: <c>Lazy</c> (when it comes near the window; for what stands below), <c>Eager</c> (at once; for what is seen first), <c>High</c> (at once and before the others; for the one large picture of the page) or
/// <c>Low</c> (at once, but after the others; the next slides of a hero).
/// </summary>
public enum MediaLoad { Lazy, Eager, High, Low }

/// <summary>A smaller file of the same picture: its width in pixels and its address (<c>new MediaSource(250, "/cover/7?w=250")</c>). The browser takes the smallest one that is sharp at the size the picture has on this screen.</summary>
public readonly record struct MediaSource(int Width, string Src);

/// <summary>
/// The one way a media part writes a picture: the picture in its box, whose size the stylesheet knows from the first byte, on the calm ground of the box, and <c>&lt;b-picture&gt;</c> (<c>MediaPicture.js</c>), which lets a picture that is still loading
/// fade in. So a cover is never white, and a picture that is there already does not fade. Without a picture the box is a tile with the large sign of the kind (<see cref="Sign"/>); one that cannot be loaded turns into the same tile, so <c>&lt;b-picture&gt;</c> knows the sign.
/// </summary>
internal static class MediaPicture
{
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding"), Priority = Attr.Of("fetchpriority"), SrcSet = Attr.Of("srcset"), DataSign = Attr.Data("sign");

    /// <param name="sign">The icon of the kind, for a picture that cannot be loaded; null for a large ground (a banner), which stays without one.</param>
    /// <param name="room">The value of <c>sizes</c>: how wide the picture is on a phone and on a wide window (<see cref="CardRoom"/>, <see cref="ItemRoom"/>); a lazy picture is measured by the browser itself (<c>auto</c>) where it can.</param>
    public static void Write(ref Html h, string src, MediaLoad load, MediaSource[] sources, string room, string? sign)
    {
        h.Use("c/MediaPicture.css"); h.Use("c/MediaPicture.js");
        h.Open(Tag.Img);
        if (sources.Length > 0) { h.Set(SrcSet, Set(sources)); h.Set(Attr.Sizes, load == MediaLoad.Lazy ? "auto, " + room : room); }       // before src: a browser that reads src first would ask for the large file too
        h.Set(Attr.Src, src); h.Set(Attr.Alt, "");
        if (load == MediaLoad.Lazy) h.Set(Loading, "lazy"); else if (load != MediaLoad.Eager) h.Set(Priority, load == MediaLoad.High ? "high" : "low");
        h.Set(Decoding, "async");
        h.Close(Tag.Img);
        h.Open(Tag.BPicture); if (sign is not null) h.IconAddress(DataSign, h.Icons, sign); h.Close(Tag.BPicture);
    }

    /// <summary>The sign of the kind in the box of a title without a picture.</summary>
    public static void Sign(ref Html h, string icon) { h.Use("c/MediaPicture.css"); Icon.Write(ref h, icon, "pic-sign"); }

    /// <summary>The width of a card of this size (the formulas of the stylesheet, <c>--card-w</c>): a share of the window on a phone, pixels on a wide one. A grid stretches its cards to the right edge.</summary>
    public static string CardRoom(int? size, bool grid)
    {
        if (size is not { } s) return "(max-width: 640px) 46vw, 170px";
        var phone = 0.21 + s * 0.0058;
        if (grid) phone = 0.96 / Math.Max(1, Math.Floor(358 / (343 * Math.Max(0.21, 0.152 + s * 0.00435) + 15)));
        return string.Create(CultureInfo.InvariantCulture, $"(max-width: 640px) {phone * 92:0}vw, {(82 + s * 2.04) * (grid ? 1.12 : 1):0}px");
    }

    /// <summary>The width of the cover of a list row of this size (<c>--item-cover</c>).</summary>
    public static string ItemRoom(int size) => string.Create(CultureInfo.InvariantCulture, $"(max-width: 640px) {34 + size * 0.55:0}px, {36 + size * 0.9:0}px");

    private static string Set(MediaSource[] sources)
    {
        var text = new StringBuilder();
        foreach (var (width, src) in sources)
        {
            if (width is < 1 or > 8192) throw new ArgumentOutOfRangeException(nameof(sources), "The width of a picture is 1 to 8192 pixels.");
            if (string.IsNullOrEmpty(src) || !Html.IsSafeUrl(src) || src.AsSpan().ContainsAny(" ,\t\r\n\f")) throw new ArgumentException("The address of a smaller picture is a normal address without spaces and commas (they part the list).", nameof(sources));
            if (text.Length > 0) text.Append(", ");
            text.Append(src).Append(' ').Append(width.ToString(CultureInfo.InvariantCulture)).Append('w');
        }
        return text.ToString();
    }
}
