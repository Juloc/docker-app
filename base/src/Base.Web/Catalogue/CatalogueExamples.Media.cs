using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The parts of a media app: poster cards, rows, ranks, the banner and the bar of kinds. Example data only (made-up titles, no pictures: the card shows its quiet tile with the kind's icon).</summary>
internal static partial class CatalogueExamples
{
    private static MediaCard[] MediaSample() =>
    [
        new MediaCard("The Long Harbour", "/base/catalog") { Kind = "Series", Year = "2024", Overlay = "S1 E7, 12 min left", Progress = 64, Heart = new MediaHeart("/base/catalog", true), MenuItems = MediaMenu() },
        new MediaCard("Paper Lanterns of the Northern Coast, Part Two", "/base/catalog") { Kind = "Film", Year = "2021", Heart = new MediaHeart("/base/catalog", false) },
        new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Book, Overlay = "Volume 16", OverlayIcon = "book" },
        new MediaCard("Quiet Hours", "/base/catalog") { Kind = "Audiobook", Year = "2023", KindIcon = Ic.Headphones },
        new MediaCard("Signal Fires", "/base/catalog") { Kind = "Game", Year = "2025", KindIcon = Ic.Gamepad },
    ];

    private static MenuItem[] MediaMenu() => [MenuItem.Link(null, "/base/catalog", Ic.Plus, text: "Add to list"), MenuItem.Link(null, "/base/catalog", Ic.Check, text: "Mark as seen")];

    [Example("Media", "Media card", "A poster card as ONE plate: the cover on it as a plate of its own with all four corners round (a little taller than 2:3), an optional foot (one text line with an icon over a soft shade, and a thin bar at the cover's bottom edge), the heart at the top right of the cover (a post button, aria-pressed) with the \"...\" menu under it, under the cover the title on one line, then \"kind · year\" (no kind icon). A liked heart always shows; the heart and the menu of the others show on hover and focus on a wide screen with a mouse, and always on a phone. The title is the card's one link, stretched over the whole card; heart, menu and check box are separate controls. Here: a card with progress and a liked heart, one with a long title (an ellipsis at the end of its one line), one with a check box in select mode, and a plain one. The top ten has its own example. A card has no width of its own: a row gives it one by columns of its width (by the row's own width, so a card stays 150 to 170 px wide: 2.17 under 420 px, then 2.65, 3.15, 4.15 and on up to 8.15 cards of a sideways row, the next one peeking; a grid shows whole cards).", typeof(MediaCard), typeof(MediaHeart))]
    private static IComponent MediaCardExample()
    {
        // show
        var cards = MediaSample();
        return new MediaRow(
            cards[0],
            cards[1],
            new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Book, Overlay = "Volume 16", OverlayIcon = "book", SelectName = "pick", Value = "16", Selecting = true, Selected = true },
            new MediaCard("Signal Fires", "/base/catalog") { Kind = "Game", Year = "2025", KindIcon = Ic.Gamepad });
        // end
    }

    [Example("Media", "Media card with availability", "The availability on the cover: a round tag at the top left, tinted like the kit's badges, with a ring round it (the arc is how much is there): green with a check and a full ring for \"in the library\", amber with a check and the ring at AvailabilityCount (8 of 12) or AvailabilityPercent for partly there (Partial), the accent with an arrow that bobs and the ring at the percent for downloading, blue with a magnifier and a quarter of the ring that turns for searching (Searching), grey with a clock for requested; nothing for a title that is not there; on hover or focus of the card the tag widens into a pill with its words (\"Partly there \u00b7 8 of 12\", \"Downloading \u00b7 40 %\"); no animation under reduced motion and a large plus in the middle of the cover for a requestable title; each is named for a screen reader. The info line under the title: the kind as a word or, with KindAsIcon, as a small icon (the word stays for a screen reader), then the year, the Genre, and the Languages as small flags (LanguageFlag(language, Audio): a flag alone is sound, a flag with the CC mark is subtitles only; at most two; LanguageRegion for en, pt, es and zh): on a narrow card the genre drops out first, whole, then the languages, then the year. The title is one line with an ellipsis and its link has the full title as a tooltip. The mark stands at the top left of the cover, the heart and the menu in one column at the top right, so they never overlap. A title that is there and has a CoverHref (and no progress line) also shows a round play key in the middle of the cover: always on a phone, on hover with a mouse; a requestable title keeps its accent plus.  A card with CoverHref has the two-part form the owner chose: the cover is a link of its own (a tap plays or requests) and the lower part of the plate has the title and \"kind · year · language\", whose title leads to the details. Where the tap changes data (a request), CoverPost = new MediaPost(address, fields) takes the place of CoverHref: the cover is then a submit button of a small post form with the same look (no GET changes data). Heart and menu stay separate controls. The kind icons are book, manga and light novel.", typeof(MediaCard), typeof(MediaAvailability), typeof(MediaPost))]
    private static IComponent MediaAvailabilityExample()
    {
        // show
        return new MediaRow(
            new MediaCard("The Long Harbour", "/base/catalog") { Kind = "Series", KindIcon = Ic.Video, KindAsIcon = true, Year = "2024", Genre = "Drama", Languages = [new LanguageFlag("de"), new LanguageFlag("en", Audio: false)], Availability = MediaAvailability.Have, CoverHref = "/base/catalog", Heart = new MediaHeart("/base/catalog", false) },
            new MediaCard("Paper Lanterns", "/base/catalog") { Kind = "Film", Year = "2021", Genre = "Thriller", Languages = [new LanguageFlag("en")], Availability = MediaAvailability.Downloading, Overlay = "42 %", Progress = 42, CoverHref = "/base/catalog" },
            new MediaCard("Quiet Hours", "/base/catalog") { Kind = "Audiobook", Year = "2023", KindIcon = Ic.Headphones, Availability = MediaAvailability.Requested, CoverHref = "/base/catalog" },
            new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Manga, Availability = MediaAvailability.Requestable, CoverPost = new MediaPost("/base/catalog", ("title", "Volume 16")), CoverKey = "media.cover.request" },
            new MediaCard("The Lamp Keeper", "/base/catalog") { Kind = "Light novel", Year = "2022", KindIcon = Ic.Novel, Availability = MediaAvailability.Missing },
            new MediaCard("Quiet Pages", "/base/catalog") { Kind = "Book", Year = "2020", KindIcon = Ic.Book, Availability = MediaAvailability.Have },
            new MediaCard("Signal Fires", "/base/catalog") { Kind = "Game", Year = "2025", KindIcon = Ic.Gamepad, Availability = MediaAvailability.Partial, AvailabilityCount = (8, 12), CoverHref = "/base/catalog", Progress = 30, Overlay = "Part 2" },
            new MediaCard("Night Ferry", "/base/catalog") { Kind = "Series", Year = "2022", Availability = MediaAvailability.Downloading, AvailabilityPercent = 45 },
            new MediaCard("Lost Reel", "/base/catalog") { Kind = "Film", Year = "2019", Availability = MediaAvailability.Searching });
        // end
    }

    [Example("Media", "Media item", "The list view of media: every title its own plate (the kit's raised surface, \"--s2\" between them) with the cover at the left (72 px, 56 on a phone), the main column and the actions at the right. Main column: the title (the one link, stretched over the plate), the info line (the kind as a word or, with KindAsIcon, a small icon, then the year, the genre and at the end the star with the rating), the description Text (two lines with an ellipsis; none on a phone), the tags (the availability as a tinted tag with its ring and its WORD, the Languages as flags in a quiet tag, each of Facts as a quiet grey tag) and, in a line of its own under them, the progress (ProgressText and a flat 4 px bar of at most 280 px, so the tags never move it). Rank puts a big digit in front. Actions: Primary (a LinkButton, an icon only on a phone) or, where the tap changes data, PrimaryPost (a MediaPost with PrimaryPostKey and PrimaryPostIcon: the same key as a submit button), Heart (the kit's quiet round key) and the MenuItems; on a phone they stand under the main column in one row. MediaItemList has the head of a row (Title, AllHref) without arrows, so a page in list view can show every shelf as its first four items. Words of the data are escaped.", typeof(MediaItem), typeof(MediaItemList), typeof(MediaPost))]
    private static IComponent MediaItemExample()
    {
        // show
        return new MediaItemList(
            new MediaItem("The Long Harbour", "/base/catalog") { Rank = 1, Kind = "Series", KindIcon = Ic.Video, KindAsIcon = true, Year = "2024", Genre = "Drama", Rating = "7.9", Text = "A ferry line, one winter and the people who keep it running. New episodes every Friday.",
                Availability = MediaAvailability.Have, Languages = [new LanguageFlag("de"), new LanguageFlag("en", Audio: false)], Facts = ["24 episodes", "1080p"], Progress = 40, ProgressText = "S1 \u00b7 E5 \u00b7 11 min left",
                Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" }, Heart = new MediaHeart("/base/catalog", true), MenuItems = MediaMenu() },
            new MediaItem("Paper Lanterns", "/base/catalog") { Rank = 2, Kind = "Film", Year = "2021", Genre = "Thriller", Rating = "7.1", Availability = MediaAvailability.Downloading, AvailabilityPercent = 40, Facts = ["118 min"], Heart = new MediaHeart("/base/catalog", false) },
            new MediaItem("Quiet Hours", "/base/catalog") { Kind = "Audiobook", Year = "2023", Availability = MediaAvailability.Searching, Primary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral) },
            new MediaItem("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", Availability = MediaAvailability.Requestable, PrimaryPost = new MediaPost("/base/catalog", ("title", "Volume 16")), PrimaryPostKey = "catalog.media.request", PrimaryPostIcon = Ic.Plus, Heart = new MediaHeart("/base/catalog", false) }) { Title = "Continue watching", AllHref = "/base/catalog" };
        // end
    }

    [Example("Media", "Media card with a notebook cover", "The same card with Shape = MediaShape.Notebook: the picture is 3:4 (a notebook's cover) instead of the poster's 2:3; everything else is the card's (plate, menu, heart, rank, availability). The picture is the cover the app sends as Image (here none, so the quiet tile shows); the title is one line, the Kind line under it is a quiet second line (a subject), the \"...\" menu stands at the top right of the cover.", typeof(MediaCard), typeof(MediaShape))]
    private static IComponent MediaNotebookExample()
    {
        // show
        return new MediaRow(
            new MediaCard("Lernen und Gedächtnis", "/base/catalog") { Shape = MediaShape.Notebook, Kind = "Pädagogik", KindIcon = Ic.Book, MenuItems = MediaMenu() },
            new MediaCard("Bruchrechnung", "/base/catalog") { Shape = MediaShape.Notebook, Kind = "Mathe", KindIcon = Ic.Book, MenuItems = MediaMenu() },
            new MediaCard("Entwicklungsphasen", "/base/catalog") { Shape = MediaShape.Notebook, Kind = "Pädagogik", KindIcon = Ic.Book, MenuItems = MediaMenu() }) { Title = "Zuletzt" };
        // end
    }

    [Example("Media", "Media row", "A title (22 px), at the right the link \"See all\" and, with script, two round arrow buttons that scroll the row by a page (without script they are not shown and the row scrolls by hand), and a row of cards: the cards are ONE row that scrolls sideways at every width (the kit's swipe, with its soft edge); a category never becomes two rows. With Wrap = true the same cards wrap into a grid with the same gaps (a full list page). With Size (1 small to 7 large, from the page's ?size=N, see the list bar's view panel) the row sets the card width by a class per step instead of the row's own columns (the second row here is step 2).", typeof(MediaRow))]
    private static IComponent MediaRowExample()
    {
        // show
        var cards = MediaSample();
        return new El(Tag.Div,
            new MediaRow(cards[0], cards[1], cards[2], cards[3], cards[4]) { Title = "Continue watching", AllHref = "/base/catalog" },
            new MediaRow(cards[0], cards[1], cards[2], cards[3], cards[4]) { Title = "All series", Wrap = true },
            new MediaRow(cards[0], cards[1], cards[2], cards[3], cards[4]) { Title = "Small cards", Size = 2 }).Class("stack");
        // end
    }

    [Example("Media", "Top ten row", "A MediaRow of cards with Rank: each item is a pair, a big digit in the accent's tint at the start and a full card (cover, title, kind line, menu) beside it with the digit behind the card's lower part; the digit of a 10 is smaller. The pairs scroll sideways like any row (1.7 pairs on a phone, 5 on a wide screen). The two-column RankList stays for a list page.", typeof(MediaRow), typeof(MediaCard))]
    private static IComponent MediaTopTenExample()
    {
        // show
        return new MediaRow(
            new MediaCard("The Long Harbour", "/base/catalog") { Kind = "Series", Year = "2024", Rank = 1, CoverHref = "/base/catalog", MenuItems = MediaMenu() },
            new MediaCard("Paper Lanterns of the Northern Coast, Part Two", "/base/catalog") { Kind = "Film", Year = "2021", Rank = 2, CoverHref = "/base/catalog" },
            new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Book, Rank = 9, CoverHref = "/base/catalog" },
            new MediaCard("Quiet Hours", "/base/catalog") { Kind = "Audiobook", Year = "2023", KindIcon = Ic.Headphones, Rank = 10, CoverHref = "/base/catalog" }) { Title = "Top 10 today" };
        // end
    }

    [Example("Media", "Top ten list", "Numbered lines: the large rank number, a small poster, the title (the line's one link) and kind with year. An ordered list, so a screen reader says the number; two columns from 900 px.", typeof(RankList), typeof(RankItem))]
    private static IComponent MediaRankListExample()
    {
        // show
        return new RankList(null, new RankItem("The Long Harbour", "/base/catalog", Kind: "Series", Year: "2024"),
            new RankItem("Paper Lanterns", "/base/catalog", Kind: "Film", Year: "2021"),
            new RankItem("Volume 16", "/base/catalog", Kind: "Manga", Year: "2019", KindIcon: Ic.Book),
            new RankItem("Quiet Hours", "/base/catalog", Kind: "Audiobook", Year: "2023", KindIcon: Ic.Headphones),
            new RankItem("Signal Fires", "/base/catalog", Kind: "Game", Year: "2025", KindIcon: Ic.Gamepad)) { Title = "Top 10 today" };
        // end
    }

    [Example("Media", "Media hero", "The banner of a page: the kit's card with title, a short text and buttons (the first the main one, the others secondary). With Image the picture is the background behind the words, darkened by the kit's cover scrim so the words stay legible in both schemes; without it the banner is the plain card. Here the first has a picture (the example uses the app's icon), the second none. The start page's look: Compact (a lower banner, the title in at most two lines), Rating and Facts (one line, the star first), Poster (the cover at the right, turned a little and raised; at the top right on a phone) and an empty text (no paragraph). The details page's head (the first banner here): a banner that is not compact has a strong scrim under the text column and, with Back, a glass pill with the arrow and the word \"Back\" inside at the top left. With Poster the cover stands at the LEFT, upright and large (wide); Tags are small glass pills instead of the facts line (a MediaTag may have a Lead text and an icon, \"AniList\" star \"7.9\", or a coloured Dot, \"Available 16 of 24\"); Progress is the block inside the banner above the buttons (a bold line, a quiet one, a thin bar); the buttons are glass keys and the first, the main one, the accent. On a phone it has no poster and is lower, the main button has the full width and the others stand two to a row.", typeof(MediaHero), typeof(MediaTag), typeof(MediaDot), typeof(MediaHeroProgress))]
    private static IComponent MediaHeroExample()
    {
        // show
        return new El(Tag.Div,
            new MediaHero("The Long Harbour", "A ferry line, one winter and the people who keep it running. New episodes every Friday.")
        {
            Image = "/icon.svg", Back = "/base/catalog", Poster = "/icon.svg",
            Tags = [new MediaTag("Anime"), new MediaTag("2026"), new MediaTag("24 episodes"), new MediaTag("7.9", Lead: "AniList", IconName: Ic.Star, Href: "/base/catalog"), new MediaTag("Available 16 of 24", Dot: MediaDot.Ok)],
            Progress = new MediaHeroProgress("4 of 24 episodes seen", "Next: S1 E5 \"Thaw\" \u00b7 15 min left", 17),
            Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" },
            Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral),
            More = [new LinkButton("/base/catalog", "catalog.media.preview", ButtonKind.Quiet)],
        },
            new MediaHero("Paper Lanterns of the Northern Coast", "")
            {
                Image = "/icon.svg", Compact = true, Poster = "/icon.svg", Rating = "7.9", Facts = ["Anime", "2026", "Action"],
                Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" },
                Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral),
            }).Class("stack");
        // end
    }

    [Example("Media", "Media list bar", "The bar of a media list page: ONE row on a wide bar (from 720 px): a wide search pill with its icon in the middle of its height, the list tabs as one segmented track (the kit's capsule; a tab may carry a small icon, here Trending and Top 100), the filter button (a funnel; its address opens a FilterSheet; FilterCount shows a number), the sort as ONE button (sort icon, the current field, a chevron) whose menu opens below it: \"Sort by\" and the fields as a list with a tick at the current one (SortFields), the direction as a quiet arrow key without a plate, and the view button (View): it opens a small panel under it with two large keys \"Tiles\" and \"List\" (links) and the size of the cards as a slider of 7 steps (a field of the bar's form, sent with the small \"Apply\" button or the search's Enter, so it works without script; the page reads ?size=N with MediaView.ReadSize and gives it to MediaRow.Size, which sets the card width by a class per step). A narrow bar has two rows at most: the tabs (the track scrolls sideways), then the buttons, the search behind a round key at their start (a link to the field, which opens over the full width without script). A GET form, every control but the search is a link; a control without its property is not written.", typeof(MediaListBar), typeof(MediaSortField), typeof(MediaView), typeof(MediaViewMode))]
    private static IComponent MediaListBarExample()
    {
        // show
        return new MediaListBar("/base/catalog", "catalog.media.tabs",
            new NavLink("/base/catalog", "catalog.media.tab.for_you", true), new NavLink("/base/catalog", "catalog.media.tab.trending", false, Ic.Activity), new NavLink("/base/catalog", "catalog.media.tab.top", false, Ic.Star), new NavLink("/base/catalog", "catalog.media.tab.new"))
        {
            FilterHref = FilterSheet.Opener("catalog-media-filter"), FilterCount = 2,
            SortFields = [new MediaSortField("catalog.media.sort.rating", "/base/catalog", true), new MediaSortField("catalog.media.sort.year", "/base/catalog"), new MediaSortField("catalog.media.sort.title", "/base/catalog")],
            DirectionHref = "/base/catalog", View = new MediaView(MediaViewMode.Tiles, 4, "/base/catalog", "/base/catalog"),
        };
        // end
    }

    [Example("Media", "Phone top bar switch", "A small dropdown for the phone's top bar: a page puts it into the bar's slot (PageBody.TopBarSlot(new MediaSwitch(...))) and the bar reads \"icon, All v\"; the menu opens below it with the media as links (the current one ticked). It is drawn on a phone only (class slot-phone), and a page whose slot holds only this has no empty first row on a computer. Opt-in with the rest of the phone frame: MediaListBar.TopBarSearch = true makes the shell's search icon in the top bar open the bar's search (the key in the buttons' row is gone, so Filter and View show their words), and Place.PhoneBar = true on the places an app wants in the phone's bottom bar adds a last key \"More\" that opens the whole menu as a sheet. An app that sets none of them has the frame as before.", typeof(MediaSwitch))]
    private static IComponent MediaSwitchExample()
    {
        // show
        return new MediaSwitch("All",
            MenuItem.Link(null, "/base/catalog", current: true, text: "All"), MenuItem.Link(null, "/base/catalog", text: "Films"), MenuItem.Link(null, "/base/catalog", text: "Series"), MenuItem.Link(null, "/base/catalog", text: "Anime"));
        // end
    }

    [Example("Media", "Media kind bar", "The five kinds of media with icons as the kit's capsule: the current one is the white key on the set-in track, on a phone the bar scrolls sideways.", typeof(MediaKindBar), typeof(MediaKind))]
    private static IComponent MediaKindBarExample()
    {
        // show
        return new MediaKindBar(MediaKind.Read, ["/base/catalog", "/base/catalog", "/base/catalog", "/base/catalog", "/base/catalog"]);
        // end
    }

    [Example("Media", "Episode card", "One episode as a line of the kit's list row: the still as the lead, \"S1 · F7 · title\" as the name, length and air date as the second line, the state as a badge (new, seen, missing) and, for a started episode, the kit's meter under them. A row with a play address is one link (it says \"Play\" or \"Resume 12:30\" under the facts); a missing episode leads nowhere. Put the rows in a RowList.", typeof(EpisodeCard), typeof(EpisodeState))]
    private static IComponent EpisodeCardExample()
    {
        // show
        return new Card(null,
            new RowList(
                new EpisodeCard("S1 · F6", "The Ice Road") { Facts = "42 min · 5 Jan 2024", State = EpisodeState.Seen, PlayHref = "/base/catalog" },
                new EpisodeCard("S1 · F7", "A Very Long Title for the Seventh Evening on the Northern Coast") { Facts = "47 min · 12 Jan 2024", Progress = 64, ResumeAt = "30:12", PlayHref = "/base/catalog" },
                new EpisodeCard("S1 · F8", "Thaw") { Facts = "44 min · 19 Jan 2024", PlayHref = "/base/catalog" },
                new EpisodeCard("S1 · F9", "Open Water") { Facts = "45 min · 26 Jan 2024", State = EpisodeState.Missing }));
        // end
    }

    [Example("Media", "Episode grid", "The tile form of the episodes in a grid: 3 to a row on a wide screen, 2 from 600 px, 1 on a phone. Each tile has the still (16:9) at the left, \"S1 \u00b7 F7 \u00b7 title\" on one line (an ellipsis when it is long; the one link when there is a PlayHref), the length under it and at the right a round tick key (SeenPost, a post button, aria-pressed; filled in the accent while seen). The current episode (HereText) has an accent outline, its words in the accent and a thin bar on the still. The list form (EpisodeCard in a RowList) stays for other pages.", typeof(EpisodeGrid), typeof(EpisodeSeen))]
    private static IComponent EpisodeGridExample()
    {
        // show
        var seen = new EpisodeSeen("/base/catalog");
        return new EpisodeGrid(
            new EpisodeCard("S1 \u00b7 F4", "The Ice Road") { Facts = "24 min", State = EpisodeState.Seen, PlayHref = "/base/catalog", SeenPost = seen },
            new EpisodeCard("S1 \u00b7 F5", "A Very Long Title for the Fifth Evening on the Northern Coast") { Facts = "24 min", HereText = "You were here \u00b7 15 min left", Progress = 38, PlayHref = "/base/catalog", SeenPost = seen },
            new EpisodeCard("S1 \u00b7 F6", "Thaw") { Facts = "24 min", PlayHref = "/base/catalog", SeenPost = seen },
            new EpisodeCard("S1 \u00b7 F7", "Open Water") { Facts = "24 min", State = EpisodeState.Missing, SeenPost = seen });
        // end
    }

    [Example("Media", "Continue reading", "The way back to what a person was in the middle of, as a line of the kit's list row: the poster as the lead, the title, the unit (\"Volume 16\", \"S3 · F1\"), the kit's meter, the one link \"Continue\" and the kit's small menu. The row itself is no link, so the menu is a separate control.", typeof(ContinueReading))]
    private static IComponent ContinueReadingExample()
    {
        // show
        return new Card(null,
            new RowList(
                new ContinueReading("Paper Lanterns of the Northern Coast", "/base/catalog") { Unit = "Volume 16", Progress = 38, MenuItems = MediaMenu() },
                new ContinueReading("The Long Harbour", "/base/catalog") { Unit = "S3 · F1", Progress = 12, KindIcon = Ic.Video, MenuItems = MediaMenu() },
                new ContinueReading("Quiet Hours", "/base/catalog") { Unit = "Chapter 4", KindIcon = Ic.Headphones }));
        // end
    }

    [Example("Media", "Media preview", "The preview of a work: backdrop, title, facts in one line, a short text, the trailer on another site (https only, new tab) and the page's actions. It is the content only: Panel() puts it in the kit's side panel (docked at the right on a wide screen, a full sheet on a phone) and Sheet(id) in the kit's bottom sheet, opened by a link to #id. Both work without script. Shown here: the panel held in its box, and a link that opens the sheet.", typeof(MediaPreview))]
    private static IComponent MediaPreviewExample()
    {
        // show
        var preview = new MediaPreview("The Long Harbour", "A ferry line, one winter and the people who keep it running. New episodes every Friday.")
        {
            Facts = ["Series", "2024", "3 seasons"],
            TrailerHref = "https://example.com/trailer",
            Actions = [new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" }, new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral)],
        };
        return new El(Tag.Div,
            preview.Panel("/base/catalog", held: true),
            new LinkButton(BottomSheet.Opener("media-preview-sheet"), "catalog.media.preview", ButtonKind.Tonal),
            preview.Sheet("media-preview-sheet")).Class("stack");
        // end
    }

    [Example("Media", "Hero carousel", "Several media heroes side by side in a scroller that snaps to a slide: a swipe or the arrow keys on the focused scroller move it, and the arrows and dots are plain links to the slides, so every slide is reachable without script. With script they scroll the scroller only and the current dot is marked. Smooth only when the person has not asked for less motion; nothing advances by itself unless Seconds is set (here 8; switch it on with Seconds, 3 to 60): then, with script and unless the person asked for less motion, the next slide comes after that time, a pause button shows in the pill beside the dots and the current dot fills while it waits. The controls lie inside the banner: round glass arrows at its sides (from 900 px) and the pause button with the dots in one glass pill at the bottom centre. Without Seconds nothing advances and no pause button is written.", typeof(HeroCarousel))]
    private static IComponent HeroCarouselExample()
    {
        // show
        return new HeroCarousel("catalog-hero",
            new MediaHero("The Long Harbour", "A ferry line, one winter and the people who keep it running.") { Image = "/icon.svg", Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" }, Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral) },
            new MediaHero("Paper Lanterns", "Two sisters carry the lights of a festival along a coast that is slowly leaving them.") { Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" } },
            new MediaHero("Signal Fires", "A small game about keeping a chain of beacons alight through one long night.") { Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral) }) { Seconds = 8 };
        // end
    }

    [Example("Media", "App shelf", "A shelf of a store (AppShelf): a set-in well with a title, a quiet note and the number of apps, the apps as raised rows in as many columns as fit. Each row has the app's picture (ImageHref, a path of this server; without it the first letter), its name as the link to its page (the whole plate opens it), one line, few tags and ONE key above the link. On a phone only the rows are raised.", typeof(AppShelf), typeof(ShelfApp))]
    private static IComponent AppShelfExample()
    {
        // show
        return new AppShelf("Family apps", [
            new ShelfApp("Lantern", "/base/catalog") { ImageHref = "/base/app-icons/to-do.svg", Line = "Lists and reminders for the whole house", Tags = [Badge.OfText("Update 2.3")], Action = new LinkButton("/base/catalog", "catalog.media.details") { Mini = true } },
            new ShelfApp("Harbour", "/base/catalog") { ImageHref = "/base/app-icons/calendar.svg", Line = "Dates and birthdays in one view", Action = new LinkButton("/base/catalog", "catalog.media.details") { Mini = true } },
            new ShelfApp("Quill", "/base/catalog") { Line = "A notebook without a picture of its own", Tags = [Badge.OfText("New")], Action = new LinkButton("/base/catalog", "catalog.media.details") { Mini = true } }]) { Note = "One sign-in, one look" };
        // end
    }

    [Example("Media", "App shelf large", "The same shelf with Large: cards with a picture of the app at work on top (Preview, 16:10, a path of this server; the tags lie on it) and the row under it. An app without a preview shows its own picture on a plain ground. All cards of a grid row have one height.", typeof(AppShelf), typeof(ShelfApp))]
    private static IComponent AppShelfLargeExample()
    {
        // show
        return new AppShelf("Family apps", [
            new ShelfApp("Lantern", "/base/catalog") { ImageHref = "/base/app-icons/to-do.svg", Preview = "/icon.svg", Line = "Lists and reminders for the whole house", Tags = [Badge.OfText("Update 2.3")], Action = new LinkButton("/base/catalog", "catalog.media.details") { Mini = true } },
            new ShelfApp("Harbour", "/base/catalog") { ImageHref = "/base/app-icons/calendar.svg", Line = "Dates and birthdays in one view, with the tasks of the day beside them", Action = new LinkButton("/base/catalog", "catalog.media.details") { Mini = true } }]) { Large = true };
        // end
    }

    [Example("Media", "App pictures", "The pictures of an app on its page (AppGallery): large, 16:10, side by side in a well that is swiped, scrolled or, with the focus on it, moved with the arrow keys; each opens in full in a new tab. At most 12, each a path of this server with a caption.", typeof(AppGallery))]
    private static IComponent AppGalleryExample()
    {
        // show
        return new AppGallery([("/icon.svg", "Lantern, the lists"), ("/base/app-icons/to-do.svg", "Lantern, one list"), ("/base/app-icons/calendar.svg", "Lantern, the week")]);
        // end
    }

    [Example("Media", "Media hero with a shot", "The banner of an app (MediaHero with Shot and Tone): the ground runs from one of the eight category colours (Tone 0 to 7) into a dark shade of it and the picture (Shot, a path of this server) stands at the right as a window, cut at the right and bottom edge. On a phone the picture lies dimmed behind the words like Image. It works inside a HeroCarousel. Shot and Tone come together, and not with Image.", typeof(MediaHero))]
    private static IComponent MediaHeroShotExample()
    {
        // show
        return new El(Tag.Div,
            new MediaHero("Lantern reads whole sentences now", "Write when and how often, and it becomes a date with a repeat.") { Shot = "/icon.svg", Tone = 0, Primary = new LinkButton("/base/catalog", "catalog.media.details", true) },
            new MediaHero("Plan your rooms in 3D", "Draw the plan, furnish it and walk through.") { Shot = "/icon.svg", Tone = 5, Primary = new LinkButton("/base/catalog", "catalog.media.details", true) }).Class("stack");
        // end
    }
}
