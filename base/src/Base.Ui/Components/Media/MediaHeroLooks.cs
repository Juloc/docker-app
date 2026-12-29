namespace Base.Ui;

/// <summary>
/// How a <see cref="MediaHero"/> is composed. <see cref="Banner"/>: the banner of a start page, and the first details form. <see cref="Wide"/>: the head of a title's own page (the owner's choice, 24 Dec): the picture over the whole head, the words at the left in the middle of the height, the
/// poster raised at the right, as in the banner of Discover (a phone: the picture stays free at the top, the words stand under it on the shade). The back key takes no height, the heart is a round key at the top right, there is one strong key and nothing is pressed to the foot.
/// </summary>
public enum MediaHeroLook { Banner, Wide }

/// <summary>
/// The key that asks for a title or for what is missing of it. After the click it STAYS in its place, pressed in, as wide as it was, and says <paramref name="DoneKey"/> ("Requested"): nothing vanishes and nothing moves (owner, 23 Dec).
/// </summary>
/// <param name="LabelKey">The words of the key ("Request missing").</param>
/// <param name="DoneKey">The words once it was asked for.</param>
/// <param name="Done">It is asked for: the key is no key any more.</param>
public sealed record MediaAsk(string LabelKey, string DoneKey, bool Done)
{
    /// <summary>The door the key posts to; null with <see cref="Href"/> or when it is <see cref="Done"/>.</summary>
    public MediaPost? Post { get; init; }

    /// <summary>In the place of <see cref="Post"/>: a page that asks first (a dialog: for which platform).</summary>
    public string? Href { get; init; }

    /// <summary>Nothing is there yet: this is the head's one strong key.</summary>
    public bool Main { get; init; }

    /// <summary>Other ways to ask (which seasons, take it back): the arrow of the key folds them out; a narrow head has them in "More". Only in a title's own head (<see cref="MediaHeroLook.Wide"/>).</summary>
    public MenuItem[] Ways { get; init; } = [];

    /// <summary>What was asked for is looked for now: the sign of the pressed key is the turning one the state "Searching" has everywhere, in place of the tick.</summary>
    public bool Searching { get; init; }

    internal void Write(ref Html h)
    {
        if (Ways.Length > 0) SplitButton.Joined(ref h, new Key(this), Ways, strong: Main && !Done);
        else WriteKey(ref h);
    }

    private sealed class Key(MediaAsk ask) : IComponent { public void Write(ref Html h) => ask.WriteKey(ref h); }

    private void WriteKey(ref Html h)
    {
        var kind = Main ? ButtonKind.Primary : ButtonKind.Neutral;
        if (Done)
        {
            h.Open(Tag.Span); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); h.Class("title-asked"u8); if (Main) h.Class("main"u8);
            // the key as it was before the click stands unseen in the same place, so it keeps its width
            h.Open(Tag.Span);
            if (Searching) { h.Open(Tag.Span); h.Class("media-state-ic"u8); h.Class("searching"u8); MediaCard.WriteSign(ref h, MediaAvailability.Searching, Ic.Search, null, null); h.Close(Tag.Span); }
            else Icon.WriteSmall(ref h, Ic.Check);
            h.Open(Tag.Span); h.T(DoneKey); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Plus); h.Open(Tag.Span); h.T(LabelKey); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        else if (Href is { } href) new LinkButton(href, LabelKey, kind) { IconName = Ic.Plus, Dialog = true }.Write(ref h);
        else if (Post is { } post) new PostButton(post.Action, LabelKey) { Kind = kind, Mini = false, IconName = Ic.Plus, Fields = post.Fields }.Write(ref h);
        else throw new InvalidOperationException("A key that asks needs " + nameof(Post) + " or " + nameof(Href) + ".");
    }
}

/// <summary>
/// The small quiet sign of a head that another place (AniList) knows the same: a tick and a few words, a warning sign when it does not. The whole sentence and the time are its <paramref name="Hint"/> (on hover, and for a screen reader); it leads to where the two are compared.
/// Words of the page, written escaped.
/// </summary>
public sealed record MediaSync(bool InStep, string Text, string Hint, string Href);

