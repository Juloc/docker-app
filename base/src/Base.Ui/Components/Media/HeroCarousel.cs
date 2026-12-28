namespace Base.Ui;

/// <summary>
/// Several <see cref="MediaHero"/> slides side by side in a scroller that snaps to a slide (CSS scroll snap): a swipe or the arrow keys on the focused scroller move it, and the arrows and the dots are plain links to <c>#id-n</c>,
/// so every slide is reachable WITHOUT script (PAGE-01). With script (<c>HeroCarousel.js</c>) the arrows go ONE slide on from the current one and round in a circle: the movement always goes the way the arrow points, also from the last slide to the first; a swipe goes round too.
/// The links then scroll the scroller only (the page keeps its place) and the current dot is marked. The movement is smooth only unless the person
/// asked for less motion (<c>prefers-reduced-motion</c>); nothing advances by itself unless <see cref="Seconds"/> is set. One slide has no controls. The controls lie inside the banner: round glass arrows at its sides (from 900 px; a phone swipes and has the dots), the pause button (only with <see cref="Seconds"/>) and the dots in one glass pill at the bottom centre; the current dot is a longer bar that fills while it waits.
/// </summary>
/// <param name="id">The id of the carousel (1 to 40 characters of a-z, 0-9, dash, underscore); the slides are <c>id-1</c>, <c>id-2</c> and so on.</param>
public sealed class HeroCarousel(string id, params MediaHero[] slides) : IComponent
{
    /// <summary>Switch it on with <c>new HeroCarousel(id, slides) { Seconds = 8 }</c>. Seconds on each slide before the next one comes by itself (3 to 60); 0, the default, advances nothing. Only with script and only unless the person prefers less motion: then a pause button shows and the current dot fills while it waits.</summary>
    public int Seconds { get; init; }

    /// <summary>The quiet controls: thin lines for the slides and small white keys, without a plate of glass (decision 1103). False (the default) is the plate of glass.</summary>
    public bool Thin { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (!BottomSheet.IsId(id)) throw new ArgumentException("A carousel id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(id));
        if (slides.Length == 0) throw new ArgumentException("A carousel has at least one slide.", nameof(slides));
        if (Seconds != 0 && Seconds is < 3 or > 60) throw new ArgumentOutOfRangeException(nameof(Seconds), "A slide waits 3 to 60 seconds, or 0 for no advance.");
        var n = slides.Length;
        var keys = Thin ? ButtonKind.Neutral : ButtonKind.Quiet;
        h.Use("c/HeroCarousel.js");
        h.Open(Tag.Section); h.Class("hero-carousel"u8); if (Thin) h.Class("thin"u8);
        if (Seconds > 0 && n > 1) { h.Class("playing"u8); h.Class("hero-s-" + Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)); }      // written as playing from the first byte: the fill starts at the first frame, the script only stops it
        h.Set(Attr.Of("aria-roledescription"), "carousel"); h.AttrT(Attr.AriaLabel, "media.hero.label");
        h.Open(Tag.Ul); h.Class("hero-slides"u8); h.Set(Attr.Tabindex, "0"); h.AttrT(Attr.AriaLabel, "media.hero.label");
        for (var i = 0; i < n; i++)
        {
            h.Open(Tag.Li); h.Set(Attr.Id, id + "-" + (i + 1)); h.Set(Attr.Role, "group"); h.Set(Attr.Of("aria-roledescription"), "slide");
            h.AttrT(Attr.AriaLabel, "media.hero.slide", ("n", (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)), ("m", n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            slides[i].WriteIn(ref h, i == 0 ? MediaLoad.High : MediaLoad.Low);        // the first banner before everything else, the next ones after what is seen
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        if (n > 1)
        {
            // the controls lie INSIDE the banner: the arrows at its sides (wide only), the pause button and the dots in one glass pill at the bottom centre
            h.Open(Tag.Nav); h.Class("hero-controls"u8); h.AttrT(Attr.AriaLabel, "media.hero.label");
            new LinkButton("#" + id + "-" + n, "media.hero.previous", keys) { IconName = Ic.Left, IconOnly = true }.Write(ref h);
            h.Open(Tag.Div); h.Class("hero-pill"u8);
            if (Seconds > 0 && n > 1)
            {
                h.Open(Tag.Button); ButtonLook.Classes(ref h, keys, iconOnly: true, wide: false); h.Class("hero-pause"u8); h.Set(Attr.Type, "button");
                h.AttrT(Attr.AriaLabel, "media.hero.pause"); h.AttrT(Attr.Data("pause"), "media.hero.pause"); h.AttrT(Attr.Data("resume"), "media.hero.resume"); h.Set(Attr.AriaPressed, "false");
                Icon.WriteSmall(ref h, Ic.Pause);
                h.Close(Tag.Button);
            }
            h.Open(Tag.Ol); h.Class("hero-dots"u8);
            for (var i = 1; i <= n; i++)
            {
                h.Open(Tag.Li); h.Open(Tag.A); h.Class("hero-dot"u8); h.Set(Attr.Href, "#" + id + "-" + i); if (i == 1) h.Set(Attr.AriaCurrent, "true"); h.AttrT(Attr.AriaLabel, "media.hero.show", ("n", i.ToString(System.Globalization.CultureInfo.InvariantCulture))); h.Close(Tag.A); h.Close(Tag.Li);
            }
            h.Close(Tag.Ol);
            h.Close(Tag.Div);
            new LinkButton("#" + id + "-2", "media.hero.next", keys) { IconName = Ic.Right, IconOnly = true }.Write(ref h);
            h.Close(Tag.Nav);
        }
        h.Open(Tag.BHero); if (Seconds > 0 && n > 1) h.Set(Attr.Data("seconds"), Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.BHero);
        h.Close(Tag.Section);
    }
}
