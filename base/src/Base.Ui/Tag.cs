using System.Text;

namespace Base.Ui;

/// <summary>
/// An element name from a fixed set. The bytes of the opening and closing tag are made once, when the type loads, so writing a tag costs
/// no check and no encoding. Nobody can make a tag from just any string (SEC-02): a new element of the base is a new line here, and an app's own custom element comes from <see cref="Custom"/>, which checks the name.
/// </summary>
public sealed class Tag
{
    internal readonly byte[] Open;
    internal readonly byte[] Close;
    internal readonly bool IsVoid;

    private Tag(string name, bool isVoid)
    {
        Open = Encoding.ASCII.GetBytes("<" + name);
        Close = isVoid ? [] : Encoding.ASCII.GetBytes("</" + name + ">");
        IsVoid = isVoid;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Tag> Customs = new(StringComparer.Ordinal);
    private static readonly string[] Reserved = ["annotation-xml", "color-profile", "font-face", "font-face-src", "font-face-uri", "font-face-format", "font-face-name", "missing-glyph"];

    /// <summary>
    /// The element of an app's own custom element (the script of the app's page defines it): a name that the platform allows for one (lower-case letters and digits in parts joined by dashes, at least one dash, at most 40 characters), that is not one of the
    /// eight names the platform reserves and does not start with <c>b-</c> (those are the base's: a page cannot write an element of the base by another way). The name is checked HERE, once, with the bytes made once; a bad name throws at that call, so
    /// make it in a static field (<c>static readonly Tag Tiles = Tag.Custom("app-tiles")</c>) and the start of the app fails, not a request. The same name gives the same tag. Nothing else is opened up: an attribute still goes through the checked <see cref="Attr"/>.
    /// </summary>
    public static Tag Custom(string name)
    {
        if (name is null || name.Length is < 3 or > 40 || name.StartsWith("b-", StringComparison.Ordinal) || Array.IndexOf(Reserved, name) >= 0 || !IsCustomName(name))
            throw new ArgumentException($"'{name}' is not a name for an element of an app: lower-case letters and digits in parts joined by dashes (at least one dash), at most 40 characters, not starting with b- and not a reserved name.", nameof(name));
        return Customs.GetOrAdd(name, static n => new Tag(n, false));
    }

    private static bool IsCustomName(string name)
    {
        if (!char.IsAsciiLetterLower(name[0]) || name[^1] == '-' || !name.Contains('-')) return false;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return false;
            if (c == '-' && name[i + 1] == '-') return false;
        }
        return true;
    }

    private static Tag E(string name) => new(name, false);
    private static Tag V(string name) => new(name, true);

    public static readonly Tag Html = E("html"), Head = E("head"), Body = E("body"), Title = E("title"), Main = E("main"), Header = E("header"), Footer = E("footer"),
        Nav = E("nav"), Section = E("section"), Div = E("div"), Span = E("span"), P = E("p"), H1 = E("h1"), H2 = E("h2"), H3 = E("h3"), A = E("a"),
        Ul = E("ul"), Ol = E("ol"), Li = E("li"), Table = E("table"), Thead = E("thead"), Tbody = E("tbody"), Tr = E("tr"), Th = E("th"), Td = E("td"),
        Strong = E("strong"), B = E("b"), Em = E("em"), Button = E("button"), Form = E("form"), Label = E("label"), Textarea = E("textarea"),
        I = E("i"), Small = E("small"), Code = E("code"), Aside = E("aside"), Dialog = E("dialog"), Select = E("select"), Option = E("option"), Optgroup = E("optgroup"), Datalist = E("datalist"), Dl = E("dl"), Dt = E("dt"), Dd = E("dd"), Pre = E("pre"), Kbd = E("kbd");

    // the SVG elements a page may write (a drawn icon, a QR code). They close like the others: in HTML a foreign element needs no self-closing tag.
    public static readonly Tag Svg = E("svg"), Path = E("path"), Circle = E("circle"), Rect = E("rect"), Ellipse = E("ellipse"), Use = E("use"), Line = E("line"), SvgText = E("text"), Group = E("g");

