namespace Base.Ui;

/// <summary>One medium of a <see cref="MediaPlace"/>: the key of its name, the page's own address for it, its icon, and whether the page shows it now.</summary>
public readonly record struct MediaChoice(string TextKey, string Href, string IconName, bool Current = false);

/// <summary>
/// Which medium a page shows, on a PHONE (a computer has the media in its side menu): one part for every page with media, in one form (the owner, 23 Dec, out of three). The top bar has two lines, the page's name and under it the medium with its icon ("Library", "Anime"); the whole
/// of it is ONE key that opens a sheet from below with a tile for every medium, a large icon over its name, the chosen one the raised key. The page stays, only the medium changes (each <see cref="MediaChoice.Href"/> is the same page). Call <see cref="Put"/> once.
/// Without script the key is a link to the sheet (<c>:target</c>). It is made of a word, an icon, a key, a tray and a sheet, so a native app draws the same.
/// </summary>
/// <param name="pageKey">The text key of the page's name ("Library"), without the medium.</param>
/// <param name="kinds">Every medium, "All" first; one is <see cref="MediaChoice.Current"/>.</param>
public sealed class MediaPlace(string pageKey, params MediaChoice[] kinds)
{
    private const string SheetId = "media-kinds";

    /// <summary>Puts the key into the phone's bar and the sheet into the page.</summary>
    public void Put(PageBody page)
    {
        page.TopBarSlot(new Written(WriteKey));
        page.Add(new BottomSheet(SheetId, pageKey, Choices));
    }

    /// <summary>What the sheet shows: the tray with every medium.</summary>
    public IComponent Choices => new Written(WriteChoices);

    private void WriteKey(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Use("c/MediaBack.js");        // a page of media is a list a title leads back to
        var now = Array.Find(kinds, k => k.Current) is { TextKey: not null } current ? current : kinds[0];
        h.Open(Tag.A); h.Class("slot-phone"u8); h.Class("media-place"u8); h.Set(Attr.Href, BottomSheet.Opener(SheetId));
        h.Open(Tag.Span); h.Class("media-place-page"u8); h.T(pageKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("media-place-kind"u8);
        Icon.WriteSmall(ref h, now.IconName); h.Open(Tag.Span); h.T(now.TextKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    private void WriteChoices(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Nav); h.Class("media-kinds"u8); h.AttrT(Attr.AriaLabel, "media.kinds");
        foreach (var k in kinds)
        {
            h.Open(Tag.A); h.Set(Attr.Href, k.Href); if (k.Current) h.Set(Attr.AriaCurrent, "page");
            Icon.Write(ref h, k.IconName); h.Open(Tag.Span); h.T(k.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Nav);
    }
}
