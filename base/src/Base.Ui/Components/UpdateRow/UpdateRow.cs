using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>Where one update is: <c>Ready</c> (the button is there), <c>Running</c> (the live area), <c>Done</c> (current, with a badge) or <c>Failed</c> (put back, with the step that failed).</summary>
public enum UpdateRowState { Ready, Running, Done, Failed }

/// <summary>The picture of an update in a row: the family picture, or the symbol in a tile.</summary>
internal static class UpdatePicture
{
    public static void Write(ref Html h, string? image, string symbol)
    {
        h.Open(Tag.Span); h.Class("ur-pic"u8);
        if (image is not null)
        {
            h.Open(Tag.Img); h.Class("ur-img"u8); h.Set(Attr.Src, image); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "128"); h.Set(Attr.Height, "128"); h.Close(Tag.Img);
        }
        else
        {
            h.Class("sym"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, IconSprite.Has(symbol) ? symbol : Ic.Refresh);
        }
        h.Close(Tag.Span);
    }
}

/// <summary>The two tags of an update, in <see cref="UpdateRow"/> and <see cref="UpdateHead"/>: security (warn tone, shield), restart (info tone, power).</summary>
internal static class UpdateTags
{
    /// <summary><paramref name="titled"/>: the word is the tooltip too, for a list that draws the tags as symbols when it is narrow.</summary>
    public static void Write(ref Html h, bool security, bool restart, bool titled = false)
    {
        if (security) Badge.Tagged(ref h, "warn", Ic.Shield, "updaterow.tag_security", titled);
        if (restart) Badge.Tagged(ref h, "info", "power", "updaterow.tag_restart", titled);
    }
}

/// <summary>
/// A key of its own for an <see cref="UpdateRow"/> that waits for something else than an update (a machine that needs a restart, an app that did not come back): it stands where "Update" stands and keeps its words on a phone too.
/// </summary>
/// <param name="TextKey">The words of the key (a text of the app: "Restart now", "Fix").</param>
/// <param name="IconName">Its symbol.</param>
/// <param name="Question">A path of this server with a <see cref="DialogCard"/> or <see cref="ConfirmDialog"/>: the key opens that question over the page (without script as a page). Null: the key posts to <see cref="UpdateRow.ActionAddress"/>.</param>
public sealed record UpdateRowKey(string TextKey, string IconName, string? Question = null);

/// <summary>
/// One update in the list of an updates page (the owner's design of 22 December): the family picture (or a symbol tile), the name as a link to the detail page, "from to" and the size, small tags (security, restart), a live area
/// (five step marks and the words of the step now, written hidden until it runs) and at the end two white raised keys, "Update" (the owner's one exception to "no action buttons in list rows": this list only) and "Skip" (on a
/// phone round icon keys). No menu: the name (and the row) opens the detail page. A row that runs or is done hides the keys but keeps their room; the percent and the state badge stand there, so nothing moves and the row has one
/// height in every state. Texts: <c>updaterow.*</c>; names, versions and the live words are the app's data (encoded). Put the rows in an <see cref="UpdateList"/>.
/// </summary>
/// <param name="name">The name of what is updated ("Finanzen", "Heimserver", "Agent").</param>
/// <param name="detailHref">The detail page of this update (a path of this server): its timeline.</param>
public sealed class UpdateRow(string name, string detailHref) : IComponent
{
    private readonly string _detail = RequestChecks.LocalOrNull(detailHref) ?? throw new ArgumentException("An update's detail page is a path of this server.", nameof(detailHref));
    private string? _image, _action, _skip;
    private (string TextKey, string IconName, string Tone)[] _marks = [];

    /// <summary>The id of the update (<c>data-id</c>), for a page's script or a test.</summary>
    public string? Id { get; init; }

    public UpdateRowState State { get; init; }

    /// <summary>The version now and the version it becomes (words of the app); both null writes no version line.</summary>
    public string? From { get; init; }
    public string? To { get; init; }

    /// <summary>The size of the download in bytes (written as "84 MB" in the person's language); null writes none.</summary>
    public long? SizeBytes { get; init; }

