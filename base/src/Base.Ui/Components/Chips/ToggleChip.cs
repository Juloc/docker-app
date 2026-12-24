using Microsoft.Extensions.Primitives;

namespace Base.Ui;

/// <summary>
/// One chip that is a choice on or off ("show the family"): a link in the look of a <see cref="Chip"/> that leads to the page's own address with this one choice switched and every other value of the address kept, so several of them and a search
/// value stand side by side and each press flips only its own name. The choice lives in the address (name=1 is on, no name is off), so it shows the same after a reload and works without script and without a form. The state is
/// drawn with the class <c>on</c> and said in words to a screen reader (a visually hidden "on" or "off"), not with <c>aria-pressed</c>, which a link does not take. Make it with <see cref="For"/> from the page's request.
/// </summary>
public sealed class ToggleChip(string href, string labelKey, bool on) : IComponent
{
    public string? IconName { get; init; }

    /// <summary>The chip for the choice <paramref name="name"/> of the page being answered: on when the address has <c>name=1</c>; its link is the same path with that name added (<c>name=1</c>) or taken out and every other value kept.</summary>
    public static ToggleChip For(PageContext page, string name, string labelKey)
    {
        var (href, on) = Flip(page.Request.Path.ToUriComponent(), page.Request.Query, name);
        return new ToggleChip(href, labelKey, on);
    }

    /// <summary>The address with <paramref name="name"/> switched, and whether it was on. Other names keep their order and every value of a repeated name.</summary>
    internal static (string Href, bool On) Flip(string path, IEnumerable<KeyValuePair<string, StringValues>> query, string name)
    {
        if (path.StartsWith("//", StringComparison.Ordinal)) path = "/" + path.TrimStart('/');
        var on = false;
        var pairs = new List<string>();
        foreach (var (key, values) in query)
        {
            if (key == name) { on |= values.Contains("1"); continue; }
            foreach (var value in values) pairs.Add(Uri.EscapeDataString(key) + "=" + Uri.EscapeDataString(value ?? ""));
        }
        if (!on) pairs.Add(Uri.EscapeDataString(name) + "=1");
        return (pairs.Count == 0 ? path : path + "?" + string.Join('&', pairs), on);
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("chip"u8); if (on) h.Class("on"u8); h.Set(Attr.Href, href);
        if (IconName is not null) Icon.WriteSmall(ref h, IconName);
        h.T(labelKey);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T(on ? "toggle.on" : "toggle.off"); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}
