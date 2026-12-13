using Base.Service;

namespace Base.Ui;

/// <summary>
/// How a hint names its thing without text in the cookie (decision 571): the app registers one of these (scoped, in the container) and the page that shows the hint asks it once for the name of the item the hint carries (<see cref="HintItem"/>).
/// It answers with the item's title only when this caller may read it, through the app's own read service (for an item that was just deleted it reads the bin row); anything else is null and the hint shows its plain text. The name is cut
/// (<see cref="HintNames.Cut"/>) and written as text, so it is escaped (SEC-05). A thrown error is the same as null: a hint never fails a page.
/// </summary>
public interface IHintNames
{
    ValueTask<string?> NameOf(string kind, Guid id, Caller caller, CancellationToken ct);
}

/// <summary>The rules of the name of a hint: where it stands in the text, how long it may be, and the text that has none.</summary>
public static class HintNames
{
    /// <summary>The place in a hint's text that takes the name of the item (<c>{name}</c>).</summary>
    public const string Place = "name";

    /// <summary>The longest a name is in a hint, with its ellipsis.</summary>
    public const int MaxLength = 40;

    /// <summary>The suffix of the text a hint shows without the name (<c>hint.deleted.plain</c> for <c>hint.deleted</c>).</summary>
    public const string PlainSuffix = ".plain";

    /// <summary>The name cut to <see cref="MaxLength"/> characters, the last of them "…" when something was cut; surrounding blanks and control characters are gone. Null or empty stays null.</summary>
    public static string? Cut(string? name)
    {
        if (name is null) return null;
        var clean = string.Concat(name.Where(c => !char.IsControl(c))).Trim();
        if (clean.Length == 0) return null;
        if (clean.Length <= MaxLength) return clean;
        var end = MaxLength - 1;
        if (char.IsHighSurrogate(clean[end - 1])) end--;          // never cut a pair in two
        return clean[..end].TrimEnd() + "…";
    }

    /// <summary>The name of the hint's item, or null: no item, no <see cref="IHintNames"/>, no caller, a person who may not read it, or an error.</summary>
    internal static async ValueTask<string?> AskAsync(HintData hint, IHintNames? names, Caller? caller, CancellationToken ct)
    {
        if (hint.Item is not { } item || names is null || caller is null) return null;
        try { return Cut(await names.NameOf(item.Kind, item.Id, caller, ct)); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }
}
