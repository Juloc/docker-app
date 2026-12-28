using System.Text.RegularExpressions;

namespace DockerApp.Tests;

/// <summary>A list row carries no key of its own: the words of the row say which entries of the page's one menu it has (base's <c>TableMenu.Flags</c>, <c>data-f</c>).</summary>
internal static class RowWords
{
    public static string[] Of(string html, string name)
    {
        var at = html.IndexOf(">" + name + "<", StringComparison.Ordinal);
        var row = html[html.LastIndexOf("<tr", at, StringComparison.Ordinal)..at];
        return Regex.Match(row, "data-f=\"([^\"]*)\"").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