    /// <summary>The family picture (a path of this server, <c>IsOwnImagePath</c>); null draws the symbol of <see cref="Symbol"/> in a tile.</summary>
    public string? ImageHref { get => _image; init => _image = value is null || RequestChecks.IsOwnImagePath(value) ? value : throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(ImageHref)); }

    public string Symbol { get; init; } = Ic.Refresh;

    /// <summary>Tags: this update closes a security hole; this update restarts what it updates.</summary>
    public bool Security { get; init; }
    public bool Restart { get; init; }

    /// <summary>The app's own marks ("new major version", "Database"): tags of this row after security and restart, drawn as those two (on a narrow list they give way as they do). Each is a text key of the app, an icon name and a tone of
    /// <see cref="Badge"/>: <c>info</c>, <c>warn</c> or <c>gone</c>. <c>gone</c> is for broken things only. At most two; more, or another tone, throws when the row is made.</summary>
    public (string TextKey, string IconName, string Tone)[] Marks { get => _marks; init => _marks = Checked(value); }

    /// <summary>The second line (the reason, the note, the versions) may wrap: at most two lines on a wide list, three on a narrow one, then an ellipsis; the picture, the name and the keys stay where they are. On a narrow list it wins over
    /// <see cref="NowShort"/>. While the row is <see cref="UpdateRowState.Running"/> it does not apply, so nothing moves during the progress.</summary>
    public bool WrapNote { get; init; }

    /// <summary>Failed and the old version runs again: the badge says "put back" with its symbol (so <see cref="Now"/> says only why), and with an <see cref="ActionAddress"/> the row keeps the first key, now "Try again".</summary>
    public bool PutBack { get; init; }

    /// <summary>The step that runs (0 to 4: backup, download, install, restart, check); for Failed the step that failed. The marks before it are done.</summary>
    public int Step { get; init; }

    /// <summary>How far the step that runs is, 0 to 100 (drawn in steps of ten).</summary>
    public int StepPercent { get; init; }

    /// <summary>The whole update, 0 to 100, written beside the live area while Running.</summary>
    public int Percent { get; init; }

    /// <summary>The words of what is going on now ("Herunterladen · 40 von 72 MB"), while Running or Failed (encoded).</summary>
    public string? Now { get; init; }

    /// <summary>What a narrow list shows in place of <see cref="Now"/> and of the second line ("Put back", "Downloading"): a few words that stand whole on a phone. A wide list shows the full ones.</summary>
    public string? NowShort { get; init; }

    /// <summary>Done (or <see cref="Undo"/>): the line that replaces the version ("2.3.0 läuft · gerade eben"); null says "{to} runs" for Done.</summary>
    public string? Note { get; init; }

    /// <summary>Where the key "Update" posts to (a path of this server, with the session's token); null writes no such key (a row that cannot be started by this person).</summary>
    public string? ActionAddress { get => _action; init => _action = Posted(value, nameof(ActionAddress)); }

    /// <summary>Hidden fields that travel with the post (which update).</summary>
    public (string Name, string Value)[] ActionFields { get; init; } = [];

    /// <summary>The first key says and does something else than "Update": see <see cref="UpdateRowKey"/>. A failed row with it shows its second line (<see cref="From"/>) on the red ground, without step marks and badge. A running or done row hides it as any key. The row is no update: the head of the list does not count it.</summary>
    public UpdateRowKey? Key { get; init; }

    /// <summary>A done row says all in its words (<see cref="Note"/>): no state badge at its end.</summary>
    public bool NoBadge { get; init; }

    /// <summary>A part of the caller's own in the place of the first key, written in every state (ready, running, done, failed, put back), for one that shows its progress itself (decision 999). The row then writes no key of its own, no
    /// percent, no state badge and no "put back" tag; the step marks and <see cref="Now"/> stay. The place has one width (on a narrow list the round size of a key), so nothing moves between states. Not together with
    /// <see cref="Open"/> or <see cref="ActionAddress"/>; a row with <see cref="Undo"/> ignores it. With a <see cref="Key"/> the part stands where that key would and the row stays what the key makes it: no update (the head does not count it), a failed one shows its second line (decision 1025).</summary>
    public IComponent? Do { get; init; }

    /// <summary>The purpose of the dangerous step the key "Update" posts to (<see cref="PostButton.Confirms"/>: the press is the confirmation); null for none.</summary>
    public string? Confirms { get; init; }

    /// <summary>A link key in the place of "Update" for a row that has none to start ("Open"); null writes none.</summary>
    public LinkButton? Open { get; init; }

    /// <summary>The row's "⋮" at the end (decision 956: repair, remove); it is hidden while the row runs; null writes none.</summary>
    public Menu? More { get; init; }

    private readonly MenuItem[] _actions = [];

    /// <summary>What else can be done with what the row is of, in place of <see cref="More"/> (not both): the same <see cref="MenuItem.Link"/> and <see cref="MenuItem.Post"/> as <see cref="RowKeys"/> takes. Each stands as a key after the row's
    /// first key once the ROW is wide enough, else as a line of the "⋯", never both (decision 1072); the rows of a list keep their keys in columns. They are hidden while the row runs, as <see cref="More"/> is (not with <see cref="TwoPlaces"/>:
    /// there the page leaves out what cannot be done then).</summary>
    public MenuItem[] Actions { get => _actions; init => _actions = RowKeys.Columns.Checked(value, nameof(Actions)); }

    /// <summary>As <see cref="RowKeys.DangerInMenu"/>, for <see cref="Actions"/>.</summary>
    public bool? DangerInMenu { get; init; }

    /// <summary>Where the key "Skip" (or, with <see cref="Undo"/>, "Show it again") posts to (a path of this server); null writes no such key.</summary>
    public string? SkipAddress { get => _skip; init => _skip = Posted(value, nameof(SkipAddress)); }

    /// <summary>Hidden fields that travel with that post.</summary>
    public (string Name, string Value)[] SkipFields { get; init; } = [];

    /// <summary>The row of an update the person skipped: no key "Update", and the skip form says "Show it again". It does not count in the head of its list. Its line is <see cref="Note"/>, else the versions.</summary>
    public bool Undo { get; init; }

    /// <summary>A row of a list of apps: the end has always two places of one width, the one key (Update, else <see cref="Open"/>) and the "⋮" (which stays while the row runs, so the page leaves out of it what cannot be done then). On a narrow list both are round keys.</summary>
    public bool TwoPlaces { get; init; }

    /// <summary>What is new in this version: the small key behind the name, which opens them on the spot; null (or no lines) writes no key.</summary>
    public UpdateNotes? Notes { get; init; }

    private static (string TextKey, string IconName, string Tone)[] Checked((string TextKey, string IconName, string Tone)[] marks)
    {
        ArgumentNullException.ThrowIfNull(marks, nameof(Marks));
        if (marks.Length > 2) throw new ArgumentException("A row has at most two marks of the app.", nameof(Marks));
        foreach (var mark in marks)
            if (mark.Tone is not ("info" or "warn" or "gone")) throw new ArgumentException($"A mark's tone is info, warn or gone, not '{mark.Tone}'.", nameof(Marks));
        return [.. marks];
    }

    private static string? Posted(string? value, string name) => value is null || RequestChecks.IsLocalPath(value) ? value : throw new ArgumentException("The action is a path of this server.", name);

    private static readonly Attr DataId = Attr.Data("id"), DataState = Attr.Data("state");

    // the columns of the further actions for these rows (a list's, or a row's alone); null when none has any
    internal static RowKeys.Columns? ColumnsOf(TextSet texts, IReadOnlyList<UpdateRow> rows)
    {
        if (rows.All(r => r.Actions.Length == 0)) return null;
        // what stands in a row beside the columns (rem): picture, padding and gaps 5, the name 14, the first key, "Skip", the tags
        var tags = rows.Max(r => ((r.Security ? 1 : 0) + (r.Restart ? 1 : 0) + r._marks.Length + (r.State == UpdateRowState.Failed && r.PutBack ? 1 : 0)) * 7.5);
        var first = rows.Any(r => r.Do is not null || r.Key is not null || r.Open is not null || r._action is not null || r.TwoPlaces) ? 10.5 : 0;
        return RowKeys.Columns.Of(texts, rows.Select(r => (r.Actions, r.DangerInMenu)), 5 + 14 + first + (rows.Any(r => r._skip is not null) ? 7 : 0) + tags);
    }

    public void Write(ref Html h) => Write(ref h, ColumnsOf(h.Texts, [this]));

    internal void Write(ref Html h, RowKeys.Columns? columns)
    {
        if (Actions.Length > 0 && More is not null) throw new ArgumentException("An update row has a menu (More) or actions (Actions), not both.", nameof(Actions));
        var mine = Undo ? null : Do;
        if (mine is not null && (Open is not null || _action is not null)) throw new ArgumentException("A row with a part of its own (Do) has no link or action of the row beside it.", nameof(Do));
        h.Use("c/UpdateRow.css");
        h.Use("c/RowKeys.css");
        h.Use("c/UpdateBadge.css");
        var running = State == UpdateRowState.Running;
        var live = running || State == UpdateRowState.Failed && Key is null;
        var wrap = WrapNote && !running;
        var brief = wrap ? null : NowShort;      // the whole words may wrap, so the short ones are not written
        h.Open(Tag.Li); h.Class("ur-row"u8); if (running) h.Class("is-run"u8); else if (State == UpdateRowState.Failed) h.Class("is-fail"u8); else if (State == UpdateRowState.Done) h.Class("is-ok"u8);
        if (Undo) h.Class("is-skip"u8);
        var putBack = State == UpdateRowState.Failed && PutBack;
        var retry = putBack && !Undo && _action is not null;
        if (retry) h.Class("is-retry"u8);
        if (Key is not null) h.Class("is-own"u8);
        if (brief is not null) h.Class("has-short"u8);
        if (wrap) h.Class("is-wrap"u8);
        if (_marks.Length > 0) h.Class("has-marks"u8);
        if (TwoPlaces) h.Class("ur-two"u8);
        if (mine is not null) h.Class("has-do"u8);
        if (Id is not null) h.Set(DataId, Id);
        h.Set(DataState, State.ToString().ToLowerInvariant());
        h.Open(Tag.Div); h.Class("row"u8);
        // the picture
        UpdatePicture.Write(ref h, _image, Symbol);
        // name, version line, live area
        h.Open(Tag.Div); h.Class("g"u8);
        var notes = Notes is { Any: true } ? Notes : null;
        var noteId = notes is null ? null : "nt-" + string.Concat(_detail.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')).Trim('-');
        h.Open(Tag.Span); h.Class("ur-nl"u8);
        h.Open(Tag.A); h.Class("rn"u8); h.Class("ur-name"u8); h.Set(Attr.Href, _detail);
        if (Key?.Question is { } asks && asks == _detail) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }      // the name leads where the key leads: the same dialog over the page
        h.Text(name); h.Close(Tag.A);
        notes?.WriteKey(ref h, noteId!, _detail);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rm"u8); h.Class("ur-sub"u8); if (live) h.Flag(Attr.Hidden);
        if (brief is not null) { h.Open(Tag.Span); h.Class("ur-long"u8); WriteSub(ref h); h.Close(Tag.Span); Brief(ref h); }
        else WriteSub(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("ur-live"u8); if (!live) h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Class("ur-strip"u8); h.Set(Attr.AriaHidden, "true");
        var step = Math.Clamp(Step, 0, 4);
        for (var i = 0; i < 5; i++)
        {
            h.Open(Tag.I);
            if (live)
            {
                if (i < step || (State == UpdateRowState.Done)) h.Class("ok"u8);
                else if (i == step) { h.Class(State == UpdateRowState.Failed ? "fail" : "run"); if (State == UpdateRowState.Running) h.Class(Share[Math.Clamp(StepPercent, 0, 100) / 10]); }
            }
            h.Close(Tag.I);
        }
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("ur-now"u8);
        if (brief is not null) { h.Open(Tag.Span); h.Class("ur-long"u8); h.Text(Now ?? ""); h.Close(Tag.Span); Brief(ref h); }
        else h.Text(Now ?? "");
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        // tags: for wide screens (the stylesheet hides them on a phone, but a skipped row keeps them as small icons)
        h.Open(Tag.Span); h.Class("ur-tags"u8);
        if (retry) Badge.Tagged(ref h, "warn", "refund", "updatehistory.put_back", true);      // the first key stands where the state would
        UpdateTags.Write(ref h, Security, Restart, true);
        foreach (var (textKey, icon, tone) in _marks) Badge.Tagged(ref h, tone, icon, textKey, true);
        h.Close(Tag.Span);
        // the end: two keys that always have their room (a row that runs or is done only hides them, so nothing moves), with the percent and the state standing in the room of the first
        h.Open(Tag.Span); h.Class("row-end"u8);
        h.Open(Tag.Span); h.Class("ur-slot"u8);
        if (mine is not null) { h.Open(Tag.Span); h.Class("ur-do"u8); mine.Write(ref h); h.Close(Tag.Span); }
        else if (!Undo && Key is { } own && (own.Question ?? _action) is not null)
        {
            h.Open(Tag.Span); h.Class("ur-one"u8);
            if (own.Question is { } question) new LinkButton(Posted(question, nameof(Key))!, own.TextKey, ButtonKind.Outline) { IconName = own.IconName, Mini = true, Dialog = true }.Write(ref h);
            else new PostButton(_action!, own.TextKey) { Kind = ButtonKind.Outline, IconName = own.IconName, Fields = ActionFields }.Write(ref h);
            h.Close(Tag.Span);
        }
        else if (!Undo && Key is null && _action is not null)
        {
            h.Open(Tag.Span); h.Class("ur-one"u8);
            new PostButton(_action, retry ? "updaterow.retry" : "updaterow.go") { Kind = ButtonKind.Outline, Mini = true, IconName = Ic.Refresh, Fields = ActionFields, PhoneRound = true, Confirms = Confirms }.Write(ref h);
            h.Close(Tag.Span);
        }
        else if (Open is not null) { h.Open(Tag.Span); h.Class("ur-one"u8); Open.Write(ref h); h.Close(Tag.Span); }
        if (mine is null)      // the caller's part says percent and state itself
        {
            h.Open(Tag.Span); h.Class("ur-pct"u8); if (!running) h.Flag(Attr.Hidden); h.Text(PartWords.PercentText[Math.Clamp(Percent, 0, 100)]); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ur-state"u8);
            if (NoBadge || Key is not null) { }
            else if (State == UpdateRowState.Done) Badge.Tagged(ref h, "ok", Ic.CheckCircle, "updaterow.state_done", true);
            else if (putBack) { if (!retry) Badge.Tagged(ref h, "gone", "refund", "updatehistory.put_back", true); }
            else if (State == UpdateRowState.Failed) Badge.Tagged(ref h, "gone", Ic.Alert, "updaterow.state_failed", true);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        if (_skip is not null)
        {
            h.Open(Tag.Span); h.Class(Undo ? "ur-undo" : "ur-skip");
            new PostButton(_skip, Undo ? "updaterow.undo" : "updaterow.skip") { Kind = ButtonKind.Outline, Mini = true, IconName = Undo ? Ic.Undo : Ic.X, Fields = SkipFields, PhoneRound = !Undo, TitleKey = Undo ? null : "updaterow.skip_title", ShortKey = Undo ? "updaterow.undo_short" : null }.Write(ref h);
            h.Close(Tag.Span);
        }
        if (columns is not null) { h.Open(Tag.Span); h.Class("ur-more"u8); columns.Write(ref h, name, Actions, DangerInMenu, More); h.Close(Tag.Span); }
        else if (More is not null) { h.Open(Tag.Span); h.Class("ur-more"u8); More.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        notes?.WritePopover(ref h, noteId!);
        h.Close(Tag.Li);
    }

    private void Brief(ref Html h) { h.Open(Tag.Span); h.Class("ur-brief"u8); h.Text(NowShort!); h.Close(Tag.Span); }

    private static readonly string[] Share = [.. Enumerable.Range(0, 11).Select(n => "ur-sp-" + n * 10)];

    private void WriteSub(ref Html h)
    {
        if (State == UpdateRowState.Done)
        {
            if (Note is not null) h.Text(Note); else if (To is not null) h.T("updaterow.runs", "to", To);
            return;
        }
        if (Undo && Note is not null) { h.Text(Note); return; }
        if (Undo && From is null && To is not null) { h.T("updaterow.version", "to", To); return; }
        var any = false;
        if (From is not null || To is not null)
        {
            if (From is not null) h.Text(From);
            if (From is not null && To is not null) { h.Gap(); h.Open(Tag.Span); h.Class("ur-arrow"u8); h.Set(Attr.AriaHidden, "true"); h.Text("\u2192"); h.Close(Tag.Span); h.Gap(); }
            if (To is not null) { h.Open(Tag.B); h.Text(To); h.Close(Tag.B); }
            any = true;
        }
        if (SizeBytes is { } size) { if (any) h.Text(" \u00b7 "); h.Bytes(size); }
    }
}

/// <summary>
/// The updates of one place (a machine, "Apps"): a card with an optional head (a symbol tile, the name, a second line and the count) and the <see cref="UpdateRow"/>s as a list. Every row keeps its 64 px, so a list does not jump
/// when one of its rows starts to run. Texts: <c>updatelist.*</c>.
/// </summary>
public sealed class UpdateList(IReadOnlyList<UpdateRow> rows) : IComponent
{
    /// <summary>The head: the name of the place (words of the app), a second line ("Debian 13 · Docker"), the symbol of its tile; a null title writes no head.</summary>
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string Symbol { get; init; } = "monitor";

    /// <summary>Nothing waits here: only the head, with the tag "up to date" in place of the count; rows are not written. Needs a <see cref="Title"/>.</summary>
    public bool Current { get; init; }

    /// <summary>A state of the place beside the count ("Restart needed", "Not answering": <c>Badge.OfText(words, BadgeKind.Info) { IconName = "power" }</c>); on a phone under the second line. With <see cref="Current"/> it stands
    /// in place of "up to date". Needs a <see cref="Title"/>.</summary>
    public Badge? Tag { get; init; }

    /// <summary>The rows post in the background and exchange these named parts of the page (<see cref="Base.Ui.SwapPart"/>, decision 1025): the list stands inside the <c>b-swap</c> element, so "Skip", "Show it again" and a row's own key act in place. A <see cref="JobKey"/> in a row still handles its own form. Null (the default): the rows post as ever.</summary>
    public IReadOnlyList<string>? SwapParts { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/UpdateRow.css");
        h.Open(Base.Ui.Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("ur-group"u8); if (Current) h.Class("ur-current"u8);
        if (Title is not null)
        {
            h.Open(Base.Ui.Tag.Div); h.Class("ur-gh"u8);
            h.Open(Base.Ui.Tag.Span); h.Class("ur-gpic"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, IconSprite.Has(Symbol) ? Symbol : "monitor"); h.Close(Base.Ui.Tag.Span);
            h.Open(Base.Ui.Tag.Div); h.Class("ur-gt"u8);
            h.Open(Base.Ui.Tag.H2); h.Class("ct"u8); h.Text(Title); h.Close(Base.Ui.Tag.H2);
            if (Subtitle is not null) { h.Open(Base.Ui.Tag.Span); h.Class("muted"u8); h.Text(Subtitle); h.Close(Base.Ui.Tag.Span); }
            h.Close(Base.Ui.Tag.Div);
            if (Tag is not null) { h.Open(Base.Ui.Tag.Span); h.Class("ur-gtag"u8); Tag.Write(ref h); h.Close(Base.Ui.Tag.Span); }
            if (Current) { if (Tag is null) Badge.Ok("updaterow.state_done").Write(ref h); }
            else if (rows.Count == 0 || rows.Any(r => !r.Undo))      // the group of the skipped ones has no count
            {
                h.Open(Base.Ui.Tag.Span); h.Class("ur-gn"u8);
                var waiting = rows.Count(r => r.State != UpdateRowState.Done && !r.Undo && r.Key is null);     // a row that is up to date is no update any more, a skipped one does not count, nor one that waits for something else (Key)
                if (waiting == 0) h.T("updaterow.state_done"); else if (waiting == 1) h.T("updatelist.count_one"); else h.T("updatelist.count", ("n", waiting));
                h.Close(Base.Ui.Tag.Span);
            }
            h.Close(Base.Ui.Tag.Div);
        }
        if (Current) { h.Close(Base.Ui.Tag.Section); return; }
        var swaps = Swap.Open(ref h, SwapParts);
        h.Open(Base.Ui.Tag.Ul); h.Class("list"u8); h.Class("ur-list"u8);
        var columns = UpdateRow.ColumnsOf(h.Texts, rows);
        foreach (var row in rows) row.Write(ref h, columns);
        h.Close(Base.Ui.Tag.Ul);
        if (swaps) h.Close(Base.Ui.Tag.BSwap);
        h.Close(Base.Ui.Tag.Section);
    }
}
