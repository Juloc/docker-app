namespace Base.Ui;

/// <summary>
/// The size of the titles of a page as ONE slider from 0 to 100 that stands on its own, beside a switch or over a list (the view panel of a <see cref="MediaListBar"/> has the same one inside). It acts while it is dragged through one property that the cards, the rows and,
/// for <see cref="ForEpisodes"/>, the episodes read; on release the size is kept in the cookie of this device and, with <see cref="SaveTo"/>, posted to the app (<c>MediaView.js</c>). Without script it is not drawn: there is nothing it could do.
/// The page reads the size (<see cref="MediaView.SizeOf"/>, <see cref="EpisodeSizeOf"/>) and gives the same number here and to the rows or the grid, so nothing moves after loading.
/// </summary>
/// <param name="size">The size the titles have now, 0 to 100.</param>
public sealed class MediaSizer(int size) : IComponent
{
    /// <summary>The cookie of this device that keeps the size of the episodes, apart from the covers': wide pictures want another one.</summary>
    public const string EpisodeCookie = "episode_zoom";

    /// <summary>The name of the size of the episodes in the post to <see cref="SaveTo"/>.</summary>
    public const string EpisodeField = "episodes";

    private static readonly Attr DataCookie = Attr.Data("cookie"), DataOld = Attr.Data("old"), DataAction = Attr.Data("action"), DataTokenName = Attr.Data("token-name"), DataToken = Attr.Data("token");

    private bool _episodes;

    /// <summary>The slider of the episodes of a title (<see cref="EpisodeGrid.Size"/>), with a cookie of its own.</summary>
    public static MediaSizer ForEpisodes(int size, string? saveTo = null) => new(size) { _episodes = true, SaveTo = saveTo };

    /// <summary>Opt-in: the address of the app (a path of this server) that keeps the size with the account, as <see cref="MediaView.SaveTo"/>; the field is <see cref="MediaView.SizeField"/> or <see cref="EpisodeField"/>.</summary>
    public string? SaveTo { get; init; }

    /// <summary>The size of the episodes on this device; null when nobody has chosen one here (the page then takes what the app kept with the account, else <see cref="MediaView.Default"/>).</summary>
    public static int? EpisodeSizeOf(PageContext c) => int.TryParse(c.Request.Cookies[EpisodeCookie], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var size) && size <= 100 ? size : null;

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        Begin(ref h, _episodes ? EpisodeCookie : MediaView.SizeCookie, SaveTo, own: true, episodes: _episodes);
        Slider(ref h, size, _episodes ? EpisodeField : MediaView.SizeField, id: null);
        h.Close(Tag.BViewSize);
    }

    internal static void Begin(ref Html h, string cookie, string? saveTo, bool own, bool episodes)
    {
        h.Use("c/MediaView.js"); h.Use("kit.js");
        if (saveTo is not null && !Base.Service.RequestChecks.IsLocalPath(saveTo)) throw new ArgumentException("SaveTo is a path of this server.", nameof(saveTo));
        h.Open(Tag.BViewSize); if (own) h.Class("media-sizer"u8); h.Set(DataCookie, cookie);
        if (episodes) h.Set(Attr.Data("of"), "episodes"); else h.Set(DataOld, MediaView.OldSizeField);
        if (saveTo is not null && h.FormToken is { } token) { h.Set(DataAction, saveTo); h.Set(DataTokenName, Base.Service.RequestChecks.TokenField); h.Set(DataToken, token); }
    }

    internal static void Slider(ref Html h, int size, string field, string? id)
    {
        MediaView.CheckSize(size, nameof(size));
        h.Open(Tag.Div); h.Class("media-view-size"u8);
        Icon.WriteSmall(ref h, Ic.Grid, "media-view-small");
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, size); if (id is not null) h.Set(Attr.Id, id); else h.AttrT(Attr.AriaLabel, "media.view.size"); h.Set(Attr.Type, "range"); h.Set(Attr.NameOf, field);
        h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Step, "1"); h.Set(Attr.Value, size.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        Icon.WriteSmall(ref h, Ic.Image, "media-view-large");
        h.Close(Tag.Div);
    }
}
