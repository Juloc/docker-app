namespace Base.Ui;

/// <summary>The addresses of the file part (decision 407). The doors are listed with their proofs in <c>RawDoors.Files</c> of the web module; the pages are the ones of <c>FilePages</c>.</summary>
public static class FilePaths
{
    /// <summary>The page of the person's files (the upload field, the quota, every file with its actions).</summary>
    public const string List = "/files";

    /// <summary>POST: the form of <see cref="FileDrop"/> with <c>owner</c> and <c>return</c> fields sends the file here.</summary>
    public const string Upload = "/files/upload";

    public const string DownloadPattern = "/files/{id:guid}", PublicPattern = "/f/{token}";

    public const string ThumbPattern = "/files/{id:guid}/thumb";

    /// <summary>The thumbnail of a picture (FILE-06); 404 when the file has none (not a picture, too large, or not made yet).</summary>
    public static string Thumb(Guid id) => $"/files/{id}/thumb";

    public static string Download(Guid id) => $"/files/{id}";

    /// <summary>The same, shown in the browser when the type is a picture or a pdf (any other type is still a download, FILE-03).</summary>
    public static string Inline(Guid id) => $"/files/{id}?inline=1";

    /// <summary>The page that makes and takes back links of a file; <paramref name="returnTo"/> is where its back link and its end lead (a path of this server).</summary>
    public static string Share(Guid id, string? returnTo = null) => $"/files/{id}/share" + Return(returnTo);

    /// <summary>The question before a file is deleted.</summary>
    public static string Delete(Guid id, string? returnTo = null) => $"/files/{id}/delete" + Return(returnTo);

    public static string Restore(Guid id, string? returnTo = null) => $"/files/{id}/restore" + Return(returnTo);

    private static string Return(string? returnTo) => string.IsNullOrEmpty(returnTo) ? "" : "?return=" + Uri.EscapeDataString(returnTo);

    public static string RevokeLink(Guid link) => $"/files/links/{link}/revoke";

    /// <summary>The address a link of a file has; the token comes from <c>CreateFileLink</c> and is shown once.</summary>
    public static string Public(string token) => $"/f/{token}";
}
