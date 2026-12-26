using System.Diagnostics;
using System.Text.RegularExpressions;
using Base.Core;

namespace Base.Paperless;

/// <summary>A person's pattern (a regular expression, ignoring case) against the names of the document types. It is bounded in length and in time, so no pattern can hold the server.</summary>
internal static class PaperlessPatterns
{
    public const int MaxLength = 300;

    private static readonly TimeSpan PerName = TimeSpan.FromMilliseconds(100), InAll = TimeSpan.FromSeconds(1);

    private static Regex Make(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, PerName);

    public static bool Valid(string pattern)
    {
        if (pattern.Length > MaxLength) return false;
        try { _ = Make(pattern); return true; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>The ids of the names that match; an empty pattern matches none. A pattern that takes too long is <see cref="PaperlessCodes.PatternSlow"/>.</summary>
    public static Result<IReadOnlyList<long>> Match(string pattern, IReadOnlyList<PaperlessName> names)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return Array.Empty<long>();
        if (!Valid(pattern)) return Error.Invalid(PaperlessCodes.PatternSlow, "The pattern is not usable.");
        var regex = Make(pattern);
        var watch = Stopwatch.StartNew();
        var found = new List<long>();
        try
        {
            foreach (var name in names)
            {
                if (watch.Elapsed > InAll) return Slow();
                if (regex.IsMatch(name.Name)) found.Add(name.Id);
            }
        }
        catch (RegexMatchTimeoutException) { return Slow(); }
        found.Sort();
        return found;

        static Error Slow() => Error.Invalid(PaperlessCodes.PatternSlow, "The pattern takes too long.");
    }
}
