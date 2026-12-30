using System.Buffers;
using System.Buffers.Text;
using System.Text;

namespace Base.Ui;

/// <summary>The files of the look the components of one page asked for (a handful, so a list).</summary>
public sealed class PageUses
{
    private readonly List<string> _files = [];
    public IReadOnlyList<string> Files => _files;
    internal void Add(string file) { if (!_files.Contains(file)) _files.Add(file); }

    /// <summary>The workspace the page being written names in its attribute (zero for a page that names none). Set by the pipeline; a part of a test has no collector and checks nothing.</summary>
    internal Workspace Workspace { get; set; }

    /// <summary>What the file pick can use in this app (decision 886); set by the pipeline from the app's service, null where the app has none: <c>FilePick.Field</c> is then a plain file input.</summary>
    internal IFilePickView? FilePick { get; set; }

    /// <summary>A component of this page may show a frame of the Files app (the dialog of the pick or of the save): the answer then allows that origin, and only that one, in <c>frame-src</c> (SEC-02, decision 887).</summary>
    internal bool FramesFiles { get; set; }

    /// <summary>The person turned single-key shortcuts off (decision 950); set by the pipeline from the caller.</summary>
    internal bool KeysOff { get; set; }

    /// <summary>The path and query of the page being written, so a form of a part can lead back to it; "/" where nothing set it.</summary>
    internal string Here { get; set; } = "/";

    /// <summary>The addresses of the parts this page writes into itself (<see cref="Deferred"/>), in the order of their first place.</summary>
    internal List<string> Parts { get; } = [];
}