public sealed partial class MediaHero
{
    /// <summary>How the head is composed; <see cref="MediaHeroLook.Banner"/> (the default) is the banner as before.</summary>
    public MediaHeroLook Look { get; init; }

    /// <summary>The heart at the top right of a title's head (not in the banner); null for none.</summary>
    public MediaHeart? Heart { get; init; }

    /// <summary>The key that asks for the title or the missing rest, see <see cref="MediaAsk"/> (not in the banner); null for none.</summary>
    public MediaAsk? Ask { get; init; }

    /// <summary>The sign that another place is in step, after the facts (not in the banner); null for none.</summary>
    public MediaSync? Sync { get; init; }

    /// <summary>Other ways to do what the strong key does (from the start): its arrow folds them out; a narrow head has them in "More" (not in the banner).</summary>
    public MenuItem[] PrimaryWays { get; init; } = [];

    /// <summary>The lines of <see cref="MenuItems"/> stand as keys of their own beside the others where the head is wide, and in "More" where it is not: the same elements, placed by the stylesheet (not in the banner). A browser that cannot show them outside the menu keeps "More".</summary>
    public bool MenuUnfolds { get; init; }

    /// <summary>From this many characters a text may have more than the three lines a head shows, on a phone first.</summary>
    internal const int CutFrom = 110;

