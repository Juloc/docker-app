namespace Base.Ui;

/// <summary>How round the corners are: cards 8, 14 or 24 (COLOR-01).</summary>
public enum Radius { Square, Soft, Round }

/// <summary>How much room rows, cards and controls take (COLOR-01). A person may choose their own density (the setting <c>density</c>).</summary>
public enum Density { Compact, Normal, Airy }

/// <summary>How deep the shadows are (COLOR-01): none (no shadow at all), soft, strong.</summary>
public enum Elevation { None, Soft, Strong }

/// <summary>The bundled font of the app (COLOR-01): Inter Tight, Manrope or IBM Plex Sans, all served by the app itself.</summary>
public enum Font { InterTight, Manrope, Plex }

/// <summary>
/// How a card looks (COLOR-01, decision 387): <c>Soft</c> a light card on a soft shadow (today's), <c>Flat</c> the quiet fill <c>--surface-1</c> without a shadow, <c>Open</c> no ground at all (title and content only),
/// <c>Fill</c> the accent as the ground, its text on-accent (one per page, for the number that matters most). No variant has a line.
/// </summary>
public enum CardVariant { Soft, Flat, Open, Fill }

/// <summary>
/// How a list looks (COLOR-01, decision 387): <c>Rows</c> rows with a round tile (today's), <c>Dense</c> low rows, a status dot for the tile and every second row tinted, <c>Group</c> rows in blocks with a small title,
/// <c>Table</c> a table with every second row tinted (a <c>RowList</c> in this variant is dense), <c>Tiles</c> one tile per row in a grid, <c>Tray</c> every row a raised plate in a set-in tray, as the rows of the explorer table (a <c>RowList</c> only, named by the list itself: it is no default of an app, <see cref="Look.Lists"/>;
/// decision 1126). No variant has a line: rows are parted by a tint or by space.
/// </summary>
public enum ListVariant { Rows, Dense, Group, Table, Tiles, Tray }

/// <summary>The width of the side list on a wide screen: <c>Wide</c> (today's, 256 px) or <c>Narrow</c> (197 px, rows of 37 px, icons of 18 px, the content close to it: 22 px at its left and 32 px at its right). Opt-in: only an app that names <c>Narrow</c> gets the attribute <c>data-side="narrow"</c>; every other page is written as before.</summary>
public enum Side { Wide, Narrow }

/// <summary>How clear a pressable thing answers the mouse: <c>Soft</c> (today's trace of the accent) or <c>Strong</c> (the accent itself). Opt-in: only an app that names <c>Strong</c> gets it.</summary>
public enum Hover { Soft, Strong }

/// <summary>Which of the two drawn forms a part has (decisions 953 and 984): <c>App</c> (a part only: what <see cref="Look.Forms"/> says), <c>A</c> (the default) or <c>B</c>.</summary>
public enum PartForm { App, A, B }

/// <summary>Which of the three forms an area chart has (decision 953): <c>App</c> (a chart only: what <see cref="Look.Forms"/> says), <c>Plate</c> (the default), <c>Band</c> or dense <c>Columns</c>.</summary>
public enum AreaForm { App, Plate, Band, Columns }

