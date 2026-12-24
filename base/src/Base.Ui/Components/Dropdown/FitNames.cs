using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The chosen names of a filter in a field of fixed width: as many as fit with commas, the rest as "+3". Counted in characters and never measured, so the server and <c>FitNames.js</c> write the same words and nothing changes after load.
/// The two halves stay apart so that the stylesheet can never cut the "+3". The cases are in <c>tests/Base.Tests/js/fit-names.json</c>, run by both.
/// </summary>
internal static class FitNames
{
    public static (string Head, string Tail) Fit(IReadOnlyList<string> names, int fit)
    {
        for (var k = names.Count; k > 0; k--)
        {
            var head = string.Join(", ", names.Take(k));
            var tail = Rest(names.Count - k);
            if (head.Length + tail.Length <= fit) return (head, tail);
        }
        if (names.Count == 0) return ("", "");
        // not even the first name fits: it is cut, and keeps at least one character
        var rest = Rest(names.Count - 1);
        var cut = Math.Min(names[0].Length, Math.Max(1, fit - rest.Length - 1));
        if (cut > 1 && char.IsHighSurrogate(names[0][cut - 1])) cut--;
        return (names[0][..cut].TrimEnd(' ') + "\u2026", rest);
    }

    private static string Rest(int n) => n > 0 ? ", +" + n.ToString(CultureInfo.InvariantCulture) : "";
}
