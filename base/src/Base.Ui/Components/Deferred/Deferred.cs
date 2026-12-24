namespace Base.Ui;

/// <summary>
/// The part of another address, written into the page WITH the page (decision 878: after a page has loaded nothing on it arrives later). The name is kept from the part that arrived after the page, so apps still compile: it now
/// <b>writes at once</b>. A page that owns the component writes it directly instead; <see cref="Deferred"/> is for the same numbers that have an address of their own (a live region refetches it).
/// <para>The page's own pipeline resolves the <see cref="Part"/> of <paramref name="address"/>: the same server, the same person, the part's own permission and the address's own path and query, its data loaded with the page, its component written
/// in this place. No HTTP call, no skeleton, no script. A part the person may not see writes nothing; a part that fails, or takes longer than it may (ten times its <c>[Budget(Ms)]</c>, else 2 s), writes one error line in its place and the page stands.
/// What the part asks the database counts to the page's calls and trips.</para>
/// </summary>
/// <param name="address">The path (and query) of a <see cref="Part"/> of this server.</param>
/// <param name="height">Not used any more (a skeleton was this high). Still a multiple of 40 from 40 to 3200, as it was.</param>
/// <param name="phoneHeight">Not used any more, as <paramref name="height"/>.</param>
public sealed class Deferred(string address, int height, int? phoneHeight = null) : IComponent
{
    public const int Step = 40, Min = 40, Max = 3200;

    /// <summary>Whether a height is one the parts before 2.0.1-dev.78 took: a multiple of 40 from 40 to 3200.</summary>
    public static bool IsHeight(int px) => px is >= Min and <= Max && px % Step == 0;

    /// <summary>Files of the look that the part needs and that the page has not used itself.</summary>
    public IReadOnlyList<string> Uses { get; init; } = [];

    public void Write(ref Html h)
    {
        if (!IsHeight(height) || (phoneHeight is { } p && !IsHeight(p))) throw new ArgumentOutOfRangeException(nameof(height), "A height is a multiple of 40 px from 40 to 3200.");
        if (!Html.IsSafeUrl(address) || address.Length == 0 || address[0] != '/') throw new ArgumentException("A part is an address of this server, starting with a slash.", nameof(address));
        foreach (var file in Uses) h.Use(file);
        h.Part(address);
    }
}