    // the script of a page (a module file under the build id; never inline, SEC-02) and the custom elements of the parts that need script (CODE-06: the element wraps working markup, no shadow DOM)
    public static readonly Tag Script = E("script"), Noscript = E("noscript"), BDropdown = E("b-dropdown"), BDate = E("b-date"), BTable = E("b-table"), BColor = E("b-color"), BRange = E("b-range");

    // step 7a: the browser's own disclosure (a folding card, a menu, a split button) and the one custom element that closes it on a press outside
    public static readonly Tag Mark = E("mark"), Details = E("details"), Summary = E("summary"), BMenu = E("b-menu"), BHeadLines = E("b-headlines");
    // step 7b: the elements of the chart, the feed, the day list, the picker, the side panel and the file drop (the custom elements wrap working markup, CODE-06)
    public static readonly Tag Video = E("video"), Audio = E("audio");     // the browser's own players (MediaPlayer); the controls are the browser's, no script
    public static readonly Tag Figure = E("figure"), Figcaption = E("figcaption"), BChart = E("b-chart"), BSpark = E("b-spark"), BFeed = E("b-feed"), BDays = E("b-days"), BChoose = E("b-choose"), BCheckTree = E("b-checktree"), BPanel = E("b-panel"), BDrop = E("b-drop"), BRegion = E("b-region"), BLog = E("b-log"), BTerminal = E("b-terminal"), BDoc = E("b-doc");

    // step 7d: the element of a time (a moment the page names, with its machine-readable form)
    public static readonly Tag Time = E("time"), BCopy = E("b-copy"), BMarked = E("b-marked"), BZone = E("b-zone"), BZonePick = E("b-zonepick"), BPasskey = E("b-passkey"), BPush = E("b-push"), BPillSel = E("b-pillsel"), BChanged = E("b-changed"), BSwipe = E("b-swipe"), BPager = E("b-pager"), BSortable = E("b-sortable"), BGallery = E("b-gallery"), BLines = E("b-lines"), BWindow = E("b-window"), BStepTimeline = E("b-steptimeline"), BFoldRow = E("b-foldrow"), BTimeGrid = E("b-timegrid"), BBarDemo = E("b-bardemo"), BSoftNav = E("b-softnav"), BFrameBar = E("b-framebar"), BNavGroup = E("b-navgroup"), BFilter = E("b-filter"), BSpeak = E("b-speak"), BAutoStart = E("b-autostart"), BSwap = E("b-swap"), BWidgetBoard = E("b-widgetboard"), BGroupCols = E("b-groupcols"), BWhenPick = E("b-whenpick"), BSheet = E("b-sheet"), BJob = E("b-job"), BJobKey = E("b-jobkey"), BWake = E("b-wake"), BHubWindow = E("b-hubwindow"), BHubDone = E("b-hubdone"), BHubFrame = E("b-hubframe"), BRowScroll = E("b-rowscroll"), BViewSize = E("b-viewsize"), BBack = E("b-back"), BHero = E("b-hero"), BSplitList = E("b-splitlist"), BSplitDivider = E("b-splitdivider"), BListBack = E("b-listback"), BSwipeNav = E("b-swipenav"), BCalTop = E("b-caltop"), BZoneChoice = E("b-zonechoice"), BLocked = E("b-locked"), BTaskSheet = E("b-tasksheet"), BMaybe = E("b-maybe"), BRuns = E("b-runs"), BOutWindow = E("b-outwindow"), BOutDone = E("b-outdone"), BPickBoard = E("b-pickboard"), BSumBar = E("b-sumbar"), BClockPick = E("b-clockpick"), BTickRows = E("b-tickrows"), BTriPane = E("b-tripane"), BGoing = E("b-going");

    // the calendar's keys, print and day-and-time row (decisions 950, 951, 958), on a line of their own
    public static readonly Tag BChat = E("b-chat"), BKeys = E("b-keys"), BPrint = E("b-print"), BWhen = E("b-when");