    // name and facts, then the keys, then the text: what is pressed comes before what is read; the stylesheet places the three
    private void WriteLook(ref Html h, MediaLoad load)
    {
        h.Use("c/TitleHead.css");
        var bare = Image is null;      // no picture of its own: its ground is the cover, large and soft
        h.Open(Tag.Section); h.Class("title-head"u8); h.Class("wide"u8); if (bare) h.Class("from-cover"u8); if (Poster is null && PosterSign is null) h.Class("no-poster"u8);
        var soft = PosterSources.Length > 0 ? PosterSources[0].Src : Poster;      // the smallest file is enough for what is drawn very soft
        h.Open(Tag.Div); h.Class("title-head-pic"u8); h.Set(Attr.AriaHidden, "true");
        if (Image is not null) MediaPicture.Write(ref h, Image, load, Sources, "100vw", null);
        else if (soft is not null) MediaPicture.Write(ref h, soft, load, [], "100vw", null);
        h.Close(Tag.Div);
        if (Back is not null)
        {
            h.Use("c/MediaBack.js");
            h.Open(Tag.Div); h.Class("title-head-back"u8); h.Open(Tag.BBack);
            new LinkButton(Back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true }.Write(ref h);
            h.Close(Tag.BBack); h.Close(Tag.Div);
        }
        if (Heart is { } heart) { h.Open(Tag.Div); h.Class("title-head-heart"u8); MediaCard.WriteHeartForm(ref h, heart, title); h.Close(Tag.Div); }
        h.Open(Tag.Div); h.Class("title-head-body"u8);
        if (Poster is not null || PosterSign is not null)
        {
            h.Open(Tag.Div); h.Class("title-head-poster"u8); if (SquarePoster) h.Class("square"u8); h.Set(Attr.AriaHidden, "true");
            if (Poster is not null) MediaPicture.Write(ref h, Poster, load == MediaLoad.High ? MediaLoad.Eager : load, PosterSources, "(max-width: 899px) 148px, 272px", PosterSign);
            else MediaPicture.Sign(ref h, PosterSign!);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("title-head-name"u8);
        h.Open(Tag.H2); h.Class("h1"u8); h.Text(title); h.Close(Tag.H2);
        if (Byline is not null) { h.Open(Tag.P); h.Class("title-head-by"u8); h.Text(Byline); h.Close(Tag.P); }
        h.Open(Tag.Div); h.Class("title-head-facts"u8);
        if (Tags.Length > 0) { h.Open(Tag.Div); h.Class("media-tags"u8); WriteFacts(ref h); h.Close(Tag.Div); }
        // "requestable" is what the key says that asks
        if (Availability is not (MediaAvailability.None or MediaAvailability.Requestable)) MediaState.Write(ref h, Availability, AvailabilityPercent, AvailabilityCount);
        if (Sync is { } sync)
        {
            h.Open(Tag.A); h.Class("title-sync"u8); h.Class(sync.InStep ? "ok"u8 : "off"u8); h.Set(Attr.Href, sync.Href); h.Set(Attr.Title, sync.Hint);
            Icon.WriteSmall(ref h, sync.InStep ? Ic.Check : Ic.Alert);
            h.Open(Tag.Span); h.Text(sync.Text); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" (" + sync.Hint + ")"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        WriteKeys(ref h);
        if (text.Length > 0)
        {
            h.Open(Tag.Div); h.Class("title-head-text"u8); if (text.Length >= CutFrom) h.Class("cut"u8);
            h.Open(Tag.P); h.Text(text); h.Close(Tag.P);
            if (text.Length >= CutFrom)
            {
                h.Use("c/TitleHead.js");      // takes "More" away where the three lines hold the whole text
                h.Open(Tag.Details); h.Class("title-head-more"u8);
                h.Open(Tag.Summary);
                h.Open(Tag.Span); h.Class("more"u8); h.T("media.more"); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("less"u8); h.T("media.less"); h.Close(Tag.Span);
                h.Close(Tag.Summary);
                h.Close(Tag.Details);
                h.Open(Tag.BHeadText); h.Close(Tag.BHeadText);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }

    private void WriteKeys(ref Html h)
    {
        var second = Secondary is not null || More.Length > 0 || Actions.Length > 0 || Ask is { Main: false };
        IComponent? main = Primary is not null ? Primary : PrimaryPost;
        MenuItem[] ways = [.. main is null ? [] : PrimaryWays, .. Ask?.Ways ?? []];
        var strong = main is not null || Ask is { Main: true };
        if (Progress is null && !strong && !second && MenuItems.Length == 0) return;
        h.Open(Tag.Div); h.Class("title-head-do"u8);
        if (Progress is { } pr)
        {
            if (pr.Percent < 0 || pr.Percent > 100) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
            h.Open(Tag.Div); h.Class("title-head-progress"u8);
            h.Open(Tag.P); h.Open(Tag.B); h.Text(pr.Title); h.Close(Tag.B); if (pr.Detail is not null) { h.Text(" "); h.Open(Tag.Span); h.Text(pr.Detail); h.Close(Tag.Span); } h.Close(Tag.P);
            new Meter(pr.Percent, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Div);
        }
        if (strong || second || MenuItems.Length > 0)
        {
            var swap = Swap.Open(ref h, SwapParts);
            h.Open(Tag.Div); h.Class("title-head-keys"u8); if (!strong) h.Class("no-main"u8);
            if (main is not null && PrimaryWays.Length > 0) SplitButton.Joined(ref h, main, PrimaryWays, strong: true);
            else if (main is not null) main.Write(ref h);
            else if (Ask is { Main: true } first) first.Write(ref h);
            if (second)
            {
                h.Open(Tag.Div); h.Class("title-head-second"u8);
                if (Ask is { } ask && (!ask.Main || main is not null)) ask.Write(ref h);
                Secondary?.Write(ref h);
                foreach (var b in More) b.Write(ref h);
                foreach (var b in Actions) b.Write(ref h);
                h.Close(Tag.Div);
            }
            if (ways.Length + MenuItems.Length > 0)
            {
                // the panel opens in the top layer, on a phone as a sheet. What an arrow folds out in a wide head is a line here in a narrow one
                h.Open(Tag.Div); h.Class("row-more"u8); if (MenuUnfolds) h.Class("unfold"u8); if (MenuItems.Length == 0) h.Class("only-ways"u8);
                new Menu("media.more", [.. ways, .. MenuItems]) { Kind = ButtonKind.Neutral, AlignStart = true, RowName = title, LineClasses = ways.Length == 0 ? null : [.. ways.Select(_ => "as-way"), .. MenuItems.Select(_ => (string?)null)] }.Write(ref h);
                h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
            if (swap) h.Close(Tag.BSwap);
        }
        h.Close(Tag.Div);
    }
}
