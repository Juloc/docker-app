using Base.Core;
using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>The caps of a folder upload (<see cref="UploadPaths"/>): how many files, how deep, how long a path, how many bytes in all.</summary>
public sealed record UploadLimits(int MaxFiles = 500, int MaxDepth = 8, int MaxPathLength = 240, long MaxTotalBytes = 50L * 1024 * 1024);

/// <summary>One file of an upload with the relative path that was checked (<c>site/css/a.css</c>, never absolute, never with <c>..</c>).</summary>
public readonly record struct UploadedFile(string Path, IFormFile File);

/// <summary>
/// Reads and checks the relative paths of a folder upload (<see cref="FileDrop.Folder"/>, SEC-04). The browser sends each file's path inside the folder as its file name, and that name comes from the client: it is data
/// like any other, so nothing is trusted. A path is refused when it is empty, has a <c>..</c> or a <c>.</c> segment, an empty segment (<c>a//b</c>), starts with <c>/</c> or a drive letter, has a backslash, a NUL or any
/// control character, is longer than the cap or deeper than the cap. A post is refused when it has more files than the cap or more bytes in all, or two files with one path. What the app does with the path afterwards
/// (it should still join it to its own folder and check the result stays inside, a second line) is the app's. The pure check is <see cref="TryClean"/>.
/// </summary>
public static class UploadPaths
{
    /// <summary>The check of one path: true and the path as it is, or false.</summary>
    public static bool TryClean(string? path, UploadLimits limits, out string clean)
    {
        clean = "";
        if (string.IsNullOrEmpty(path) || path.Length > limits.MaxPathLength) return false;
        if (path[0] == '/' || (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))) return false;
        foreach (var c in path) if (c == '\\' || c < ' ' || c == '\u007f' || (c >= '\u0080' && c <= '\u009f')) return false;
        var depth = 0;
        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..") return false;
            if (++depth > limits.MaxDepth) return false;
        }
        clean = path;
        return true;
    }

    /// <summary>Checks every file of the field <paramref name="field"/>: the files with their paths, or an error (<c>upload.path</c>, <c>upload.too_many</c>, <c>upload.too_large</c>, <c>upload.double</c>).</summary>
    public static Result<IReadOnlyList<UploadedFile>> Read(IFormFileCollection files, string field, UploadLimits? limits = null)
    {
        limits ??= new UploadLimits();
        var list = new List<UploadedFile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var file in files)
        {
            if (file.Name != field) continue;
            if (file.Length == 0 && string.IsNullOrEmpty(file.FileName)) continue;   // a chooser left empty (the other of FilesAndFolder) posts a part with no name and no bytes
            if (list.Count >= limits.MaxFiles) return Error.Invalid("upload.too_many", "Too many files.");
            if (!TryClean(file.FileName, limits, out var path)) return Error.Invalid("upload.path", "A file has a path that is not allowed.");
            total += file.Length;
            if (total > limits.MaxTotalBytes) return Error.Invalid("upload.too_large", "The files are too large in all.");
            if (!seen.Add(path)) return Error.Invalid("upload.double", "Two files have the same path.");
            list.Add(new UploadedFile(path, file));
        }
        return list;
    }
}