    // the media parts, the release calendar, the endless view and the picture in full, on a line of their own
    public static readonly Tag BReleaseDays = E("b-releasedays"), BPicture = E("b-picture"), BEndless = E("b-endless"), BStepper = E("b-stepper"), BScores = E("b-scores");

    // decision 389 part 5: the element that opens the Menu of an app, a dock item, a window or the desktop at the pointer (the Menu inside it works without script)
    public static readonly Tag BFoldLater = E("b-foldlater"), BContext = E("b-context"), BRowGestures = E("b-rowgestures");

    // decision 390: the element of the desktop (windows: move, resize, snap, minimise, close) and the template its script copies a new window from
    public static readonly Tag BDesk = E("b-desk"), Template = E("template");

    // decision 395: the element of the app switcher inside the desk (Alt+Tab strip, the overview, the phone's cards; Switch.js)
    public static readonly Tag BSwitch = E("b-switch"), BPhone = E("b-phone"), BClock = E("b-clock"), BInstall = E("b-install"), BInstallkey = E("b-installkey"), BMeter = E("b-meter"), BNeeds = E("b-needs"), BIcons = E("b-icons"), BDragDemo = E("b-dragdemo"), BDeskDemo = E("b-deskdemo"), BDeskUpdates = E("b-deskupdates"), BUpdates = E("b-updates"), BSetFind = E("b-setfind"), Progress = E("progress");     // decision 500: the clock of the taskbar (Clock.js)

    // decision 402: the widget tiles of the desk (Widgets.js orders them by dragging; they work without it) and the frame of another app's widget
    public static readonly Tag BWidgets = E("b-widgets"), Iframe = E("iframe"), BPick = E("b-pick"), BPickDlg = E("b-pickdlg"), BPickSave = E("b-picksave"), BPickDone = E("b-pickdone");

    // decision 392: the app grid with folders the person arranges by drag and drop (Grid.js); the grid works without it
    public static readonly Tag BGrid = E("b-grid"), BHeadText = E("b-headtext");

    // decision 469: the home screen of a phone is arranged by holding and dragging (Home.js); it works without it
    public static readonly Tag BHome = E("b-home");

    // decision 398: the search panel of the desk types live (Search.js); the panel works without it
    public static readonly Tag BSearch = E("b-search");

    // decision 399: the notifications of the shell (Notify.js): the toast region and the live centre; the page works without it
    public static readonly Tag BNotify = E("b-notify");

    // decision 943: the page picture of a document tile or folder; DocPicture.js takes a picture that fails to load away
    public static readonly Tag BPage = E("b-page");

    public static readonly Tag Q = E("q"), Meta = V("meta"), Link = V("link"), Br = V("br"), Wbr = V("wbr"), Img = V("img"), Input = V("input");

    // decision 1116: the elements a written text consists of (the chapter of a book, a mail as plain markup), by name. No script, no frame, no form, no media: a text has none.
    private static readonly System.Collections.Frozen.FrozenDictionary<string, Tag> Written = System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(
        "a abbr address article aside b bdi bdo big blockquote caption cite code col colgroup dd del dfn div dl dt em figcaption figure footer h1 h2 h3 h4 h5 h6 header i ins kbd li mark nav ol p pre q rp rt ruby s samp section small span strike strong sub sup table tbody td tfoot th thead time tr tt u ul var br hr img wbr"
            .Split(' '), name => name, name => new Tag(name, name is "br" or "col" or "hr" or "img" or "wbr"), StringComparer.Ordinal);

    /// <summary>
    /// The element of a written text the page got as markup (the chapter of a book) and writes element by element: one of a fixed list of what a text consists of, or null for everything else, whose text the caller may still write. Its attributes go through
    /// <see cref="Attr"/> and its text through <see cref="Html.Text(string)"/> like everywhere, so markup from outside never reaches the page as it came (SEC-02).
    /// </summary>
    public static Tag? OfText(string name) => Written.GetValueOrDefault(name);
}
