using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The demo media page of the catalogue at <c>/base/catalog/media</c>: the media parts together as an app's start page has them (the hero in a circle, the bar with the view panel, a sideways row, a top ten, then a grid or, with <c>?view=list</c>, the list), with made-up titles
/// and pictures (<see cref="CatalogueSampleArt"/>). The size of the slider is real: it comes from the cookie (<see cref="MediaView.SizeOf"/>) and is posted here on release (<see cref="MediaView.SaveTo"/>); nothing is kept. English only, like the catalogue.
/// </summary>
[Page("/base/catalog/media", Permissions.Session)]
[Budget(Kb = 160)]   // five parts with about fifty titles on one page, more than an app shows at once
internal sealed class CatalogueMediaPage : Page
{
    private const string Path = "/base/catalog/media";
    private int _size;
    private bool _list;

    private static readonly (string Title, string Kind, string Icon, string Year, string Genre, string Rating, string Fact, string Text)[] Works =
    [
        ("The Long Harbour", "Series", Ic.Tv, "2024", "Drama", "7.9", "24 episodes", "A ferry line, one winter and the people who keep it running. When the last boat stays out overnight, the harbour master has to choose between the timetable and the town, and finds that nobody waited for her answer."),
        ("Paper Lanterns", "Film", Ic.Film, "2021", "Thriller, Mystery", "7.1", "118 min", "Two sisters carry the lights of a festival along a coast that is slowly leaving them. Every lantern holds a name, and one of the names is still alive."),
        ("Quiet Hours", "Audiobook", Ic.Headphones, "2023", "Essay", "8.4", "9 h 20 min", "A night nurse writes down what a hospital sounds like when nobody is speaking."),
        ("Signal Fires", "Game", Ic.Gamepad, "2025", "Adventure", "8.8", "20 h", "A small game about keeping a chain of beacons alight through one long night. The wind changes, the wood runs out, and somebody on the far hill has begun to answer in a rhythm of their own."),
        ("The Lamp Keeper of the Northern Coast and Other Stories", "Light novel", Ic.Novel, "2022", "Slice of Life, Fantasy", "7.6", "12 volumes", "Short stories from an island with one lamp, one keeper and far too many visitors."),
        ("Night Ferry", "Anime", Ic.Star, "2026", "Action", "8.1", "12 episodes", "The ferry only runs at night, and only for those who no longer remember where they wanted to go. Its youngest deckhand does."),
        ("Lost Reel", "Film", Ic.Film, "1978", "Documentary", "6.9", "74 min", "A box of film without a label, found under a cinema that never had a projector."),
        ("Open Water", "Manga", Ic.Manga, "2019", "Sport", "7.4", "16 volumes", "A swimmer who is afraid of the deep end trains for the longest race of the year."),
    ];

    private static readonly MediaAvailability[] States = [MediaAvailability.Have, MediaAvailability.Partial, MediaAvailability.Have, MediaAvailability.Downloading, MediaAvailability.Requestable, MediaAvailability.Partial, MediaAvailability.Searching, MediaAvailability.Requested];

    public override ValueTask Load(PageContext c)
    {
        _size = MediaView.SizeOf(c);
        _list = c.Query("view") == "list";
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form) => ValueTask.FromResult(PageResult.Redirect(Path));

    private static MediaCard Card(int i, int? rank = null)
    {
        var w = Works[i % Works.Length];
        var state = States[i % States.Length];
        return new MediaCard(w.Title, "/base/catalog")
        {
            Image = CatalogueSampleArt.Poster(i), Sources = CatalogueSampleArt.Small(i), Kind = w.Kind, KindIcon = w.Icon, KindAsIcon = true, Year = w.Year, Genre = w.Genre, Rank = rank,
            Languages = [new LanguageFlag("de"), new LanguageFlag("en", Audio: false)], Availability = state, AvailabilityCount = state == MediaAvailability.Partial ? (6 + i % 4, 12) : null, AvailabilityPercent = state == MediaAvailability.Downloading ? 40 : null,
            CoverHref = "/base/catalog", Heart = new MediaHeart(Path, i % 5 == 0), Overlay = i % 6 == 0 ? "S1 \u00b7 E5" : null, Progress = i % 6 == 0 ? 40 : null,
        };
    }

    private static MediaItem Item(int i)
    {
        var w = Works[i % Works.Length];
        var state = States[i % States.Length];
        var there = state is MediaAvailability.Have or MediaAvailability.Partial;
        return new MediaItem(w.Title, "/base/catalog")
        {
            Image = CatalogueSampleArt.Poster(i), Sources = CatalogueSampleArt.Small(i), Kind = w.Kind, KindIcon = w.Icon, KindAsIcon = true, Year = w.Year, Genre = w.Genre, Rating = w.Rating, Facts = [w.Fact], Text = w.Text,
            Languages = i % 3 == 2 ? [new LanguageFlag("en")] : [new LanguageFlag("de"), new LanguageFlag("en", Audio: false)], Availability = state, AvailabilityCount = state == MediaAvailability.Partial ? (6, 12) : null, AvailabilityPercent = state == MediaAvailability.Downloading ? 40 : null,
            Progress = i % 4 == 0 ? 40 : null, ProgressText = i % 4 == 0 ? "S1 \u00b7 E5 \u00b7 11 min left" : null, Heart = new MediaHeart(Path, i % 5 == 0),
            Primary = there ? new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" } : null,
            PrimaryPost = state == MediaAvailability.Requestable ? new MediaPost(Path, ("title", w.Title)) : null, PrimaryPostKey = "catalog.media.request", PrimaryPostIcon = Ic.Plus,
        };
    }

    private static MediaHero Slide(int i)
    {
        var w = Works[i];
        return new MediaHero(w.Title, w.Text)
        {
            Compact = true, Image = CatalogueSampleArt.Wide(i), Poster = CatalogueSampleArt.Poster(i), PosterSources = CatalogueSampleArt.Small(i), Rating = w.Rating, Facts = [w.Kind, w.Year, w.Genre],
            Primary = new LinkButton("/base/catalog", "catalog.media.play", true) { IconName = "play" }, Secondary = new LinkButton("/base/catalog", "catalog.media.details", ButtonKind.Neutral),
        };
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.title")
            .Add(new HeroCarousel("media-demo", Slide(0), Slide(1), Slide(3), Slide(5)))
            .Add(new MediaListBar(Path, "catalog.media.tabs", new NavLink(Path, "catalog.media.tab.for_you", true), new NavLink(Path, "catalog.media.tab.new")) { View = new MediaView(_list ? MediaViewMode.List : MediaViewMode.Tiles, _size, Path, Path + "?view=list") { SaveTo = Path } });
        var parts = _list
            ? new IComponent[] { new MediaItemList([.. Enumerable.Range(0, 16).Select(Item)]) { Title = "All titles", Size = _size, EagerFirst = 6, ListId = "media-demo-list" } }
            : [new MediaRow([.. Enumerable.Range(0, 12).Select(i => Card(i))]) { Title = "Continue watching", AllHref = "/base/catalog", Size = _size, EagerFirst = 7 },
                new MediaRow([.. Enumerable.Range(0, 10).Select(i => Card(i + 3, i + 1))]) { Title = "Top 10 today", Size = _size },
                new MediaRow([.. Enumerable.Range(0, 24).Select(i => Card(i + 1))]) { Title = "All titles", Wrap = true, Size = _size, ListId = "media-demo-grid" }];
        page.Add(new El(Tag.Div, parts).Class("stack"));
    }
}
