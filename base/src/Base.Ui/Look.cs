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
/// <c>Table</c> a table with every second row tinted (a <c>RowList</c> in this variant is dense), <c>Tiles</c> one tile per row in a grid. No variant has a line: rows are parted by a tint or by space.
/// </summary>
public enum ListVariant { Rows, Dense, Group, Table, Tiles }

/// <summary>The width of the side list on a wide screen: <c>Wide</c> (today's, 256 px) or <c>Narrow</c> (197 px, rows of 37 px, icons of 18 px, the content close to it: 22 px at its left and 32 px at its right). Opt-in: only an app that names <c>Narrow</c> gets the attribute <c>data-side="narrow"</c>; every other page is written as before.</summary>
public enum Side { Wide, Narrow }

/// <summary>
/// The look of an app apart from its colour (COLOR-01, decisions 386 and 387): named steps, set once in <c>BaseAppOptions.Look</c> and written by the server as attributes on <c>&lt;html&gt;</c> (<c>data-radius</c>,
/// <c>data-density</c>, <c>data-elevation</c>, <c>data-font</c>, <c>data-cards</c>, <c>data-lists</c>) on every page, like <c>data-scheme</c>. <c>Kit/tokens.css</c> maps each of the first four to the tokens; <c>Kit/kit.css</c> draws the
/// variants of cards and lists (<see cref="Cards"/> and <see cref="Lists"/> are the default of the app; a single card or list may name its own, written as a class <c>v-flat</c> and so on, which wins). <see cref="Default"/> is the look of
/// base 1.x ("Airy", soft cards, rows), so an app that sets none looks as before.
/// </summary>
public sealed record Look(Radius Radius, Density Density, Elevation Elevation, Font Font, CardVariant Cards = CardVariant.Soft, ListVariant Lists = ListVariant.Rows, Side Side = Side.Wide)
{
    public static Look Default { get; } = new(Radius.Round, Density.Airy, Elevation.Soft, Font.InterTight);

    /// <summary>The value as it stands in the attribute and in tokens.css: lower case, words joined by a hyphen (<c>InterTight</c> is <c>inter-tight</c>).</summary>
    public static string Word(Enum value) => string.Concat(value.ToString().Select((c, i) => char.IsUpper(c) ? (i == 0 ? "" : "-") + char.ToLowerInvariant(c) : c.ToString()));

    /// <summary>The class a single card or list writes for its own variant (<c>v-flat</c>), made once; the index is the value of the enum.</summary>
    internal static readonly string[] CardClasses = [.. Enum.GetValues<CardVariant>().Select(v => "v-" + Word(v))], ListClasses = [.. Enum.GetValues<ListVariant>().Select(v => "v-" + Word(v))];

    /// <summary>The words a person may choose for their density, and the one that leaves it to the app.</summary>
    public const string AppDensity = "app";

    /// <summary>The density to write: the person's own choice when it is one of the three, else the app's (<see cref="AppDensity"/> and no choice both leave it to the app).</summary>
    public string DensityFor(string? person) => Enum.GetValues<Density>().Select(d => Word(d)).Contains(person ?? "") ? person! : Word(Density);
}
