using System.Text;

namespace Base.Ui;

/// <summary>
/// An attribute name. It is checked once, when the value is made (lower-case letters, digits and dashes), and `style` and everything that starts
/// with `on` cannot be made at all (SEC-02: no inline style, no inline handler). Hold an attribute in a static field, so the check happens once
/// at start and never on the write path.
/// </summary>
public sealed class Attr
{
    internal readonly byte[] Prefix; // ` name="`
    internal readonly byte[] Bare;   // ` name`
    internal readonly bool IsUrl;
    public string Name { get; }

    private Attr(string name, bool isUrl)
    {
        Name = name;
        IsUrl = isUrl;
        Prefix = Encoding.ASCII.GetBytes(" " + name + "=\"");
        Bare = Encoding.ASCII.GetBytes(" " + name);
    }

    public static Attr Of(string name) => Make(name, false);

    /// <summary>An attribute that holds an address: its value goes through the scheme check of <see cref="Html.Url"/>.</summary>
    public static Attr UrlOf(string name) => Make(name, true);

    public static Attr Data(string name) => Make("data-" + name, false);

    private static Attr Make(string name, bool isUrl)
    {
        if (string.IsNullOrEmpty(name) || name.Any(c => c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')))
            throw new ArgumentException($"The attribute name '{name}' must be lower-case letters, digits and dashes.", nameof(name));
        if (name == "style" || name.StartsWith("on", StringComparison.Ordinal))
            throw new ArgumentException($"The attribute '{name}' is not allowed: no inline style and no inline handler (SEC-02).", nameof(name));
        if (isUrl && name is not ("href" or "src" or "action" or "formaction") && !name.StartsWith("data-", StringComparison.Ordinal))
            throw new ArgumentException($"'{name}' is not an address attribute.", nameof(name));
        return new Attr(name, isUrl);
    }

    public static readonly Attr Id = Of("id"), Media = Of("media"), Rel = Of("rel"), Type = Of("type"), Lang = Of("lang"), Charset = Of("charset"), NameOf = Of("name"),
        Content = Of("content"), Role = Of("role"), Title = Of("title"), Alt = Of("alt"), Scope = Of("scope"), Value = Of("value"), Label = Of("label"), Method = Of("method"),
        DataLabel = Data("label"), AriaLabel = Of("aria-label"), AriaCurrent = Of("aria-current"), AriaDisabled = Of("aria-disabled"),
        For = Of("for"), Maxlength = Of("maxlength"), Rows = Of("rows"), AriaDescribedBy = Of("aria-describedby"), AriaInvalid = Of("aria-invalid"), Href = UrlOf("href"), Src = UrlOf("src"), Action = UrlOf("action"), FormAction = UrlOf("formaction"), Target = Of("target"), As = Of("as"), Crossorigin = Of("crossorigin"), Sizes = Of("sizes");

    // the attributes of a form control that help the browser and the keyboard of a phone (the door's fields)
    public static readonly Attr Placeholder = Of("placeholder"), Autocomplete = Of("autocomplete"), Autocapitalize = Of("autocapitalize"), Spellcheck = Of("spellcheck"), Autocorrect = Of("autocorrect"), Wrap = Of("wrap"),
        Inputmode = Of("inputmode"), Minlength = Of("minlength"), List = Of("list");

    // the attributes of the SVG elements of the fixed set (Tag.Svg and the others)
    public static readonly Attr Viewbox = Of("viewbox"), D = Of("d"), Fill = Of("fill"), Cx = Of("cx"), Cy = Of("cy"), R = Of("r"), Rx = Of("rx"), Ry = Of("ry"),
        X = Of("x"), Y = Of("y"), Width = Of("width"), Height = Of("height"), ShapeRendering = Of("shape-rendering"), Focusable = Of("focusable"), AriaHidden = Of("aria-hidden");

    // popover (the person's menu opens without script), the states a screen reader hears, and the few more a form control needs
    public static readonly Attr Popover = Of("popover"), PopoverTarget = Of("popovertarget"), PopoverTargetAction = Of("popovertargetaction"), Open = Of("open"), Selected = Of("selected"), Min = Of("min"), Max = Of("max"), Step = Of("step"),
        FormId = Of("form"), Start = Of("start"), Tabindex = Of("tabindex"), Hidden = Of("hidden"), Colspan = Of("colspan"), RowSpan = Of("rowspan"), AriaLive = Of("aria-live"), AriaModal = Of("aria-modal"),
        AriaLabelledBy = Of("aria-labelledby"), AriaChecked = Of("aria-checked"), AriaHasPopup = Of("aria-haspopup"), AriaPressed = Of("aria-pressed"), Pattern = Of("pattern"), Download = Of("download"),
        DataField = Data("field"), DataNav = Data("nav"), DataDialog = Data("dialog"), DataSelectForm = Data("select-form"), DataScheme = Data("scheme"), DataSide = Data("side"), DataHover = Data("hover"), DataRadius = Data("radius"), DataDensity = Data("density"), DataElevation = Data("elevation"), DataFont = Data("font"), DataCards = Data("cards"), DataLists = Data("lists");

    public static readonly Attr Disabled = Of("disabled"), Controls = Of("controls"), Preload = Of("preload"), Playsinline = Of("playsinline"), Checked = Of("checked"), Multiple = Of("multiple"), Required = Of("required"), Autofocus = Of("autofocus"), FormNoValidate = Of("formnovalidate");
}
