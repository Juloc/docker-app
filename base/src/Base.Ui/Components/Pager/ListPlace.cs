using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// Where a list is that knows how many rows it has: the page shown, the rows of a page and the total. A page gets it from the address and the cookie with <see cref="Of"/>, which bounds both (a page of 0 is the first, one past the end the last,
/// a size that is not offered the default), reads its rows with <see cref="Skip"/> and <see cref="Size"/> and gives it to the <see cref="ListSpec{T}.Place"/> or the <see cref="Pager"/>; a <see cref="PageKey"/> in the page's actions shows
/// "Page x of y" and jumps.
/// </summary>
public sealed record ListPlace
{
    /// <summary>The rows of a page a person may choose.</summary>
    public static readonly IReadOnlyList<int> Sizes = [25, 50, 100];

    public const int DefaultSize = 50;

    private ListPlace(string key, int page, int size, long total, string address, string? cookie)
    {
        Key = key; Page = page; Size = size; Total = total; Address = address; Cookie = cookie;
    }

    /// <summary>Names the list (the cookie of its size and the ids of its card): 1 to 30 characters of a-z, 0-9, dash, underscore.</summary>
    public string Key { get; }

    public int Page { get; }

    public int Size { get; }

    public long Total { get; }

    /// <summary>The list's address without <c>page</c> and <c>size</c> (its search, filter and sort stay).</summary>
    internal string Address { get; }

    internal string? Cookie { get; }

    public int Pages => PagesOf(Total, Size);

    /// <summary>The rows before this page: what a query skips.</summary>
    public long Skip => (Page - 1L) * Size;

    /// <summary>The number of the first row shown (1 for the first), 0 for an empty list.</summary>
    public long From => Total == 0 ? 0 : Skip + 1;

    /// <summary>The number of the last row of this page.</summary>
    public long To => Math.Min(Total, Page * (long)Size);

    /// <summary>The page a row is on (0 is the first row).</summary>
    public static int PageOfRow(long row, int size) => (int)Math.Min(int.MaxValue, Math.Max(0, row) / size + 1);

    private static int PagesOf(long total, int size) => (int)Math.Clamp(Math.Max(0, total) / size + (total % size > 0 ? 1 : 0), 1, int.MaxValue);       // no sum that a huge total could overflow

    /// <summary>A size the person may have: what the text says when it is one of <see cref="Sizes"/>, else <see cref="DefaultSize"/>.</summary>
    public static int SizeOf(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && Sizes.Contains(n) ? n : DefaultSize;

    /// <summary>A page of a list of this many rows: whatever the text says, from 1 to the last one.</summary>
    public static int PageOf(string? text, long total, int size) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (int)Math.Clamp(n, 1, PagesOf(total, size))
        : text is { Length: > 0 } && text.All(char.IsAsciiDigit) ? PagesOf(total, size) : 1;

    /// <summary>A place by hand (tests, the catalogue). Page and size are bounded as <see cref="Of"/> bounds them.</summary>
    public static ListPlace At(string key, int page, int size, long total, string address)
    {
        if (!BottomSheet.IsId(key) || key.Length > 30) throw new ArgumentException("The key of a list is 1 to 30 characters of a-z, 0-9, dash, underscore.", nameof(key));
        size = Sizes.Contains(size) ? size : DefaultSize;
        return new ListPlace(key, Math.Clamp(page, 1, PagesOf(total, size)), size, Math.Max(0, total), address, null);
    }

    /// <summary>
    /// The place of this request: <c>page</c> and <c>size</c> of the address, else the size the person last chose for this list (a cookie of this browser, written by the script), bounded. <paramref name="total"/> is the number of rows the list has with its
    /// search and filter.
    /// </summary>
    public static ListPlace Of(PageContext c, string key, long total)
    {
        var cookie = c.CookieName("rows-" + key);
        var size = SizeOf(c.Query("size") ?? (cookie is null ? null : c.Request.Cookies[cookie]));
        var place = At(key, 1, size, total, Without(c.Here, "page", "size"));
        return new ListPlace(key, PageOf(c.Query("page"), total, size), size, place.Total, place.Address, cookie);
    }

    /// <summary>The address of another page of this list.</summary>
    internal string Href(int page) => page <= 1 ? Address : Address + (Address.Contains('?') ? '&' : '?') + "page=" + page.ToString(CultureInfo.InvariantCulture);

    internal static string Without(string address, params string[] names)
    {
        var at = address.IndexOf('?');
        if (at < 0) return address;
        var kept = address[(at + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !names.Contains(Uri.UnescapeDataString(p.Split('=', 2)[0]))).ToArray();
        return kept.Length == 0 ? address[..at] : address[..at] + "?" + string.Join('&', kept);
    }
}
