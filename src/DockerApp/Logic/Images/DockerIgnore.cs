using System.Text;
using System.Text.RegularExpressions;

namespace DockerApp.Images;

/// <summary>
/// The rules of a <c>.dockerignore</c> file as Docker reads it (decision 208): one pattern a line, <c>#</c> a comment, <c>!</c> takes a file back in, <c>*</c> and <c>?</c> stay inside one folder, <c>**</c> crosses folders, and a pattern that names a folder
/// takes everything in it. The last pattern that fits a path decides. Pure.
/// </summary>
public sealed class DockerIgnore
{
    public const int MaxBytes = 64 * 1024, MaxPatterns = 500;

    private readonly List<(Regex Pattern, bool Keep)> _rules = [];

    public static DockerIgnore None { get; } = new("");

    public DockerIgnore(string text)
    {
        foreach (var line in text.TrimStart('﻿').Split('\n'))
        {
            if (line.StartsWith('#')) continue;
            var pattern = line.Trim();
            var keep = pattern.StartsWith('!');
            if (keep) pattern = pattern[1..].Trim();
            var parts = new List<string>();
            foreach (var part in pattern.Split('/'))
            {
                if (part is "" or ".") continue;
                if (part == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                else if (part != "..") parts.Add(part);
            }
            if (parts.Count == 0 || _rules.Count >= MaxPatterns) continue;
            if (Compile(string.Join('/', parts)) is { } regex) _rules.Add((regex, keep));
        }
    }

    private static Regex? Compile(string pattern)
    {
        var r = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                i++;
                if (i + 1 < pattern.Length && pattern[i + 1] == '/') { i++; r.Append("(?:.*/)?"); }
                else r.Append(".*");
            }
            else if (c == '*') r.Append("[^/]*");
            else if (c == '?') r.Append("[^/]");
            else if (c == '\\' && i + 1 < pattern.Length) r.Append(Regex.Escape(pattern[++i].ToString()));
            else if (c is '[' or ']') r.Append(c);
            else r.Append(Regex.Escape(c.ToString()));
        }
        try { return new Regex(r.Append(@"\z").ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Whether the path (relative, with <c>/</c>) is left out of the context.</summary>
    public bool Excludes(string path)
    {
        var excluded = false;
        foreach (var (pattern, keep) in _rules)
        {
            if (keep != excluded) continue;
            if (Fits(pattern, path)) excluded = !keep;
        }
        return excluded;
    }

    // a path fits when it, or a folder it is in, fits
    private static bool Fits(Regex pattern, string path)
    {
        if (pattern.IsMatch(path)) return true;
        for (var at = path.IndexOf('/'); at >= 0; at = path.IndexOf('/', at + 1))
            if (pattern.IsMatch(path[..at])) return true;
        return false;
    }
}
