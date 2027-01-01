using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Files;

/// <summary>The entries the components show, made from what <c>ListFiles</c> gave; the one place a stored file becomes a list row.</summary>
public static class FileEntries
{
    public static IReadOnlyList<AttachmentEntry> Of(IEnumerable<StoredFile> files) =>
        [.. files.Select(f => new AttachmentEntry(f.Id, f.Name, f.Size, f.MediaType, f.CreatedAt, f.Links))];
}

/// <summary>The use of the space as a bar with its words (used of the whole, in MB); amber from 80 percent, red when it is full.</summary>
internal sealed class FileMeter(FileUse use) : IComponent
{
    /// <summary>False when the card round it already has the word as its heading (a card "Space" over a bar "Space" said it twice, A27).</summary>
    public bool Labelled { get; init; } = true;

    public void Write(ref Html h)
    {
        var usedMb = use.Used / 1048576.0;
        var quotaMb = use.Quota / 1048576.0;
        new Meter(usedMb, quotaMb) { LabelKey = Labelled ? "files.space" : null, TextKey = "files.used_of", Tone = use.Used >= use.Quota ? "danger" : use.Used * 5 >= use.Quota * 4 ? "warn" : "" }.Write(ref h);
    }
}

/// <summary>
/// The page of the person's files (decisions 407 and 413): the space used beside the upload field, and every file as a dense table or as a grid of tiles with the thumbnail of a picture (<c>?view=list|grid</c>), ordered by day, name or size
/// (<c>?sort=date|name|size</c>). Both views are plain links and work without script; the menu of a file (open, download, share by link, delete) is the same in both. The files that an app attached to its own rows (their owner key names the
/// row) are in this list too: it is the one place a person sees all they keep. The upload goes to <c>POST /files/upload</c> and comes back to this address, view and order kept. Any signed-in person; only their own files (the service names the
/// owner, DATA-03). One service call.
/// </summary>
[Page(FilePaths.List, Permissions.Session)]
internal sealed class FilesPage(ListFiles list, BaseAppOptions options) : Page
{
    private FileList _files = new([], new FileUse(0, 0, 0));
    private bool _grid;
    private FileSortKey _sort;
    private string _here = FilePaths.List;

    public override async ValueTask Load(PageContext c)
    {
        _grid = c.Query("view") == "grid";
        _sort = FileSort.Parse(c.Query("sort"));
        _here = c.Here;
        var result = await c.Run(list, new FileQuery());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _files = result.Value;
    }

    /// <summary>The address of this page with a view and an order (the default of each is left out).</summary>
    private static string Address(bool grid, FileSortKey sort)
    {
        var parts = new List<string>(2);
        if (grid) parts.Add("view=grid");
        if (sort != FileSortKey.Date) parts.Add("sort=" + FileSort.Word(sort));
        return parts.Count == 0 ? FilePaths.List : FilePaths.List + "?" + string.Join('&', parts);
    }

    private static readonly Column<AttachmentEntry>[] Columns =
    [
        new("files.col.name", static (ref Html h, AttachmentEntry f) => h.Text(f.Name)) { Link = static (ref Html h, AttachmentEntry f) => { if (FileMenu.OpensInBrowser(f.MediaType)) h.SetUrl(Attr.Href, "/files/", f.Id, "?inline=1"); else { h.SetUrl(Attr.Href, "/files/", f.Id); h.Flag(Attr.Download); } }, Wrap = true },
        new("files.col.size", static (ref Html h, AttachmentEntry f) => h.Bytes(f.Size)) { End = true },
        new("files.col.date", static (ref Html h, AttachmentEntry f) => h.Stamp(f.CreatedAt)) { From = ColumnFrom.M },
        new("files.col.shared", static (ref Html h, AttachmentEntry f) => { if (f.Links > 0) Badge.Write(ref h, "files.shared", BadgeKind.Wait); }) { From = ColumnFrom.L, PhoneHide = true },
    ];

