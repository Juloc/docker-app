using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// The one action link a hint may carry ("Done. <u>Undo</u>"): a path of this server and the key of the text of the link. A hint after a redirect is shown once by the next page; the link takes the person to a page of the own
/// server (an undo page that asks, or a GET that is safe), never to another server. With <c>Post</c> the action is a button in a small form with the session's token: Undo is one tap, not a page that asks (the page that takes the post checks it as any post).
/// </summary>
public readonly record struct HintAction(string Href, string LabelKey, bool Post = false);

/// <summary>
/// The one thing a hint is about, named without a word of it (decision 571): a kind (lower case letters, digits and <c>_</c>, a letter first, at most 16: <c>item</c>) and the id of the thing. The page that shows the hint asks the app's
/// <see cref="IHintNames"/> for the name, so nothing personal travels in the cookie or the address.
/// </summary>
public readonly record struct HintItem(string Kind, Guid Id);

/// <summary>
/// What the hint cookie says once it is read: the text key, the whole numbers for its places (<c>{changed}</c>, <c>{kept}</c>), the one link and the one item reference, all checked. <see cref="Name"/> is not in the cookie: the page pipeline fills
/// it once from <see cref="IHintNames"/> (null when there is no item, no <see cref="IHintNames"/>, or the person may not read the item).
/// </summary>
public sealed record HintData(string Key, (string Name, int Value)[] Values, HintAction? Action, HintItem? Item = null)
{
    /// <summary>The name of the item for <c>{name}</c> in the text, already cut (<see cref="HintNames.Cut"/>); never read from the cookie.</summary>
    public string? Name { get; init; }

    /// <summary>The hint says that something did not work (<see cref="PageResult.Problem"/>): a warning sign, not the check of a good result.</summary>
    public bool Problem { get; init; }
}

/// <summary>
/// How a hint travels from a redirect to the next page: one short value of the hint cookie, <c>key|name=3,name=5,@kind:guid|/path|link.key</c>, with a <c>!</c> in front when it is a problem (the <c>@kind:guid</c> is the one item the hint is about, decision 571). The cookie is the browser's, so what is read back is checked again, not trusted:
/// the values are <b>whole numbers only</b> (up to 9 digits, a name of lower case letters, digits and <c>_</c>, at most 4), so nothing personal can enter an address or a page through a hint; a value that is not a number
/// drops that value, never makes a word of it. The item reference is a kind (<see cref="IsName"/>) and a canonical lower case guid, never a word of the thing; a wrong one is dropped. The one link is a local path (<see cref="RequestChecks.IsLocalPath"/>) without a <c>|</c>; anything else drops the link and keeps the hint.
/// </summary>
public static class HintCookie
{
    public const int MaxValues = 4;

    // in front of the key: the hint is a problem (decision 1128); no text key starts with it
    private const char ProblemMark = '!';
    private const int MaxLength = 400;

    public static bool IsName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 16 || !char.IsAsciiLetterLower(name[0])) return false;
        foreach (var c in name) if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')) return false;
        return true;
    }

    /// <summary>The cookie's value for a hint (the code of the page that redirects; a wrong name or address is its mistake and throws).</summary>
    public static string Encode(string key, ReadOnlySpan<(string Name, int Value)> values, HintAction? action, HintItem? item = null, bool problem = false)
    {
        if (key.StartsWith(ProblemMark)) throw new ArgumentException("A hint key does not start with '!'.", nameof(key));
        if (key.Contains('|') || key.Contains(',')) throw new ArgumentException("A hint key has no '|' or ','.", nameof(key));
        if (values.Length > MaxValues) throw new ArgumentException($"A hint takes at most {MaxValues} numbers.", nameof(values));
        if (item is { } thing && (!IsName(thing.Kind) || thing.Id == Guid.Empty)) throw new ArgumentException("The item of a hint has a kind of lower case letters, digits and '_' (a letter first, at most 16) and an id.", nameof(item));
        if (problem) key = ProblemMark + key;
        if (values.Length == 0 && action is null && item is null) return key;
        var sb = new System.Text.StringBuilder(key).Append('|');
        for (var i = 0; i < values.Length; i++)
        {
            if (!IsName(values[i].Name)) throw new ArgumentException("A name of a hint value is lower case letters, digits and '_'.", nameof(values));
            if (values[i].Value < 0 || values[i].Value > 999_999_999) throw new ArgumentOutOfRangeException(nameof(values), "A hint number is a whole number from 0 to 999999999.");
            if (i > 0) sb.Append(',');
            sb.Append(values[i].Name).Append('=').Append(values[i].Value.ToString(CultureInfo.InvariantCulture));
        }
        if (item is { } ref1) sb.Append(values.Length > 0 ? "," : "").Append('@').Append(ref1.Kind).Append(':').Append(ref1.Id.ToString("D", CultureInfo.InvariantCulture));
        if (action is { } a)
        {
            if (!RequestChecks.IsLocalPath(a.Href) || a.Href.Contains('|')) throw new ArgumentException("The link of a hint is a path of this server.", nameof(action));
            if (a.LabelKey.Contains('|')) throw new ArgumentException("A text key has no '|'.", nameof(action));
            sb.Append('|').Append(a.Href).Append('|').Append(a.LabelKey);
            if (a.Post) sb.Append("|post");
        }
        return sb.ToString();
    }

    /// <summary>Reads a cookie's value back, checking it all again; null when there is no key. What fails the check is dropped, the hint stays.</summary>
    public static HintData? Decode(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > MaxLength) return null;
        var problem = raw[0] == ProblemMark;
        var parts = (problem ? raw[1..] : raw).Split('|');
        if (parts[0].Length == 0) return null;
        var values = new List<(string, int)>();
        HintItem? item = null;
        if (parts.Length > 1 && parts[1].Length > 0)
        {
            foreach (var pair in parts[1].Split(',', MaxValues + 3))
            {
                if (pair.StartsWith('@')) { item ??= ReadItem(pair); continue; }
                if (values.Count >= MaxValues) continue;
                var eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                var name = pair[..eq]; var digits = pair[(eq + 1)..];
                if (!IsName(name) || digits.Length is 0 or > 9 || !digits.All(char.IsAsciiDigit) || values.Any(v => v.Item1 == name)) continue;
                values.Add((name, int.Parse(digits, CultureInfo.InvariantCulture)));
            }
        }
        HintAction? action = null;
        if ((parts.Length == 4 || (parts.Length == 5 && parts[4] == "post")) && RequestChecks.IsLocalPath(parts[2]) && parts[3].Length > 0) action = new HintAction(parts[2], parts[3], parts.Length == 5 && parts[4] == "post");
        return new HintData(parts[0], [.. values], action, item) { Problem = problem };
    }

    /// <summary>One <c>@kind:guid</c>; null when the kind is not a name or the id is not a canonical (lower case, hyphenated) guid.</summary>
    private static HintItem? ReadItem(string text)
    {
        var colon = text.IndexOf(':');
        if (colon < 2) return null;
        var kind = text[1..colon]; var id = text[(colon + 1)..];
        if (!IsName(kind) || id.Length != 36 || !Guid.TryParseExact(id, "D", out var guid) || guid == Guid.Empty || guid.ToString("D", CultureInfo.InvariantCulture) != id) return null;
        return new HintItem(kind, guid);
    }
}
