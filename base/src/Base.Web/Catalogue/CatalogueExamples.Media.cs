using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The parts of a media app: poster cards, rows, ranks, the banner and the bar of kinds. Example data only (made-up titles, no pictures: the card shows its quiet tile with the kind's icon).</summary>
internal static partial class CatalogueExamples
{
    private static MediaCard[] MediaSample() =>
    [
        new MediaCard("The Long Harbour", "/base/catalog") { Kind = "Series", Year = "2024", Overlay = "S1 E7, 12 min left", Progress = 64, Heart = new MediaHeart("/base/catalog", true), MenuItems = MediaMenu() },
        new MediaCard("Paper Lanterns of the Northern Coast, Part Two", "/base/catalog") { Kind = "Film", Year = "2021", Heart = new MediaHeart("/base/catalog", false) },
        new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Manga, Overlay = "Volume 16", OverlayIcon = "book" },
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
            new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Manga, Overlay = "Volume 16", OverlayIcon = "book", SelectName = "pick", Value = "16", Selecting = true, Selected = true },
            new MediaCard("Signal Fires", "/base/catalog") { Kind = "Game", Year = "2025", KindIcon = Ic.Gamepad });
        // end
    }

    [Example("Media", "Media card with availability", "The availability on the cover: a round sign at the top left that grows and shrinks with the cover: a fresh green disc with a tick for \"available\" (Have), a warm orange-yellow disc with a ring at AvailabilityCount (8 of 12) or AvailabilityPercent for partly there (Partial), the accent with an arrow that bobs and a ring at the percent for downloading, blue with a magnifier and a quarter of a ring that turns for searching (Searching), quiet with a clock for requested; nothing for a title that is not there; on hover or focus of the card the sign widens into a pill with its words (\"Available\", \"8 / 12\", \"Downloading \u00b7 40 %\"); no animation under reduced motion and a large plus in the middle of the cover for a requestable title; each is named for a screen reader. The info line under the title: the kind as a word or, with KindAsIcon, as a small icon (the word stays for a screen reader), then the year, the Genre, and the Languages as small flags (LanguageFlag(language, Audio): a flag alone is sound, a flag with the CC mark is subtitles only; at most two; LanguageRegion for en, pt, es and zh): on a narrow card the genre drops out first, whole, then the languages, then the year. The title is one line with an ellipsis and its link has the full title as a tooltip. The mark stands at the top left of the cover, the heart and the menu in one column at the top right, so they never overlap. A title that is there and has a CoverHref (and no progress line) also shows a round play key in the middle of the cover: always on a phone, on hover with a mouse; a requestable title keeps its accent plus.  A card with CoverHref has the two-part form the owner chose: the cover is a link of its own (a tap plays or requests) and the lower part of the plate has the title and \"kind · year · language\", whose title leads to the details. Where the tap changes data (a request), CoverPost = new MediaPost(address, fields) takes the place of CoverHref: the cover is then a submit button of a small post form with the same look (no GET changes data). Heart and menu stay separate controls. The kind icons are book, manga and light novel.", typeof(MediaCard), typeof(MediaAvailability), typeof(MediaPost))]
    private static IComponent MediaAvailabilityExample()
    {
        // show
        return new MediaRow(
            new MediaCard("The Long Harbour", "/base/catalog") { Kind = "Series", KindIcon = Ic.Tv, KindAsIcon = true, Year = "2024", Genre = "Drama", Languages = [new LanguageFlag("de"), new LanguageFlag("en", Audio: false)], Availability = MediaAvailability.Have, CoverHref = "/base/catalog", Heart = new MediaHeart("/base/catalog", false) },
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

    [Example("Media", "Media card in a calendar", "Corners = true: the key of the cover and the heart in its lower corners, always there. Slim = true: the compact form for a day of a week, with When beside a small cover. Started = true: a title begun, with ProgressText.", typeof(MediaCard))]
    private static IComponent MediaCalendarCardExample()
    {
        // show
        MediaCard Card(string title, MediaAvailability state, bool slim) => new(title, "/base/catalog") { Slim = slim, Corners = !slim, When = "17:30", Kind = "Series", KindIcon = Ic.Tv, KindAsIcon = true, Year = "S2 \u00b7 E5", Availability = state, CoverHref = "/base/catalog", Heart = new MediaHeart("/base/catalog", true) };
        return new El(Tag.Div,
            new MediaRow(Card("The Long Harbour", MediaAvailability.Have, false), new MediaCard("Night Ferry", "/base/catalog") { Started = true, Progress = 62, ProgressText = "12 min", CoverHref = "/base/catalog" }) { Title = "Today" },
            new MediaRow(Card("The Long Harbour", MediaAvailability.Have, true), Card("Paper Lanterns", MediaAvailability.Upcoming, true)) { Title = "A day of the week", Wrap = true }).Class("stack");
        // end
    }

    [Example("Media", "Media item", "The list view of media, calm: every title its own plate (the kit's raised surface) with the cover, the title (the one link, stretched over the plate), ONE line of plain facts (the kind as a word or, with KindAsIcon, a small icon, the year, the genre, the star with the rating, then Facts: the length or the number of episodes; no pills; when it is narrow the last facts drop out whole, then the genre ends in \"...\"), the description Text (up to two lines, fewer in small rows, none on a phone) and, only when it is started (Progress above 0), a thin bar with ProgressText. At the right the columns are as wide in every row: the availability (\"Available\" green, \"6 / 12\" orange-yellow, everything else quiet words with a sign), the Languages as flags, then the keys, all of one kind with icon and word: the main action, Primary (a LinkButton) or, where the tap changes data, PrimaryPost (a MediaPost with PrimaryPostKey and PrimaryPostIcon), and the heart, under each other in a high row, beside each other in a low one, round with the icon alone in a narrow list; MenuItems adds a \"...\". A press anywhere but on a key opens the title. On a phone the availability and the flags stand under the facts. Rank puts a big digit in front. The size of the whole list is MediaItemList.Size (0 to 100, the slider of the bar's view panel). MediaItemList has the head of a row (Title, AllHref) without arrows, so a page in list view can show every shelf as its first four items. A whole page of the media parts is at /base/catalog/media (?view=list for this view).", typeof(MediaItem), typeof(MediaItemList), typeof(MediaPost))]
    private static IComponent MediaItemExample()
    {
        // show
        return new MediaItemList(
            new MediaItem("The Long Harbour", "/base/catalog") { Rank = 1, Kind = "Series", KindIcon = Ic.Tv, KindAsIcon = true, Year = "2024", Genre = "Drama", Rating = "7.9", Text = "A ferry line, one winter and the people who keep it running. New episodes every Friday.",
                Availability = MediaAvailability.Have, Languages = [new LanguageFlag("de"), new LanguageFlag("en", Audio: false)], Facts = ["24 episodes"], Progress = 40, ProgressText = "S1 \u00b7 E5 \u00b7 11 min left",
                Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" }, Heart = new MediaHeart("/base/catalog", true), MenuItems = MediaMenu() },
            new MediaItem("Paper Lanterns", "/base/catalog") { Rank = 2, Kind = "Film", KindAsIcon = true, Year = "2021", Genre = "Thriller", Rating = "7.1", Text = "Two sisters carry the lights of a festival along a coast that is slowly leaving them.", Availability = MediaAvailability.Downloading, AvailabilityPercent = 40, Facts = ["118 min"], Heart = new MediaHeart("/base/catalog", false) },
            new MediaItem("Quiet Hours", "/base/catalog") { Rank = 3, Kind = "Audiobook", KindIcon = Ic.Headphones, KindAsIcon = true, Year = "2023", Genre = "Essay", Text = "A night nurse writes down what a hospital sounds like when nobody is speaking.", Availability = MediaAvailability.Partial, AvailabilityCount = (6, 12), Languages = [new LanguageFlag("en")], Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" } },
            new MediaItem("Volume 16", "/base/catalog") { Rank = 4, Kind = "Manga", KindIcon = Ic.Manga, KindAsIcon = true, Year = "2019", Genre = "Sport", Text = "A swimmer who is afraid of the deep end trains for the longest race of the year.", Availability = MediaAvailability.Requestable, PrimaryPost = new MediaPost("/base/catalog", ("title", "Volume 16")), PrimaryPostKey = "catalog.media.request", PrimaryPostIcon = Ic.Plus, Heart = new MediaHeart("/base/catalog", false) }) { Title = "Continue watching", AllHref = "/base/catalog" };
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

    [Example("Media", "Media card with a square cover", "The same card with Shape = MediaShape.Square: the picture is 1:1 (an album's or audiobook's cover), in a row and in a grid (MediaRow with Wrap); everything else is the card's.", typeof(MediaCard), typeof(MediaShape))]
    private static IComponent MediaSquareExample()
    {
        // show
        return new MediaRow(
            new MediaCard("Night Ferry", "/base/catalog") { Shape = MediaShape.Square, Image = "/icon.svg", Kind = "Album", Year = "2024", MenuItems = MediaMenu() },
            new MediaCard("Paper Lanterns", "/base/catalog") { Shape = MediaShape.Square, Image = "/icon.svg", Kind = "Audiobook", Year = "2021", Heart = new MediaHeart("/base/catalog", false) },
            new MediaCard("Quiet Hours", "/base/catalog") { Shape = MediaShape.Square, Kind = "Album", KindIcon = Ic.Music, MenuItems = MediaMenu() }) { Title = "Recently added", Wrap = true };
        // end
    }

    [Example("Media", "Media card of a title the library lacks", "Dimmed = true shows the picture alone at 55 percent (the quiet tile's icon too); the keys and tags on it stay full. The look alone says nothing to a screen reader: the Kind line or the availability names the lack. The last card is the usual one, for comparison.", typeof(MediaCard))]
    private static IComponent MediaDimmedExample()
    {
        // show
        return new MediaRow(
            new MediaCard("Volume 16", "/base/catalog") { Dimmed = true, Image = "/icon.svg", Kind = "Not in the library", Availability = MediaAvailability.Requestable, MenuItems = MediaMenu() },
            new MediaCard("Volume 17", "/base/catalog") { Dimmed = true, Shape = MediaShape.Square, Image = "/icon.svg", Kind = "Requested", Availability = MediaAvailability.Requested, Heart = new MediaHeart("/base/catalog", true) },
            new MediaCard("Volume 15", "/base/catalog") { Image = "/icon.svg", Kind = "Manga", Availability = MediaAvailability.Have, CoverHref = "/base/catalog" }) { Title = "All volumes" };
        // end
    }

    [Example("Media", "Media row", "A title (22 px), at the right the link \"See all\" and, with script, two round arrow buttons that scroll the row by a page (without script they are not shown and the row scrolls by hand), and a row of cards: the cards are ONE row that scrolls sideways at every width (the kit's swipe, with its soft edge); a category never becomes two rows. With Wrap = true the same cards wrap into a grid with the same gaps (a full list page). With Size (0 small to 100 large, the number MediaView.SizeOf gives, see the list bar's view panel) the card width follows that number instead of the row's own columns (the last row here has 15), and the slider changes it live. A picture stands on a calm ground until it is there and then fades in: a cover is never white. EagerFirst = 7 loads the pictures of the first cards at once (a row that is seen when the page opens), the others when they come near; a card may say it itself (Load), and Sources = [new(250, ...), new(500, ...)] offers smaller files, so a small card loads a small one.", typeof(MediaRow))]
    private static IComponent MediaRowExample()
    {
        // show
        var cards = MediaSample();
        return new El(Tag.Div,
            new MediaRow(cards[0], cards[1], cards[2], cards[3], cards[4]) { Title = "Continue watching", AllHref = "/base/catalog" },
            new MediaRow(cards[0], cards[1], cards[2], cards[3], cards[4]) { Title = "All series", Wrap = true },
            new MediaRow(cards[0], cards[1], cards[2], cards[3], cards[4]) { Title = "Small cards", Size = 15 }).Class("stack");
        // end
    }

    [Example("Media", "Top ten row", "A MediaRow of cards with Rank: each item is a pair, a very large digit in the accent (about two thirds as high as the cover, with a light outline) at the start and a full card (cover, title, kind line, menu) that covers a part of it; it grows with the cards, and a 10 has a wider pair. The pairs scroll sideways like any row (1.7 pairs on a phone, 5 on a wide screen, or by Size). The two-column RankList stays for a list page.", typeof(MediaRow), typeof(MediaCard))]
    private static IComponent MediaTopTenExample()
    {
        // show
        return new MediaRow(
            new MediaCard("The Long Harbour", "/base/catalog") { Kind = "Series", Year = "2024", Rank = 1, CoverHref = "/base/catalog", MenuItems = MediaMenu() },
            new MediaCard("Paper Lanterns of the Northern Coast, Part Two", "/base/catalog") { Kind = "Film", Year = "2021", Rank = 2, CoverHref = "/base/catalog" },
            new MediaCard("Volume 16", "/base/catalog") { Kind = "Manga", Year = "2019", KindIcon = Ic.Manga, Rank = 4, CoverHref = "/base/catalog" },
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

    [Example("Media", "Media hero", "The banner of a page: the kit's card with title, a short text and buttons (the first the main one, the others secondary). With Image the picture is the background behind the words, darkened by the kit's cover scrim so the words stay legible in both schemes; without it the banner is the plain card. Here the first has a picture (the example uses the app's icon), the second none. The start page's look: Compact (a lower banner, the title in at most two lines), Rating and Facts (one line, the star first), a description of up to three lines (two on a phone), Poster (the cover at the right, turned a little and raised; at the top right on a phone). The details page's head (the first banner here): a banner that is not compact has a strong scrim under the text column and, with Back, a white 3D pill with the arrow and the word \"Back\" inside at the top left. With Poster the cover stands at the LEFT, upright and large (wide); Tags are the facts as plain words in one line (a MediaTag may have a Lead text and an icon, \"AniList\" star \"7.9\", and may be a link) and Availability stands at their end as in a list row; Progress is the block inside the banner above the buttons (a bold line, a quiet one, a thin bar); the buttons are the kit's own keys (white 3D, no glass), the first, the main one, in the accent; PrimaryPost is a main button that posts, Actions mixes links and buttons that post. On a phone it has no poster and is lower, the main button has the full width and the others stand two to a row; with ShortOnPhone a long text shows four lines and a \"More\" key opens the rest.", typeof(MediaHero), typeof(MediaTag), typeof(MediaDot), typeof(MediaHeroProgress))]
    private static IComponent MediaHeroExample()
    {
        // show
        return new El(Tag.Div,
            new MediaHero("The Long Harbour", "A ferry line, one winter and the people who keep it running. The captain counts the days to spring, the cook counts the passengers, and the boy at the rail counts the lights of the coast. New episodes every Friday.")
        {
            Image = "/icon.svg", Back = "/base/catalog", Poster = "/icon.svg", ShortOnPhone = true,
            Tags = [new MediaTag("Anime"), new MediaTag("2026"), new MediaTag("24 episodes"), new MediaTag("7.9", Lead: "AniList", IconName: Ic.Star, Href: "/base/catalog"), new MediaTag("English")], Availability = MediaAvailability.Partial, AvailabilityCount = (16, 24),
            Progress = new MediaHeroProgress("4 of 24 episodes seen", "Next: S1 E5 \"Thaw\" \u00b7 15 min left", 17),
            Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" },
            Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral),
            More = [new LinkButton("/base/catalog", "catalog.media.preview", ButtonKind.Quiet)],
        },
            new MediaHero("Paper Lanterns of the Northern Coast", "Two sisters carry the lights of a festival along a coast that is slowly leaving them. Every lantern holds a name, and one of the names is still alive.")
            {
                Image = "/icon.svg", Compact = true, Poster = "/icon.svg", Rating = "7.9", Facts = ["Anime", "2026", "Action"],
                Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" },
                Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral),
            }).Class("stack");
        // end
    }

    [Example("Records and totals", "Season with a switch", "FoldCard.Middle for a list of cards opened one after another: a PostSwitch as the Lead, the chevron exactly in the middle, the keys at the right; under the name a Meter and MediaNotes (a state in the page's own words, with the sign and colour it has on a cover, no plate). A narrow card has the switch, the chevron and the keys as round keys in its first line. The key beside it is a PostSwitch with Key = true.", typeof(PostSwitch), typeof(MediaNote), typeof(FoldCard))]
    private static IComponent SeasonCardExample()
    {
        // show
        return new El(Tag.Div,
            new FoldCard("catalog.p7a.fold.title", new El(Tag.P, new T("catalog.p7a.fold.text")).Class("muted"))
            {
                Middle = true, Lead = new PostSwitch("/base/catalog", true, "table.active"),
                Sub = [new Meter(17, 19) { Inline = true, InlineSize = MeterSize.Short, LabelKey = "catalog.p7a.fold.sub", Text = "17 / 19", Tone = "warn" }, new MediaNote(MediaAvailability.Missing, "2 missing"), new MediaNote(MediaAvailability.Upcoming, "4 to come")],
                Values = new Text("19 GB"), Actions = [new LinkButton("/base/catalog", "catalog.p7a.fold.action", ButtonKind.Neutral) { IconName = Ic.Right, Mini = true, PhoneRound = true }],
            },
            new PostSwitch("/base/catalog", false, "table.active") { Key = true }).Class("stack");
        // end
    }

    [Example("Media", "Media list bar", "The bar of a media list page: ONE row on a wide bar (from 720 px): a wide search pill with its icon in the middle of its height, the list tabs as one segmented track (the kit's capsule; a tab may carry a small icon, here Trending and Top 100), the filter button (a funnel; its address opens a FilterSheet; FilterCount shows a number), the sort as ONE button (sort icon, the current field, a chevron) whose menu opens below it: \"Sort by\" and the fields as a list with a tick at the current one (SortFields), the direction as a quiet arrow key without a plate, and the view button (View): it opens a small panel under it with two large keys \"Tiles\" and \"List\" (links) and the size of the cards as ONE slider from 0 to 100: it acts live on every card and row of the page and is kept in a cookie of this device, so the server writes the next page with it (MediaView.SizeOf gives the number for the view, MediaRow.Size and MediaItemList.Size; the addresses size=1 to 7 of before are understood); with SaveTo = \"/address\" the size is also posted to the app, which may keep it with the account. Without script it is a field of the bar's form with the small \"Apply\" button. A narrow bar has two rows at most: the tabs (the track scrolls sideways), then the buttons, the search behind a round key at their start (a link to the field, which opens over the full width without script). A GET form, every control but the search is a link; a control without its property is not written.", typeof(MediaListBar), typeof(MediaSortField), typeof(MediaView), typeof(MediaViewMode))]
    private static IComponent MediaListBarExample()
    {
        // show
        return new MediaListBar("/base/catalog", "catalog.media.tabs",
            new NavLink("/base/catalog", "catalog.media.tab.for_you", true), new NavLink("/base/catalog", "catalog.media.tab.trending", false, Ic.Activity), new NavLink("/base/catalog", "catalog.media.tab.top", false, Ic.Star), new NavLink("/base/catalog", "catalog.media.tab.new"))
        {
            FilterHref = FilterSheet.Opener("catalog-media-filter"), FilterCount = 2,
            SortFields = [new MediaSortField("catalog.media.sort.rating", "/base/catalog", true), new MediaSortField("catalog.media.sort.year", "/base/catalog"), new MediaSortField("catalog.media.sort.title", "/base/catalog")],
            DirectionHref = "/base/catalog", View = new MediaView(MediaViewMode.Tiles, 40, "/base/catalog", "/base/catalog"),
        };
        // end
    }

    [Example("Media", "Size of the titles", "MediaSizer: the size of what a page shows as one slider from 0 to 100 that stands on its own, beside a switch or over a list; the view panel of a MediaListBar has the same one inside. It acts while it is dragged and is kept in a cookie of this device when it is let go, with SaveTo also with the account. ForEpisodes is the slider of an EpisodeGrid with Size, with a cookie of its own. Without script it is not shown.", typeof(MediaSizer))]
    private static IComponent MediaSizerExample()
    {
        // show
        var cards = MediaSample();
        return new El(Tag.Div, new MediaSizer(40), new MediaRow(cards[0], cards[1], cards[2], cards[3]) { Title = "Continue watching", Wrap = true, Size = 40 }).Class("stack");
        // end
    }

    [Example("Media", "Phone top bar switch", "A small dropdown for the phone's top bar: a page puts it into the bar's slot (PageBody.TopBarSlot(new MediaSwitch(...))) and the bar reads \"icon, All v\"; the menu opens below it with the media as links (the current one ticked). It is drawn on a phone only (class slot-phone), and a page whose slot holds only this has no empty first row on a computer. Opt-in with the rest of the phone frame: MediaPlace says more (the page and its medium) and is what a page with media uses; Place.PhoneBar = true on the places an app wants in the phone's bottom bar adds a last key \"More\" that opens the whole menu as a sheet. An app that sets none of them has the frame as before.", typeof(MediaSwitch))]
    private static IComponent MediaSwitchExample()
    {
        // show
        return new MediaSwitch("All",
            MenuItem.Link(null, "/base/catalog", current: true, text: "All"), MenuItem.Link(null, "/base/catalog", text: "Films"), MenuItem.Link(null, "/base/catalog", text: "Series"), MenuItem.Link(null, "/base/catalog", text: "Anime"));
        // end
    }

    [Example("Media", "Which medium a page shows, on a phone", "MediaPlace: the phone's top bar says the page's name and under it the medium with its icon, ONE key that opens a sheet with every medium as a large icon over its name (shown here: what stands in the sheet, one set-in tray, the chosen one the raised key). The page stays, only the medium changes. A page calls Put(page) once.", typeof(MediaPlace), typeof(MediaChoice))]
    private static IComponent MediaPlaceExample()
    {
        // show
        return new MediaPlace("catalog.title", new MediaChoice("catalog.media.tab.for_you", "/base/catalog", Ic.Grid), new MediaChoice("catalog.media.tab.trending", "/base/catalog", Ic.Film, true), new MediaChoice("catalog.media.tab.top", "/base/catalog", Ic.Tv)).Choices;
        // end
    }

    [Example("Media", "Page of a long list", "ListPages: a list goes on by itself, and \"Page 2 of 4\" (an action of the page: in the pill of a computer, in the dots of a phone) opens this sheet to go to another place of it: the range shown, one bar with the arrows and the number to type, and how many entries a page has. Links and a GET form, no script.", typeof(ListPages))]
    private static IComponent ListPagesExample()
    {
        // show
        var pages = new ListPages(2, 50, 183, (page, size) => "/base/catalog?page=" + page + "&size=" + size) { Path = "/base/catalog" };
        return new El(Tag.Div, pages.Action, pages).Class("stack");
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

    [Example("Media", "Episode grid", "The tile form of the episodes in a grid. Layout Tiles (the default): a large still (16:9) on top, four to six to a row on a computer, 2 on a phone; under it number and title, length and air date (Aired) and two lines of what it is about (Summary). Layout List: the still (220 px) at the left, three lines of it, 1 to a row at every width. Poster: upright covers (volumes, books). A started episode has its bar over the whole width under the picture, in a row in the column of the words; the current one (HereText) says so in the accent. A seen one is quiet: a dimmed picture with a small tick. SeenPost gives the labelled keys Seen and Up to here, drawn while the pointer or the focus is in the tile; on a touch screen the words lead to SheetHref instead, a page with the same actions. EpisodeHead holds the season and the view above a long list. The list form (EpisodeCard in a RowList) stays for other pages.", typeof(EpisodeGrid), typeof(EpisodeSeen), typeof(EpisodeHead), typeof(EpisodeWord))]
    private static IComponent EpisodeGridExample()
    {
        // show
        var seen = new EpisodeSeen("/base/catalog") { UpTo = true };
        const string about = "The ferry stays in the harbour for a night, and somebody on board knows more about the lights than he says.";
        var grid = new EpisodeGrid(
            new EpisodeCard("4", "The Ice Road") { Facts = "24 min", Aired = "5 Jan 2024", Summary = about, State = EpisodeState.Seen, PlayHref = "/base/catalog", SeenPost = seen },
            new EpisodeCard("5", "A Very Long Title for the Fifth Evening on the Northern Coast") { HereText = "15 min left", Aired = "12 Jan 2024", Summary = about, Progress = 38, PlayHref = "/base/catalog", SeenPost = seen },
            new EpisodeCard("6", "Thaw") { Facts = "24 min", Aired = "19 Jan 2024", Summary = about, PlayHref = "/base/catalog", SeenPost = seen },
            new EpisodeCard("7", "Open Water") { Facts = "24 min", Aired = "26 Jan 2024", State = EpisodeState.Missing }) { Size = 57 };
        return new El(Tag.Div,
            new EpisodeHead(new Chips("catalog.title", new Chip("/base/catalog", null, true, Text: "Season 1"), new Chip("/base/catalog", null, false, Text: "Season 2")), null) { Sizer = MediaSizer.ForEpisodes(57) }, grid).Class("stack");
        // end
    }

    [Example("Media", "Title head", "The head of a title's own page (MediaHero.Look Wide): the picture is the head. There is one strong key; the key that asks stays after the click and says so (Ask); PrimaryWays and Ask.Ways fold out of the arrow of their key, and with MenuUnfolds the lines of its last menu stand as keys where the head is wide; a small sign says that another place is in step (Sync).", typeof(MediaHero))]
    private static IComponent TitleHeadExample()
    {
        // show
        MediaHero Head(bool asked) => new("The Long Harbour", "A ferry line, one winter and the people who keep it running.")
        {
            Look = MediaHeroLook.Wide, Image = "/icon.svg", Poster = "/icon.svg", Back = "/base/catalog", Heart = new MediaHeart("/base/catalog", false),
            Tags = [new MediaTag("Anime"), new MediaTag("2026"), new MediaTag("7.9", Lead: "AniList", IconName: Ic.Star)], Availability = MediaAvailability.Partial, AvailabilityCount = (16, 24),
            Sync = new MediaSync(true, "In step with AniList", "Last compared: today 17:37", "/base/catalog"),
            Progress = new MediaHeroProgress("4 of 24 episodes seen", "Next: S1 E5 \"Thaw\"", 17), Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" },
            PrimaryWays = [MenuItem.Link("catalog.media.play", "/base/catalog", Ic.SkipBack)],
            Ask = new MediaAsk("catalog.media.details", "catalog.media.preview", asked) { Post = new MediaPost("/base/catalog"), Searching = asked, Ways = [MenuItem.Link("catalog.media.details", "/base/catalog", Ic.Clipboard)] }, MenuItems = MediaMenu(), MenuUnfolds = true,
        };
        return new El(Tag.Div, Head(false), Head(true)).Class("stack");
        // end
    }

    [Example("Media", "Title tabs", "The body of a details page: TabPanel, tabs that are joined to what they show (the chosen tab is the notch of ONE set-in tray, the others are words beside it; links, so the choice lives in the address; with a Name the panel changes in place), under it SeasonTabs, a plate for each season with how far the person is: the sign and \"Seen\", \"3 / 12\" with a thin bar, \"New\"; more than eight become small numbered plates; a small sign says what is there of the season (Availability). Then the slim rows of an album or of chapters (EpisodeLayout.Rows, two columns where there is room) with the menu each row and tile may have (MenuItems). Facts with Cells is one calm block of small names over their values, MediaCredits the people of a work.", typeof(TabPanel), typeof(SeasonTabs), typeof(SeasonTab), typeof(MediaCredits), typeof(MediaCredit))]
    private static IComponent TitleTabsExample()
    {
        // show
        var heard = new EpisodeSeen("/base/catalog") { Word = EpisodeWord.Heard };
        MenuItem[] lines = [MenuItem.Link("catalog.media.play", "/base/catalog", "play"), MenuItem.Submit(EpisodeSeen.TextKey(EpisodeWord.Heard), EpisodeSeen.Field, "true", Ic.Check)];
        return new TabPanel(new Tabs("catalog.media.tabs", new NavLink("/base/catalog", "catalog.media.tab.for_you", true), new NavLink("/base/catalog", "catalog.media.tab.new"), new NavLink("/base/catalog", "catalog.media.tab.top")),
            new EpisodeHead(null, null) { Seasons = new SeasonTabs("catalog.title", new SeasonTab("/base/catalog", "Season 1", false, 12, 12) { Availability = MediaAvailability.Have }, new SeasonTab("/base/catalog", "Season 2", true, 3, 12) { Availability = MediaAvailability.Partial }, new SeasonTab("/base/catalog", "Season 3", false, 0, 12) { Availability = MediaAvailability.Requested }) },
            new EpisodeGrid(
                new EpisodeCard("1", "The Ice Road") { Number = "1", Id = "track-1", Facts = "3:41", State = EpisodeState.Seen, PlayHref = "/base/catalog", SeenPost = heard, MenuItems = lines },
                new EpisodeCard("2", "Thaw") { Number = "2", Id = "track-2", Facts = "4:05", HereText = "2 min left", Progress = 48, PlayHref = "/base/catalog", SeenPost = heard, MenuItems = lines },
                new EpisodeCard("3", "Open Water") { Number = "3", Facts = "2:58", State = EpisodeState.Missing }) { Layout = EpisodeLayout.Rows },
            new Card("catalog.title", new Facts(("catalog.title", new Text("6 Apr 2024")), ("catalog.title", new Text("Drama, Mystery"))) { Cells = true }),
            new Card("catalog.title", new MediaCredits(new MediaCredit("Ada Morland", "Director"), new MediaCredit("Henk Vesterby", "The captain"))));
        // end
    }

    [Example("Media", "Heart key", "The heart of a title or a song as a key of its own, for a row an app writes: the same small post form a card and a song have, so the page's one script answers it in place.", typeof(HeartKey))]
    private static IComponent HeartKeyExample()
    {
        // show
        return new El(Tag.Div, new HeartKey(new MediaHeart("/base/catalog", false), "Low Tide"), new HeartKey(new MediaHeart("/base/catalog", true), "Night Ferry")).Class("cluster");
        // end
    }

    [Example("Media", "Title panels", "What stands under the head of a title, inside a TabPanel: PanelPart (a heading with a link or a switch at its right), PanelCols (a wide column and a narrower one, one under the other when there is no room; Level closes both in one line), FactGroups (facts in groups with an icon: plates over the width, or one sheet beside other parts), MediaPeople (large round faces with the crew as lines; OneRow for a look at the first ones), TakeCard in a TakeGrid (an edition, a version, a platform: cover, facts, how far, ONE key), TrackList (the tracks of an album as slim rows).", typeof(PanelPart), typeof(PanelCols), typeof(FactGroups), typeof(FactGroup), typeof(RatingValue), typeof(MediaPeople), typeof(PeopleGroup), typeof(TakeCard), typeof(TakeGrid), typeof(PanelCard), typeof(PanelHead), typeof(PersonHead), typeof(NextEpisodes), typeof(TrackList), typeof(Track))]
    private static IComponent TitlePanelsExample()
    {
        // show
        var facts = new FactGroups(
            new FactGroup(Ic.Calendar, "catalog.title", ("catalog.title", new Text("6 Apr 2024")), ("catalog.media.details", new Text("25 episodes"))),
            new FactGroup(Ic.Star, "catalog.media.details", ("catalog.title", new RatingValue("7.9", "AniList")), ("catalog.media.details", new Text("Drama, Mystery"))));
        var people = new MediaPeople(new PeopleGroup("catalog.title", Ic.Users, new MediaCredit("Ada Morland", "The captain"), new MediaCredit("Henk Vesterby", "The boy at the rail"), new MediaCredit("Mira Tolsund", "The cook")));
        return new TabPanel(null,
            new PanelPart("catalog.title", new TakeGrid(
                new TakeCard("E-book") { Sub = new Text("English"), Lines = [(Ic.List, new Text("24 chapters"))], Availability = MediaAvailability.Have, Progress = 32, ProgressText = "32 % read", Current = true, Key = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = Ic.Book } },
                new TakeCard("Audiobook") { KindIcon = Ic.Headphones, Sub = new Text("English"), Lines = [(Ic.Clock, new Text("9 h 25 min"))], Availability = MediaAvailability.Have, Key = new LinkButton("/base/catalog", "catalog.media.play", ButtonKind.Neutral) { IconName = Ic.Headphones } })) { MoreHref = "/base/catalog" },
            new PanelCols([new PanelCard(people)], [facts]) { Level = true },
            new PanelPart("catalog.media.details", new TrackList(new Track("1", "Low Tide", "/base/catalog", "2:41") { Play = new MediaPost("/base/catalog", ("start", "1")) }, new Track("2", "Night Ferry", "/base/catalog", "3:15") { Current = true }, new Track("3", "Beacon", null, null) { Note = "not available" })));
        // end
    }

    [Example("Media", "Volume shelf", "The volumes of a manga as covers or (List) as rows. A press opens a volume in place: its panel, with its keys and its chapters, stands right under its row of covers and a small point leads to its cover; a second press closes it. The choice lives in the address.", typeof(VolumeShelf), typeof(Volume))]
    private static IComponent VolumeShelfExample()
    {
        // show
        return new VolumeShelf(
            new Volume("Volume 1", "/base/catalog") { State = EpisodeState.Seen, Note = "5 chapters" },
            new Volume("Volume 2", "/base/catalog") { Open = true, Progress = 45, HereText = "45 % read", Panel =
            [
                new PanelHead("Volume 2 \u00b7 The Boy Without a Shadow", "12 Jun 2021", "Jon loses his shadow and gains a voice nobody else hears.", new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = Ic.Book }) { Progress = ("45 % read", 45) },
                new EpisodeGrid(new EpisodeCard("6", "Voices") { Number = "6", State = EpisodeState.Seen, PlayHref = "/base/catalog" }, new EpisodeCard("7", "The Bet") { Number = "7", HereText = "25 %", PlayHref = "/base/catalog" }) { Layout = EpisodeLayout.Rows },
            ] },
            new Volume("Volume 3", "/base/catalog") { State = EpisodeState.Missing, Note = "still to come" });
        // end
    }

    [Example("Media", "Own entry", "What a person says of a title and how an account elsewhere agrees: SyncLine (in step, on its way, needs the person), SyncTable (two places line by line), OwnTiles with OwnTile, OwnValue and PressRow (a choice where a press counts at once), FormStepper (a number with its two keys), FormPick (the same choice as a field that is saved with a key), InviteCard (one invitation while something is not connected).", typeof(SyncLine), typeof(SyncTable), typeof(SyncRow), typeof(OwnTiles), typeof(OwnTile), typeof(OwnValue), typeof(PressRow), typeof(FormStepper), typeof(FormPick), typeof(InviteCard))]
    private static IComponent OwnEntryExample()
    {
        // show
        return new El(Tag.Div,
            new SyncLine(SyncMood.InStep, new Text("Both are at the same place"), new Text("2 hours ago")) { Slim = true },
            new OwnTiles(
                new OwnTile(Ic.Check, "catalog.title", new OwnValue("14", "of 25", (14, 25)), new Form("/base/catalog", new FormStepper("n", "catalog.title", FormState.Empty, 0, 25, 14) { After = "of 25" })),
                new OwnTile(Ic.Star, "catalog.media.details", new OwnValue("8", "of 10"), new Form("/base/catalog", new PressRow("score", "catalog.title", "8", [("7", "7"), ("8", "8"), ("9", "9")]) { Narrow = true }))),
            new SyncTable("Here", "There", new SyncRow("catalog.title", "15 of 25", "14 of 25", false), new SyncRow("catalog.media.details", "Watching", "Watching", true)),
            new Form("/base/catalog", new FormPick("status", "catalog.title", FormState.Empty, [("now", "Watching"), ("later", "Planned"), ("done", "Done")], "now")),
            new InviteCard(Ic.Link, "catalog.title", "catalog.media.details", new LinkButton("/base/catalog", "catalog.media.play", true))).Class("stack");
        // end
    }

    [Example("Media", "Entry fields", "A short entry as the editor of a list has it (decision 1039): EntryLayout puts the short fields (EntryGrid), the note, the scores, the lists (EntryChecks) and the foot (EntryFoot) in level rows, on a very wide screen with the note in the middle, on a phone in one column. ScoreField is a number one types and a slider one pulls; inside a ScoreSet the scores give their average to the total until the person sets it.", typeof(EntryLayout), typeof(EntryGrid), typeof(ScoreSet), typeof(ScoreField), typeof(EntryChecks), typeof(EntryFoot))]
    private static IComponent EntryFieldsExample()
    {
        // show
        ScoreField Score(string name, decimal? score) => new("entry-" + name, "", FormState.Empty, 10, 0.1m, score) { Label = name, Pull = 0.5m };
        return new PanelCard(new Form("/base/catalog", new ScoreSet(new EntryLayout(
            new EntryGrid(new FormSelect("entry-status", "catalog.title", FormState.Empty, [new Choice("now", "", Text: "Watching"), new Choice("done", "", Text: "Done")], "now"),
                new ScoreField("entry-total", "catalog.media.details", FormState.Empty, 10, 0.1m, 8.2m) { OwnName = "entry-own" }, new FormStepper("entry-n", "catalog.title", FormState.Empty, 0, 25, 14)),
            new FormControl("entry-note", "catalog.media.details", FormState.Empty, ControlKind.Multiline, 200),
            new EntryGrid(Score("Story", 8), Score("Characters", 7.5m), Score("Pictures", null), Score("Fun", 9)) { Columns = 4 },
            new EntryChecks("catalog.title", new FormCheck("entry-list", "", FormState.Empty, true) { PlainLabel = "With friends" }),
            new EntryFoot(new Text("Every change is saved at once."), Button.Neutral("catalog.media.details", Ic.Trash))))));
        // end
    }

    [Example("Media", "Continue reading", "The way back to what a person was in the middle of, as a line of the kit's list row: the poster as the lead, the title, the unit (\"Volume 16\", \"S3 · F1\"), the kit's meter, the one link \"Continue\" and the kit's small menu. The row itself is no link, so the menu is a separate control.", typeof(ContinueReading))]
    private static IComponent ContinueReadingExample()
    {
        // show
        return new Card(null,
            new RowList(
                new ContinueReading("Paper Lanterns of the Northern Coast", "/base/catalog") { Unit = "Volume 16", Progress = 38, MenuItems = MediaMenu() },
                new ContinueReading("The Long Harbour", "/base/catalog") { Unit = "S3 · F1", Progress = 12, KindIcon = Ic.Tv, MenuItems = MediaMenu() },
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

    [Example("Media", "Hero carousel", "Several media heroes side by side in a scroller that snaps to a slide: a swipe or the arrow keys on the focused scroller move it, and the arrows and dots are plain links to the slides, so every slide is reachable without script. With script the arrows go one slide on from the current one and round in a circle, the way they point, also from the last slide to the first; they scroll the scroller only and the current dot is marked. Smooth only when the person has not asked for less motion; nothing advances by itself unless Seconds is set (here 8; switch it on with Seconds, 3 to 60): then, with script and unless the person asked for less motion, the next slide comes after that time, a pause button shows in the pill beside the dots and the current dot fills while it waits. The controls lie inside the banner: round glass arrows at its sides (from 900 px) and the pause button with the dots in one glass pill at the bottom centre. Without Seconds nothing advances and no pause button is written.", typeof(HeroCarousel))]
    private static IComponent HeroCarouselExample()
    {
        // show
        return new HeroCarousel("catalog-hero",
            new MediaHero("The Long Harbour", "A ferry line, one winter and the people who keep it running.") { Image = "/icon.svg", Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" }, Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral) },
            new MediaHero("Paper Lanterns", "Two sisters carry the lights of a festival along a coast that is slowly leaving them.") { Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" } },
            new MediaHero("Signal Fires", "A small game about keeping a chain of beacons alight through one long night.") { Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral) }) { Seconds = 8, Thin = true };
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

    [Example("Media", "App shelf in one column", "The same shelf as a list to read down: OneColumn (one row below the other at every width) and Menus (every row ends in its own \"⋮\"; no place is held for a key). The count stands in the head.", typeof(AppShelf), typeof(ShelfApp))]
    private static IComponent AppShelfListExample()
    {
        // show
        return new AppShelf("Sources", [
            new ShelfApp("Lantern apps", "/base/catalog") { Line = "https://apps.example.com/lantern/catalogue.git", Tags = [Badge.OfText("3 apps")], More = new Menu("shell.head_more", MenuItem.Link("catalog.media.details", "/base/catalog", Ic.Info)) },
            new ShelfApp("Harbour apps", "/base/catalog") { Line = "https://apps.example.com/harbour.git", Tags = [Badge.OfText("Not readable")], More = new Menu("shell.head_more", MenuItem.Link("catalog.media.details", "/base/catalog", Ic.Info)) }]) { OneColumn = true, Menus = true };
        // end
    }

    [Example("Media", "App shelf with actions", "A shelf whose apps have more to do than the one key (ShelfApp.Actions with TwoPlaces): the width of the PLATE, not of the window, decides how many of them stand as keys beside it; the rest is in the \"⋯\", and nothing stands in both places. The keys and the \"⋯\" of all plates stand under each other, also where a plate has fewer. In several columns a plate is narrow, so it stays the key and the \"⋯\".", typeof(AppShelf), typeof(ShelfApp))]
    private static IComponent AppShelfActionsExample()
    {
        // show
        MenuItem open = MenuItem.Link("table.open", "/base/catalog", Ic.External), edit = MenuItem.Link("common.edit", "/base/catalog", Ic.Edit), delete = MenuItem.Link("common.delete", "/base/catalog", Ic.Trash, danger: true);
        ShelfApp App(string name, params MenuItem[] actions) => new(name, "/base/catalog") { Line = "One line of what it is for", Actions = actions, Action = new LinkButton("/base/catalog", "catalog.media.details") { Mini = true, IconName = Ic.Info, PhoneRound = true } };
        return new AppShelf("Installed", [App("Lantern", open, edit, delete), App("Harbour", open), App("Quill")]) { TwoPlaces = true, OneColumn = true };
        // an app: new ShelfApp(app.Name, page) { Action = theKey, Actions = [MenuItem.Link("store.open_tab", at, Ic.External) with { NewTab = true }, ...] } in place of More = new Menu(...)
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