    public override void Define(PageBody page)
    {
        page.Title("files.title").Sub("files.intro");
        // on a phone the order and the view are lines of the bar's one "⋮" (decision 523); the two capsules are for a wide screen
        page.HeadMenu(
            MenuItem.Heading("files.sort"),
            MenuItem.Link("files.sort.date", Address(_grid, FileSortKey.Date), null, current: _sort == FileSortKey.Date),
            MenuItem.Link("files.sort.name", Address(_grid, FileSortKey.Name), null, current: _sort == FileSortKey.Name),
            MenuItem.Link("files.sort.size", Address(_grid, FileSortKey.Size), null, current: _sort == FileSortKey.Size),
            MenuItem.Separator(),
            MenuItem.Heading("files.view"),
            MenuItem.Link("files.view.list", Address(false, _sort), null, current: !_grid),
            MenuItem.Link("files.view.grid", Address(true, _sort), null, current: _grid));
        var share = options.Files?.Share == true;
        // the space and the upload side by side on a wide screen, one under the other on a phone
        page.Add(new El(Tag.Div,
            new Card("files.space", new FileMeter(_files.Use) { Labelled = false }, new Muted("files.limits_hint")),
            new Card(null, new El(Tag.Div, new FileDrop(FilePaths.Upload, "file") { Id = "files-up", Hidden = [("owner", ""), ("return", _here)] }).Class("files-up"))).Class("duo"));
        var entries = FileSort.Apply(FileEntries.Of(_files.Files), _sort);
        page.Add(new El(Tag.Div,
            new Capsule("files.sort",
                new NavLink(Address(_grid, FileSortKey.Date), "files.sort.date", Current: _sort == FileSortKey.Date),
                new NavLink(Address(_grid, FileSortKey.Name), "files.sort.name", Current: _sort == FileSortKey.Name),
                new NavLink(Address(_grid, FileSortKey.Size), "files.sort.size", Current: _sort == FileSortKey.Size)),
            new Capsule("files.view",
                new NavLink(Address(false, _sort), "files.view.list", Current: !_grid),
                new NavLink(Address(true, _sort), "files.view.grid", Current: _grid))).Class("files-bar"));
        var empty = new EmptyState(Ic.Folder, "files.empty", "files.empty_text");
        if (_grid)
        {
            if (entries.Count == 0) page.Add(empty);
            else page.Add(new FileGrid("files.mine", [.. entries.Select(f => new FileTile(f.Name)
            {
                Thumb = FileMenu.HasThumb(f.MediaType) ? FilePaths.Thumb(f.Id) : null,
                Ending = FileTile.EndingOf(f.Name),
                Cat = FileMenu.Colour(f.MediaType),
                Href = FileMenu.OpensInBrowser(f.MediaType) ? FilePaths.Inline(f.Id) : FilePaths.Download(f.Id),
                Download = !FileMenu.OpensInBrowser(f.MediaType),
                MetaPart = new AttachmentMeta(f),
                Actions = FileMenu.Of(f, share, _here),
            })]));
        }
        else
        {
            var here = _here;
            page.Add(new Table<AttachmentEntry>(entries, Columns, "files.empty")
            {
                LabelKey = "files.mine",
                Variant = ListVariant.Table,
                Empty = empty,
                Actions = (ref Html h, AttachmentEntry f) => FileMenu.Of(f, share, here).Write(ref h),
            });
        }
    }
}

/// <summary>
/// The page that shares one file by link (FILE-04): the file, its links (live ones with the way to take them back, the others with their state), and the form that makes a new one: for how many days (1 to 90, 7 at first) and, if wanted, how many downloads at most.
/// Making a link asks the person to confirm it is them first (AUTH-15), and the answer to the post shows the address ONCE: it is never stored and never in a redirect, so a reload asks to send the form again, which makes another link. Only the owner's own files:
/// another person's id is a 404.
/// </summary>
[Page("/files/{id:guid}/share", Permissions.Session, MaxBody = 4096)]
internal sealed class FileSharePage(ReadFileWithLinks read, CreateFileLink create, TimeProvider clock) : Page
{
    private FileWithLinks? _file;
    private NewFileLink? _made;
    private string _origin = "", _back = FilePaths.List;
    private Guid _id;