/// <summary>
/// The default forms of an app, one per part (the charts and small measures of decision 953; the post button of a row, the quiet link, read aloud, copy, the sortable list, the weekdays, the choice chips and the gallery of decision 984), said once: <c>Look.Default with { Forms = new(Meter: PartForm.B) }</c>. A part may still name its own (<c>new Meter(..) { Form = PartForm.A }</c>).
/// <c>App</c> or an unknown value here reads as <c>A</c> (areas: <c>Plate</c>). Not for <see cref="Bars"/>, <see cref="Rows"/> and <see cref="Spark"/> (decision 1012): left at <c>App</c> a spark is B, and columns and rows are B with one series and A with several.
/// </summary>
public sealed record PartForms(PartForm Bars = PartForm.App, PartForm Rows = PartForm.App, PartForm Spark = PartForm.App, PartForm Meter = PartForm.A, PartForm Ring = PartForm.A, AreaForm Area = AreaForm.Plate,
    PartForm PostButton = PartForm.A, PartForm QuietLink = PartForm.A, PartForm Speak = PartForm.A, PartForm Copy = PartForm.A,
    PartForm Sortable = PartForm.A, PartForm Weekdays = PartForm.A, PartForm Chips = PartForm.A, PartForm Gallery = PartForm.A,
    PartForm Zone = PartForm.A, PartForm Symbol = PartForm.A)
{
    public static PartForms Default { get; } = new();

    /// <summary>The form to draw: the part's own when it is <c>A</c> or <c>B</c>, else the app's <c>B</c>, else <c>A</c>.</summary>
    internal static PartForm Of(PartForm own, PartForm app) => Of(own, app, PartForm.A);

    /// <summary>As above, with what holds when neither names a form.</summary>
    internal static PartForm Of(PartForm own, PartForm app, PartForm otherwise) => own is PartForm.A or PartForm.B ? own : app is PartForm.A or PartForm.B ? app : otherwise;

    /// <summary>The area form to draw: the part's own when it names one, else the app's, else <c>Plate</c>.</summary>
    internal static AreaForm Of(AreaForm own, AreaForm app) => own is AreaForm.Plate or AreaForm.Band or AreaForm.Columns ? own : app is AreaForm.Band or AreaForm.Columns ? app : AreaForm.Plate;
}

/// <summary>
/// The look of an app apart from its colour (COLOR-01, decisions 386 and 387): named steps, set once in <c>BaseAppOptions.Look</c> and written by the server as attributes on <c>&lt;html&gt;</c> (<c>data-radius</c>,
/// <c>data-density</c>, <c>data-elevation</c>, <c>data-font</c>, <c>data-cards</c>, <c>data-lists</c>) on every page, like <c>data-scheme</c>. <c>Kit/tokens.css</c> maps each of the first four to the tokens; <c>Kit/kit.css</c> draws the
/// variants of cards and lists (<see cref="Cards"/> and <see cref="Lists"/> are the default of the app; a single card or list may name its own, written as a class <c>v-flat</c> and so on, which wins). <see cref="Default"/> is the look of
/// base 1.x ("Airy", soft cards, rows), so an app that sets none looks as before.
/// </summary>
public sealed record Look(Radius Radius, Density Density, Elevation Elevation, Font Font, CardVariant Cards = CardVariant.Soft, ListVariant Lists = ListVariant.Rows, Side Side = Side.Wide)
{
    public static Look Default { get; } = new(Radius.Round, Density.Airy, Elevation.Soft, Font.InterTight);

    /// <summary>What is under the mouse, for the whole app from this one place (<c>data-hover</c>, Kit/tokens.css).</summary>
    public Hover Hover { get; init; } = Hover.Soft;

    /// <summary>The default forms of the charts and small measures (decision 953).</summary>
    public PartForms Forms { get; init; } = PartForms.Default;

    /// <summary>The value as it stands in the attribute and in tokens.css: lower case, words joined by a hyphen (<c>InterTight</c> is <c>inter-tight</c>).</summary>
    public static string Word(Enum value) => string.Concat(value.ToString().Select((c, i) => char.IsUpper(c) ? (i == 0 ? "" : "-") + char.ToLowerInvariant(c) : c.ToString()));

    /// <summary>The class a single card or list writes for its own variant (<c>v-flat</c>), made once; the index is the value of the enum.</summary>
    internal static readonly string[] CardClasses = [.. Enum.GetValues<CardVariant>().Select(v => "v-" + Word(v))], ListClasses = [.. Enum.GetValues<ListVariant>().Select(v => "v-" + Word(v))];

    /// <summary>The words a person may choose for their density, and the one that leaves it to the app.</summary>
    public const string AppDensity = "app";

    /// <summary>The density to write: the person's own choice when it is one of the three, else the app's (<see cref="AppDensity"/> and no choice both leave it to the app).</summary>
    public string DensityFor(string? person) => Enum.GetValues<Density>().Select(d => Word(d)).Contains(person ?? "") ? person! : Word(Density);
}
