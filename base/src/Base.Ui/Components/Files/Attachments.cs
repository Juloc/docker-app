namespace Base.Ui;

/// <summary>A file of a person as the list shows it (the web module makes it from a stored file): the id the links are made of, the cleaned name, the size, the sniffed type, when it was stored and how many live links it has.</summary>
public sealed record AttachmentEntry(Guid Id, string Name, long Size, string MediaType, DateTimeOffset CreatedAt, int Links = 0);

/// <summary>
/// The files that belong to something of an app (decision 407, FILE-05): a list of the files of one owner key (<c>item:42</c>), each with a menu (open when it is a picture or a pdf, download, share by link, delete), and under it the upload field
/// (<see cref="FileDrop"/>, with the owner key and the page to return to as hidden fields before the file). Everything is links and forms of the file part: it works without script, and with script the field takes dropped files. The list comes from the service
/// <c>ListFiles</c> (one call) and the page that shows it passes the entries here; the component knows no SQL and no disk. Put it inside a <see cref="Card"/> of the page. A page that shows two lists gives each its own <see cref="Id"/>.
/// </summary>
/// <param name="ownerKey">The app's label of what the files belong to (<c>item:42</c>, empty for the person's own files); it travels with the upload.</param>
/// <param name="files">What <c>ListFiles</c> gave for this owner key.</param>
/// <param name="returnTo">The page the upload comes back to (a path of this server), usually the page that shows this list.</param>
public sealed class Attachments(string ownerKey, IReadOnlyList<AttachmentEntry> files, string returnTo) : IComponent
{
    /// <summary>Whether a person may add files here (false: only the list, for a person who reads).</summary>
    public bool CanUpload { get; init; } = true;

    /// <summary>Whether the menu offers "Share by link" (the app set <c>FilesOptions.Share</c>).</summary>
    public bool CanShare { get; init; } = true;

    /// <summary>As <see cref="FileDrop.Accept"/>.</summary>
    public string Accept { get; init; } = "";

    /// <summary>Whether a picture asks for its thumbnail (FILE-06). False where the files are made up (the catalogue, which may run in an app without <c>Files</c>, so the door is not there and the request would be a 404).</summary>
    public bool Thumbs { get; init; } = true;

    /// <summary>The id of the file input; two lists on one page need two.</summary>
    public string Id { get; init; } = "attach";

    public void Write(ref Html h)
    {
        var content = new List<IComponent>();
        if (files.Count == 0) content.Add(new Muted("files.attachments_empty"));
        else
            content.Add(new RowList(files.Select(f =>
            {
                return (IComponent)new ListRow(Thumbs && FileMenu.HasThumb(f.MediaType) ? new Avatar { Image = FilePaths.Thumb(f.Id), Square = true } : new Lead("file"), new Text(f.Name), new AttachmentMeta(f), FileMenu.Of(f, CanShare, returnTo));
            })));
        if (CanUpload)
            content.Add(new FileDrop(FilePaths.Upload, "file") { Id = Id, HintKey = "files.drop_hint", Accept = Accept, Hidden = [("owner", ownerKey), ("return", returnTo)] });
        new El(Tag.Div, [.. content]).Class("stack").Write(ref h);
    }
}

/// <summary>
/// What every list of files shares (the rows of <see cref="Attachments"/>, the table and the tiles of the page of the files): which types get a thumbnail and which open in the browser, and the menu of one file (open, download, share by link,
/// delete). One place, so a list and a grid never disagree about a file (FILE-03, FILE-06).
/// </summary>
public static class FileMenu
{
    private static readonly string[] Inline = ["image/png", "image/jpeg", "image/gif", "image/webp", "application/pdf"];

    // the types that get a thumbnail (FILE-06); the image has a fixed size (the avatar's), so nothing jumps when it arrives (SHELL-02). A picture without a thumbnail shows an empty tile.
    private static readonly string[] Pictures = ["image/png", "image/jpeg", "image/gif", "image/webp"];

    /// <summary>Whether the type is one a thumbnail is made of (the thumb door answers 404 for every other, so the page does not ask).</summary>
    public static bool HasThumb(string mediaType) => Array.IndexOf(Pictures, mediaType) >= 0;

    /// <summary>The colour (0 to 9) a file of this type has on its tile when it has no thumbnail: pictures, pdf, archives, text and the rest each their own.</summary>
    public static int Colour(string mediaType) => mediaType switch { "application/pdf" => 8, "application/zip" => 1, "text/plain" => 4, _ when HasThumb(mediaType) => 2, _ => 6 };

    /// <summary>Whether the browser may show the type itself (a picture or a pdf); any other type is a download (FILE-03).</summary>
    public static bool OpensInBrowser(string mediaType) => Array.IndexOf(Inline, mediaType) >= 0;

    /// <summary>The menu of a file: open (when the browser can show it), download, share by link (when the app allows it), delete. <paramref name="returnTo"/> is the page the questions lead back to.</summary>
    public static Menu Of(AttachmentEntry f, bool canShare, string returnTo)
    {
        var items = new List<MenuItem>();
        if (OpensInBrowser(f.MediaType)) items.Add(MenuItem.Link("files.open", FilePaths.Inline(f.Id), Ic.External));
        items.Add(MenuItem.Link("files.download", FilePaths.Download(f.Id), "download") with { Download = true });
        if (canShare) items.Add(MenuItem.Link("files.share", FilePaths.Share(f.Id, returnTo), Ic.Globe));
        items.Add(MenuItem.Separator());
        items.Add(MenuItem.Post("files.delete", FilePaths.Delete(f.Id, returnTo), Ic.Trash, true));
        return new Menu("files.actions", [.. items]);
    }
}

/// <summary>The second line of a file: its size, the day it was stored and, when it has live links, "shared by link". Written with the formats of the request, so a list and a grid say the same words.</summary>
public sealed class AttachmentMeta(AttachmentEntry file) : IComponent
{
    public void Write(ref Html h)
    {
        h.Bytes(file.Size);
        h.Text(" · ");
        h.Stamp(file.CreatedAt);
        if (file.Links > 0) { h.Text(" · "); h.T("files.shared"); }
    }
}