    private static string ReturnOf(PageContext c) => RequestChecksLocal(c.Query("return")) ?? FilePaths.List;

    private static string? RequestChecksLocal(string? path) => Base.Service.RequestChecks.LocalOrNull(path) is { Length: <= 300 } ok ? ok : null;

    public override async ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _back = ReturnOf(c);
        var result = await c.Run(read, _id);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _file = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _back = ReturnOf(c);
        var days = int.TryParse(form.Get("days"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
        int? max = null;
        if (form.Get("max").Trim() is { Length: > 0 } m) max = int.TryParse(m, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        var result = await c.Run(create, new FileLinkInput(_id, days, max));
        if (!result.Ok) return PageResult.Again(result.Error!);
        _made = result.Value;
        _origin = c.Origin;
        return PageResult.Render();
    }

    private sealed class LinkRow(FileLinkRow link, DateTimeOffset now, string back) : IComponent
    {
        private sealed class Sub(FileLinkRow link) : IComponent
        {
            public void Write(ref Html h)
            {
                h.T("files.link_expires", ("date", h.StampText(link.ExpiresAt)));
                h.Text(" · ");
                if (link.MaxDownloads is { } max) h.T("files.link_downloads_of", ("n", link.Downloads), ("max", max)); else h.T("files.link_downloads", ("n", link.Downloads));
            }
        }

        private string EndedText()
        {
            if (link.RevokedAt is not null) return "files.state.revoked";
            return link.ExpiresAt <= now ? "files.state.expired" : "files.state.used";
        }

        public void Write(ref Html h)
        {
            IComponent end;
            if (link.Live(now)) end = new RowKeys(null, MenuItem.Link("files.revoke", FilePaths.RevokeLink(link.Id) + "?return=" + Uri.EscapeDataString(back), Ic.X, danger: true));
            else end = Badge.Gone(EndedText());
            new ListRow(new Lead(Ic.Globe, link.Live(now) ? null : "f"), new Inline<DateTimeOffset>(static (ref Html w, DateTimeOffset at) => w.T("files.link_title", ("date", w.When(at))), link.CreatedAt), new Sub(link), end).Write(ref h);
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("files.share_title").Back(_back).Layout("narrow stack");
        if (_made is { } made)
        {
            var url = _origin + FilePaths.Public(made.Token);
            page.AddDialog(new DialogCard("files.link_made", FilePaths.Share(_id, _back),
                [
                    Notice.Warn("files.link_once"),
                    new El(Tag.Div, new CopyText(url, "files.copy")).Class("line"),
                    new Muted(new Inline<DateTimeOffset>(static (ref Html h, DateTimeOffset at) => h.T("files.link_expires", ("date", h.StampText(at))), made.ExpiresAt)),
                ],
                [], [new LinkButton(FilePaths.Share(_id, _back), "files.done", ButtonKind.Primary) { IconName = Ic.Check }]));
            return;
        }
        var file = _file!.File;
        page.Add(new Card("files.share_file", new ListRow(new Lead("file"), new Text(file.Name), new FileFacts(file))));
        var now = clock.GetUtcNow();
        var form = new Form(FilePaths.Share(_id, _back),
            new FormControl("days", "files.days", Form, ControlKind.Number, 3, FileRules.DefaultLinkDays.ToString(System.Globalization.CultureInfo.InvariantCulture)).Range("1", FileRules.MaxLinkDays.ToString(System.Globalization.CultureInfo.InvariantCulture)).Hint("files.days_hint").Required(),
            new FormControl("max", "files.max", Form, ControlKind.Number, 5).Range("1", FileRules.MaxLinkDownloads.ToString(System.Globalization.CultureInfo.InvariantCulture)).Hint("files.max_hint"),
            new El(Tag.Div, Button.Primary("files.link_make", Ic.Globe)).Class("form-actions")) { Confirms = CreateFileLink.Purpose };
        page.Add(new Card("files.link_new", new ProblemNotice(Form.Problem), new Muted("files.link_warning"), form));
        page.Add(new Card("files.links", _file.Links.Count == 0 ? new Muted("files.links_none") : new RowList([.. _file.Links.Select(l => (IComponent)new LinkRow(l, now, _back))])));
    }
}

/// <summary>The size and the day of a file, as the second line of its row.</summary>
internal sealed class FileFacts(StoredFile file) : IComponent
{
    public void Write(ref Html h)
    {
        h.Bytes(file.Size);
        h.Text(" · ");
        h.Stamp(file.CreatedAt);
    }
}

/// <summary>
/// What the delete of a file posts (decision 484, P4): the file goes to the bin at once, its links stop, and the toast says "File deleted" with Undo; the bytes go after 30 days. No question: the step can be undone. Only the owner's files: another
/// person's id is a 404, as for one that is not there (DATA-03). It takes no get.
/// </summary>
[Page("/files/{id:guid}/delete", Permissions.Session, PostOnly = true, MaxBody = 4096)]
internal sealed class FileDeletePage(DeleteFile delete) : Page
{
    private static string ReturnOf(PageContext c) => Base.Service.RequestChecks.LocalOrNull(c.Query("return")) is { Length: <= 300 } ok ? ok : FilePaths.List;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(delete, id);
        if (!result.Ok) return PageResult.Fail(result.Error!);
        var back = ReturnOf(c);
        // the hint carries one short address: the way back is kept when it is short (the cookie holds 400 characters)
        return PageResult.Redirect(back, "files.deleted", action: new HintAction(FilePaths.Restore(id, back.Length <= 120 ? back : null), "common.undo", Post: true));
    }
}

/// <summary>The Undo of the toast after a file was deleted: it comes out of the bin and its links open again. Only the owner's file and only within 30 days; anything else is 404. It takes no get.</summary>
[Page("/files/{id:guid}/restore", Permissions.Session, PostOnly = true, MaxBody = 4096)]
internal sealed class FileRestorePage(RestoreFile restore) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(restore, c.RouteGuid("id") ?? Guid.Empty);
        var back = Base.Service.RequestChecks.LocalOrNull(c.Query("return")) is { Length: <= 300 } ok ? ok : FilePaths.List;
        return result.Ok ? PageResult.Redirect(back, "files.restored") : PageResult.Fail(result.Error!);
    }
}

