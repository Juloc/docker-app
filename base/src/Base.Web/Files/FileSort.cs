using Base.Ui;

namespace Base.Web.Files;

/// <summary>How the page of the files orders what <c>ListFiles</c> gave: by the day (newest first, as the list comes), by name (A to Z) or by size (largest first). The key is read from the address; anything else is the day.</summary>
public enum FileSortKey { Date, Name, Size }

/// <summary>The ordering of the page of the files (decision 413): pure, in memory, at most the 200 files the service reads. A tie is broken by the id, so a reload never reshuffles equal names.</summary>
public static class FileSort
{
    public static FileSortKey Parse(string? text) => text switch { "name" => FileSortKey.Name, "size" => FileSortKey.Size, _ => FileSortKey.Date };

    /// <summary>The word of the key as it stands in an address.</summary>
    public static string Word(FileSortKey key) => key switch { FileSortKey.Name => "name", FileSortKey.Size => "size", _ => "date" };

    public static IReadOnlyList<AttachmentEntry> Apply(IReadOnlyList<AttachmentEntry> files, FileSortKey key) => key switch
    {
        FileSortKey.Name => [.. files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Id)],
        FileSortKey.Size => [.. files.OrderByDescending(f => f.Size).ThenBy(f => f.Id)],
        _ => [.. files.OrderByDescending(f => f.CreatedAt).ThenBy(f => f.Id)],
    };
}