/// <summary>
/// The writer of a page: a <c>ref struct</c> over the answer's buffer, UTF-8 from the start. Text is encoded straight into the buffer (no string is built to
/// be written), tags and attribute names are values made once, an address is checked where it is set. Nothing here uses LINQ or an iterator.
/// A start tag stays open while attributes are added; the next content, tag or end closes it.
/// </summary>
public ref struct Html
{
    private static readonly System.Buffers.SearchValues<char> Special = System.Buffers.SearchValues.Create("&<>\"'");
    private static readonly byte[] Amp = "&amp;"u8.ToArray(), Lt = "&lt;"u8.ToArray(), Gt = "&gt;"u8.ToArray(), Quot = "&quot;"u8.ToArray(), Apos = "&#39;"u8.ToArray();

    private readonly IBufferWriter<byte> _w;
    private readonly TextSet _texts;
    private readonly PageUses? _uses;
    private bool _inTag;
    private bool _classOpen, _classDone;

    /// <param name="formToken">The session's token for plain forms (SEC-04): the <c>Form</c> component writes it into its hidden field. Null on a page without a session.</param>
    /// <param name="icons">Where the icon file lies and which pack the app uses; a page without it draws icons of the plain pack from a made-up address (a test of a part).</param>
    /// <param name="uses">Collects the files of the look a component needs beyond the always loaded ones (the head names them, because it is written after the body).</param>
    /// <param name="format">The zone and the moment "now" of this request, for the times and the relative times (<see cref="Format"/>); a page without one (a test of a part) reads in UTC at the moment of the system clock.</param>
    public Html(IBufferWriter<byte> writer, TextSet texts, string? formToken = null, IconSet? icons = null, PageUses? uses = null, FormatContext? format = null, FormState? posted = null)
    {
        Context = format ?? FormatContext.Utc(TimeProvider.System.GetUtcNow());
        _w = writer;
        _uses = uses;
        _texts = texts;
        FormToken = formToken;
        Icons = icons ?? IconSet.Default;
        Posted = posted;
        Forms = PartForms.Default;
    }

    public readonly string? FormToken { get; }

    /// <summary>The app's default forms of charts and small measures (<see cref="Look.Forms"/>, decision 953); the pipeline sets it, a part of a test has <see cref="PartForms.Default"/>.</summary>
    internal PartForms Forms { readonly get; set; }

    /// <summary>The mark of the signed-in person in an app with several accounts (decision 1156): the person's menu has "Switch account" then. Null otherwise; the pipeline sets it.</summary>
    internal string? AccountMark { readonly get; set; }

    /// <summary>The id of the form being written (<see cref="Form.Id"/>), so a control knows whether the post that is answered was its own form's; null outside a form or in one without an id.</summary>
    internal string? FormId;

    /// <summary>Set by an opened <see cref="FoldRow"/>: the label key of the row, so its first field does not show the same words again (<see cref="TakeRowLabel"/>).</summary>
    internal string? RowLabel;

    /// <summary>For the label of a field: true when it repeats the label of the row it is the first field of. The row's label is asked once.</summary>
    internal bool TakeRowLabel(string key)
    {
        if (RowLabel is not { } row) return false;
        RowLabel = null;
        return row == key || Texts.Has(key) && Texts.Has(row) && Plain(row) == Plain(key);
    }

    /// <summary>How many linked list rows this writer has written: each takes an id for its title from it (<see cref="ListRow"/>).</summary>
    internal int RowSeq;

    /// <summary>The state of the form the page was answered again with (a failed post), so the first form of the page can show a problem that belongs to no field by itself.</summary>
    internal readonly FormState? Posted { get; }

    /// <summary>The time zone and the moment "now" of the request: what <see cref="Format"/> writes times and relative times by.</summary>
    public readonly FormatContext Context { get; }

    /// <summary>Says that this page needs a file of the look (<c>swatches.css</c>); the head links it. A page without a collector (a test of a part) ignores it.</summary>
    public readonly void Use(string file) => _uses?.Add(file);

    /// <summary>
    /// Says that this page shows a workspace (PAGE-01): only a page that names this workspace in its <see cref="PageAttribute.Workspace"/> may. Anything else is a fault of the code and fails the request, so
    /// a page that needs script cannot be made by forgetting. A writer without a collector (a test of a part) checks nothing.
    /// </summary>
    public readonly void UseWorkspace(Workspace workspace)
    {
        if (_uses is { } u && u.Workspace != workspace)
            throw new InvalidOperationException($"This page shows the {workspace} workspace without naming it: [Page(route, permission) {{ Workspace = Workspace.{workspace} }}] (PAGE-01).");
    }

    /// <summary>The mark of a part's place in the buffer; no text of a person can make it (a <c>&lt;</c> is always written as an entity).</summary>
    internal const string PartMark = "<!--part:";

    /// <summary>Marks the place of the part at <paramref name="address"/> (<see cref="Deferred"/>): the pipeline loads it and writes it there. A writer without a collector (a test of a part) writes the mark alone.</summary>
    internal void Part(string address)
    {
        var n = 0;
        if (_uses is { } u)
        {
            n = u.Parts.IndexOf(address);
            if (n < 0) { n = u.Parts.Count; u.Parts.Add(address); }
        }
        Raw(System.Text.Encoding.ASCII.GetBytes(PartMark + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-->"));
    }

    /// <summary>What the file pick can use in this app, or null (a writer without a collector, an app without the pick).</summary>
    internal readonly IFilePickView? FilePick => _uses?.FilePick;

    /// <summary>Says that this page may show a frame of the Files app: the pipeline then writes its origin into <c>frame-src</c> (and no other page gets one). A writer without a collector ignores it.</summary>
    internal readonly void UseFilesFrame() { if (_uses is { } u) u.FramesFiles = true; }

    /// <summary>The person turned single-key shortcuts off (decision 950).</summary>
    internal readonly bool KeysOff => _uses?.KeysOff ?? false;

    /// <summary>The path and query of the page being written.</summary>
    internal readonly string Here => _uses?.Here ?? "/";

    /// <summary>The icon file and the pack of the app (KIT-01).</summary>
    public readonly IconSet Icons { get; }

    public readonly TextSet Texts => _texts;

    // ---- elements ----

    /// <summary>Starts an element; add attributes, then content. A void element (such as <c>input</c>) ends by itself.</summary>
    public void Open(Tag tag)
    {
        EndStart();
        Put(tag.Open);
        _inTag = true;
    }

    /// <summary>Ends an element. For a void element it only ends its start tag.</summary>
    public void Close(Tag tag)
    {
        EndStart();
        if (!tag.IsVoid) Put(tag.Close);
    }

    private void EndStart()
    {
        if (!_inTag) return;
        EndClass();
        Put(">"u8);
        _inTag = false;
        _classDone = false;
    }

    private void EndClass()
    {
        if (!_classOpen) return;
        Put("\""u8);
        _classOpen = false;
        _classDone = true;
    }

    // ---- attributes ----

    /// <summary>Adds a class. Class names only add up: call it for each name, one after the other, before other attributes.</summary>
    public void Class(ReadOnlySpan<byte> name)
    {
        StartClass();
        Put(name);
    }

    /// <summary>The same for a name that is a string (encoded).</summary>
    public void Class(string name)
    {
        StartClass();
        EncodeText(name);
    }

    private void StartClass()
    {
        if (!_inTag) throw new InvalidOperationException("Class needs an open start tag.");
        if (_classOpen) { Put(" "u8); return; }
        if (_classDone) throw new InvalidOperationException("Class names must be added together, before other attributes.");
        Put(" class=\""u8);
        _classOpen = true;
    }

    public void Set(Attr attr, string value)
    {
        BeforeAttr();
        if (attr.IsUrl) { Put(attr.Prefix); WriteUrl(value); }
        else { Put(attr.Prefix); EncodeText(value); }
        Put("\""u8);
    }

    /// <summary>
    /// The hand-back address of a native app (<see cref="PageResult.HandBack"/>): a custom scheme, which <see cref="Set(Attr, string)"/> refuses on purpose. Written encoded, and only when the address is one that <see cref="HandBackRules.Build"/> makes
    /// (no control character, the length limit); the scheme itself was checked against the app's list before the page was made.
    /// </summary>
    internal void SetHandBack(Attr attr, string address)
    {
        if (!attr.IsUrl || address.Length > HandBackRules.MaxLength || address.Any(c => c < 0x20 || c >= 0x7f)) throw new ArgumentException("Not a hand-back address.", nameof(address));
        BeforeAttr();
        Put(attr.Prefix);
        EncodeText(address);
        Put("\""u8);
    }

    /// <summary>
    /// The address of a small text file made by the server: <c>data:text/plain;charset=utf-8,</c> and the text, every byte that is not an unreserved character written as <c>%XX</c>, so the text cannot leave the attribute or change the scheme. For a link with
    /// <c>download</c> only (the recovery codes); the scheme is fixed here, never taken from a caller, so SEC-02 still refuses every other <c>data:</c> address.
    /// </summary>
    public void SetTextFile(Attr attr, string text)
    {
        if (!attr.IsUrl) throw new ArgumentException($"'{attr.Name}' is not an address attribute.", nameof(attr));
        BeforeAttr();
        Put(attr.Prefix);
        Put("data:text/plain;charset=utf-8,"u8);
        Put(Encoding.ASCII.GetBytes(Uri.EscapeDataString(text)));
        Put("\""u8);
    }

    /// <summary>The same for a value that is a span of characters (a time written into a stack buffer): encoded, never an address.</summary>
    public void Set(Attr attr, scoped ReadOnlySpan<char> value)
    {
        BeforeAttr();
        if (attr.IsUrl) throw new ArgumentException($"'{attr.Name}' is an address attribute: give it a string, which is checked.", nameof(attr));
        Put(attr.Prefix);
        EncodeText(value);
        Put("\""u8);
    }

    /// <summary>An attribute whose value is a text of the page, already encoded at start.</summary>
    public void AttrT(Attr attr, string key)
    {
        BeforeAttr();
        Put(attr.Prefix);
        Put(_texts.Get(key));
        Put("\""u8);
    }

    /// <summary>
    /// The address of one icon of the sprite: the file (the small drawing when asked), <c>#</c>, the id of the name (<see cref="IconSprite.IdOf"/>). Written piece by piece, so an icon in a row of a list allocates nothing.
    /// The name must be one of the sprite (the icons of the components are constants, the places of the app are checked at start).
    /// </summary>
    internal void IconHref(IconSet icons, string name, bool small = false) => IconAddress(Attr.Href, icons, name, small);

    /// <summary>The address of an icon in an attribute a script reads (<c>data-sign</c> of <c>&lt;b-picture&gt;</c>).</summary>
    internal void IconAddress(Attr attr, IconSet icons, string name, bool small = false)
    {
        BeforeAttr();
        Put(attr.Prefix);
        EncodeText(small ? icons.Small : icons.File);
        Put("#"u8);
        EncodeText(IconSprite.IdOf(name, icons.Filled));
        Put("\""u8);
    }

    /// <summary>
    /// An address made of a fixed start, the id of a row and a fixed end (<c>/items/</c>, the id, <c>/edit</c>), written without building a string: a link in every row of a list costs
    /// nothing per row. The start is checked as any address is; the id is hex and dashes and cannot change the scheme.
    /// </summary>
    public void SetUrl(Attr attr, string start, Guid id, string end = "")
    {
        BeforeAttr();
        if (!attr.IsUrl) throw new ArgumentException($"'{attr.Name}' is not an address attribute.", nameof(attr));
        if (!IsSafeUrl(start)) throw new ArgumentException("The address has a scheme that is not allowed here (only relative, http, https and mailto).", nameof(start));
        Put(attr.Prefix);
        EncodeText(start);
        var span = _w.GetSpan(36);
        if (!Utf8Formatter.TryFormat(id, span, out var n)) throw new InvalidOperationException("id");
        _w.Advance(n);
        if (end.Length > 0) EncodeText(end);
        Put("\""u8);
    }

    /// <summary>Whether a text may stand in an address as the key of a row: 1 to 60 letters, digits and dashes (a name of a rule, a short slug), nothing that could change the address.</summary>
    public static bool IsRowKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 60) return false;
        foreach (var c in key) if (!(char.IsAsciiLetterOrDigit(c) || c == '-')) return false;
        return true;
    }

    /// <summary>The same with a short text key of the row instead of an id (<see cref="IsRowKey"/>): a row that is a rule's name, not a thing with an id. A key that is not one throws.</summary>
    public void SetUrl(Attr attr, string start, string key, string end = "")
    {
        BeforeAttr();
        if (!attr.IsUrl) throw new ArgumentException($"'{attr.Name}' is not an address attribute.", nameof(attr));
        if (!IsSafeUrl(start)) throw new ArgumentException("The address has a scheme that is not allowed here (only relative, http, https and mailto).", nameof(start));
        if (!IsRowKey(key)) throw new ArgumentException("The key of a row is 1 to 60 letters, digits and dashes.", nameof(key));
        Put(attr.Prefix);
        EncodeText(start);
        EncodeText(key);
        if (end.Length > 0) EncodeText(end);
        Put("\""u8);
    }

    /// <summary>The id of a row as text (<c>d</c> format), for a value a form posts back.</summary>
    public void SetValue(Attr attr, Guid id)
    {
        BeforeAttr();
        Put(attr.Prefix);
        var span = _w.GetSpan(36);
        if (!Utf8Formatter.TryFormat(id, span, out var n)) throw new InvalidOperationException("id");
        _w.Advance(n);
        Put("\""u8);
    }

    /// <summary>
    /// Makes the link that is open (an <c>a</c> whose <c>href</c> is written) open in a new tab: <c>target="_blank"</c> with <c>rel="noopener noreferrer"</c>, so the other page gets neither the window nor the address. Only for a link, and
    /// the address was checked when it was written.
    /// </summary>
    public void NewTab()
    {
        Set(Attr.Target, "_blank");
        Set(Attr.Rel, "noopener noreferrer");
    }

    /// <summary>An attribute without a value (<c>disabled</c>).</summary>
    public void Flag(Attr attr)
    {
        BeforeAttr();
        Put(attr.Bare);
    }

    private void BeforeAttr()
    {
        if (!_inTag) throw new InvalidOperationException("An attribute needs an open start tag.");
        EndClass();
    }

    // ---- content ----

    /// <summary>Text, encoded (&amp; &lt; &gt; &quot; &#39;).</summary>
    public void Text(string value)
    {
        EndStart();
        EncodeText(value);
    }

    public void Text(scoped ReadOnlySpan<char> value)
    {
        EndStart();
        EncodeText(value);
    }

    /// <summary>
    /// One collapsible space (KIT-06). A tag, badge, chip or pill writes it before itself (and after, when text may follow), so it never sits glued to the word next to it:
    /// in running text it is the word space (and what a screen reader and a copy need: "Name New", not "NameNew"); at a line start it collapses and between flex or grid items it is dropped, so a row with a <c>gap</c> does not change.
    /// </summary>
    public void Gap() => Text(" ");

    /// <summary>A text of the page by key, in the language of the request; encoded once at start.</summary>
    public void T(string key)
    {
        EndStart();
        Put(_texts.Get(key));
    }

    /// <summary>A text of the page with numbers in it: <c>{n}</c> in the text is replaced by the value named <c>n</c> (the text keeps its place in the translation).</summary>
    public void T(string key, params ReadOnlySpan<(string Name, int Value)> values)
    {
        EndStart();
        PutFilled(_texts.Get(key), values);
    }

    /// <summary>An attribute whose value is a text of the page with numbers in it (see <see cref="T(string, ReadOnlySpan{ValueTuple{string, int}})"/>).</summary>
    public void AttrT(Attr attr, string key, params ReadOnlySpan<(string Name, int Value)> values)
    {
        BeforeAttr();
        Put(attr.Prefix);
        PutFilled(_texts.Get(key), values);
        Put("\""u8);
    }

    /// <summary>
    /// A text that depends on a number (the 0.x <c>tp()</c>): <c>key.one</c> for 1, else <c>key.other</c>; <c>{n}</c> in the text is the number. Both texts must exist in every language (a missing one is a mistake of the code and throws).
    /// </summary>
    public void Plural(string key, int n)
    {
        EndStart();
        PutFilled(_texts.GetPlural(key, n), [("n", n)]);
    }

    /// <summary>Writes the text of a key when there is one and says so; false writes nothing. For a key a server code chooses (<c>err.</c> + the code): the caller falls back to a text of its own.</summary>
    public bool TryT(string key)
    {
        if (!_texts.TryGet(key, out var text)) return false;
        EndStart();
        Put(text);
        return true;
    }

    /// <summary>A text of the page with one place for a word of the page itself (<c>{name}</c> in the text): the value is encoded.</summary>
    public void T(string key, string name, string value)
    {
        EndStart();
        var marker = Encoding.ASCII.GetBytes("{" + name + "}");
        var rest = _texts.Get(key).AsSpan();
        for (var at = rest.IndexOf(marker); at >= 0; at = rest.IndexOf(marker))
        {
            Put(rest[..at]);
            EncodeText(value);
            rest = rest[(at + marker.Length)..];
        }
        Put(rest);
    }

    /// <summary>
    /// A text of the page with several places for words of the page itself (<c>{user}</c>, <c>{app}</c>, ...): each value is encoded. A place without a value is a mistake of the code and throws, as it does for numbers.
    /// </summary>
    public void T(string key, params ReadOnlySpan<(string Name, string Value)> values)
    {
        EndStart();
        PutWords(key, values);
    }

    /// <summary>An attribute whose value is a text of the page with words of the page itself in it (each encoded; see <see cref="T(string, ReadOnlySpan{ValueTuple{string, string}})"/>).</summary>
    public void AttrT(Attr attr, string key, params ReadOnlySpan<(string Name, string Value)> values)
    {
        BeforeAttr();
        Put(attr.Prefix);
        PutWords(key, values);
        Put("\""u8);
    }

    private void PutWords(string key, scoped ReadOnlySpan<(string Name, string Value)> values)
    {
        var rest = _texts.Get(key).AsSpan();
        while (!rest.IsEmpty)
        {
            var open = rest.IndexOf((byte)'{');
            var close = open < 0 ? -1 : rest[open..].IndexOf((byte)'}');
            if (open < 0 || close < 0) { Put(rest); return; }
            var name = Encoding.ASCII.GetString(rest.Slice(open + 1, close - 1));
            string? value = null;
            foreach (var (n, v) in values) if (n == name) { value = v; break; }
            if (value is null) throw new KeyNotFoundException($"The text has the placeholder '{{{name}}}' and no value was given for it.");
            Put(rest[..open]);
            EncodeText(value);
            rest = rest[(open + close + 1)..];
        }
    }

    /// <summary>The words of a text key as plain text (the entities the texts are stored with are undone), for a text that takes words as a value: <c>h.T("chart.series", ("name", h.Plain("catalog.series.a")))</c>. Makes a string: not for a row.</summary>
    public readonly string Plain(string key) => System.Net.WebUtility.HtmlDecode(Encoding.UTF8.GetString(Texts.Get(key)));

    /// <summary>A moment as the page writes it, for a text that holds one, in the person's zone and the language's date pattern (the same words as <see cref="Moment"/>, without the element). Makes a string: for a text, not for a row.</summary>
    public readonly string When(DateTimeOffset value)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.DateTime(b, value, Context.Zone, Texts.Format)]);
    }

    /// <summary>A moment in the family's one way (decision 522) as a string, for a text that holds one: <c>2 Dec 2026, 17:37</c>, <c>today 17:37</c>. The string is made (<see cref="When"/> is the numeric form).</summary>
    public readonly string StampText(DateTimeOffset value)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Stamp(b, value, Context.Now, Context.Zone, Texts.Format)]);
    }

    /// <summary>A notice's time as a string, short (<see cref="Format.Notice"/>): <c>Vor 2 Std.</c>, <c>Gestern, 18:30</c>, <c>Montag, 14:05</c>, <c>17. Dez.</c>.</summary>
    public readonly string NoticeText(DateTimeOffset value)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Notice(b, value, Context.Now, Context.Zone, Texts.Format)]);
    }

    /// <summary>A moment as <c>yyyy-MM-dd HH:mm</c> in UTC, whoever reads it. A page uses <see cref="When"/>, which is in the person's zone.</summary>
    public static string MomentText(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private readonly void PutFilled(byte[] text, ReadOnlySpan<(string Name, int Value)> values)
    {
        var rest = text.AsSpan();
        while (!rest.IsEmpty)
        {
            var open = rest.IndexOf((byte)'{');
            var close = open < 0 ? -1 : rest[open..].IndexOf((byte)'}');
            if (open < 0 || close < 0) { Put(rest); return; }
            var name = Encoding.ASCII.GetString(rest.Slice(open + 1, close - 1));
            var found = false;
            foreach (var (n, v) in values)
            {
                if (n != name) continue;
                Put(rest[..open]);
                var span = _w.GetSpan(16);
                if (!Utf8Formatter.TryFormat(v, span, out var written)) throw new InvalidOperationException("number");
                _w.Advance(written);
                found = true;
                break;
            }
            if (!found) throw new KeyNotFoundException($"The text has the placeholder '{{{name}}}' and no value was given for it.");
            rest = rest[(open + close + 1)..];
        }
    }

    public void Number(int value)
    {
        EndStart();
        var span = _w.GetSpan(16);
        if (!Utf8Formatter.TryFormat(value, span, out var n)) throw new InvalidOperationException("number");
        _w.Advance(n);
    }

    /// <summary>A moment as date and time of day in the person's zone (<c>30.11.2026 14:05</c>), as a <c>&lt;time&gt;</c> (<see cref="FormatWriters.At"/>).</summary>
    public void Moment(DateTimeOffset value) => this.At(value);

    /// <summary>Bytes the framework itself made (an encoded text, a finished fragment). Never bytes that came from a person.</summary>
    internal void Raw(ReadOnlySpan<byte> bytes)
    {
        EndStart();
        Put(bytes);
    }

    // ---- addresses ----

    /// <summary>Checks an address: relative (not starting with // or a backslash), http, https or mailto. Anything else is refused (SEC-02).</summary>
    public static bool IsSafeUrl(ReadOnlySpan<char> url)
    {
        foreach (var c in url) if (c < 0x20 || c == 0x7f) return false;
        var s = url.TrimStart(' ');
        if (s.Length == 0) return true;
        if (s[0] == '\\' || (s.Length > 1 && s[0] == '/' && (s[1] == '/' || s[1] == '\\'))) return false;
        var colon = s.IndexOf(':');
        if (colon < 0) return true;
        var stop = s.IndexOfAny('/', '?', '#');
        if (stop >= 0 && stop < colon) return true; // the colon belongs to the path or query, so it is a relative address
        var scheme = s[..colon];
        return scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase);
    }

    private void WriteUrl(string url)
    {
        if (!IsSafeUrl(url)) throw new ArgumentException("The address has a scheme that is not allowed here (only relative, http, https and mailto).", nameof(url));
        EncodeText(url);
    }

    // ---- bytes ----

    private readonly void Put(ReadOnlySpan<byte> bytes)
    {
        var span = _w.GetSpan(bytes.Length);
        bytes.CopyTo(span);
        _w.Advance(bytes.Length);
    }

    private readonly void EncodeText(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            var i = text.IndexOfAny(Special);
            var chunk = i < 0 ? text : text[..i];
            if (!chunk.IsEmpty)
            {
                var span = _w.GetSpan(Encoding.UTF8.GetMaxByteCount(chunk.Length));
                _w.Advance(Encoding.UTF8.GetBytes(chunk, span));
            }
            if (i < 0) return;
            Put(text[i] switch { '&' => Amp, '<' => Lt, '>' => Gt, '"' => Quot, _ => Apos });
            text = text[(i + 1)..];
        }
    }

    /// <summary>Encodes a text to a finished byte array (used once at start for the texts; not for the write path).</summary>
    internal static byte[] EncodeToBytes(string text)
    {
        var buffer = new ArrayBufferWriter<byte>(text.Length * 2);
        new Html(buffer, TextSet.Empty).EncodeText(text);
        return buffer.WrittenSpan.ToArray();
    }
}