/// <summary>The question before a link is taken back: it stops opening at once. Only the owner's links: another person's id is a 404.</summary>
[Page("/files/links/{id:guid}/revoke", Permissions.Session, MaxBody = 4096)]
internal sealed class FileLinkRevokePage(RevokeFileLink revoke) : Page
{
    private Guid _id;
    private string _back = FilePaths.List;

    private static string ReturnOf(PageContext c) => Base.Service.RequestChecks.LocalOrNull(c.Query("return")) is { Length: <= 300 } ok ? ok : FilePaths.List;

    public override ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _back = ReturnOf(c);
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(revoke, c.RouteGuid("id") ?? Guid.Empty);
        // back to the page that shares the file, which is where the link was seen
        return result.Ok ? PageResult.Redirect(FilePaths.Share(result.Value, ReturnOf(c) == FilePaths.List ? null : ReturnOf(c)), "files.revoked") : PageResult.Fail(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("files.revoke_title").AddDialog(new ConfirmDialog("files.revoke_title", [new Muted("files.revoke_text")], "files.revoke", FilePaths.RevokeLink(_id) + "?return=" + Uri.EscapeDataString(_back), _back));
}

/// <summary>The card of the account page (decision 407): the space used and the way to the page of the files. Drawn only for an app that sets <c>BaseAppOptions.Files</c>.</summary>
internal sealed class FilesCard(FileUse use) : IComponent
{
    public void Write(ref Html h) =>
        new Card("files.account", new FileMeter(use), new El(Tag.Div, new LinkButton(FilePaths.List, "files.open_page", ButtonKind.Outline) { IconName = Ic.Folder }).Class("form-actions")).Write(ref h);
}
