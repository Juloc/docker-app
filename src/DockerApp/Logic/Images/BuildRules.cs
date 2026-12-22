using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Core;
using DockerApp.Install;
using DockerApp.Updates;

namespace DockerApp.Images;

/// <summary>A recipe that passed the checks, in its stored form.</summary>
public sealed record RecipeValues(string Name, string Tag, string Source, string? Url, string? Branch, string? Folder, string? Dockerfile, string Place);

/// <summary>
/// What <see cref="BuildRules.Read"/> made of a Dockerfile: a fixed code why it may not be built (or null), the images its <c>FROM</c> and <c>COPY --from</c> lines bring, the number of instructions, and for a build the text with our label after every
/// <c>FROM</c> (<see cref="Text"/>) with the numbers of those label instructions (1-based, as the builder counts).
/// </summary>
public sealed record DockerfileRead(string? Error, IReadOnlyList<string> Images, int Steps, string Text, IReadOnlyList<int> LabelSteps);

/// <summary>The rules of a recipe and a Dockerfile (decision 208). Pure.</summary>
public static partial class BuildRules
{
    public const int MaxTextBytes = 64 * 1024, MaxFetchedBytes = 256 * 1024, MaxRecipes = 100, MaxNameLength = 128;
    public const string LabelPrefix = "io.juloc.docker.", BuildLabel = LabelPrefix + "build", RecipeLabel = LabelPrefix + "recipe";

    [GeneratedRegex(@"^[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*\z")] private static partial Regex Component();
    [GeneratedRegex(@"^localhost(?::[0-9]{1,5})?\z")] private static partial Regex LocalHost();
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}\z")] private static partial Regex TagPattern();
    [GeneratedRegex(@"^\s*#\s*escape\s*=\s*(?<c>\S)\s*$", RegexOptions.IgnoreCase)] private static partial Regex EscapeDirective();
    [GeneratedRegex(@"^\s*#\s*[A-Za-z][A-Za-z0-9]*\s*=")] private static partial Regex Directive();
    [GeneratedRegex(@"(?:^|[\s{,])image[ \t]*:[ \t]*[""']?(?<v>[^""'#\s,}]+)", RegexOptions.Multiline)] private static partial Regex ImageLine();

    // ---- the name

    /// <summary>
    /// Why a name may not be built here: <c>name_not_valid</c>, or <c>name_not_local</c> for a name with a registry host that is not this machine's, or with a path and no host (that is a name of Docker Hub). A plain name, or any path under
    /// <c>localhost/</c>, is this machine's own.
    /// </summary>
    public static string? NameRefusal(string name)
    {
        if (name.Length is 0 or > MaxNameLength) return "name_not_valid";
        var parts = name.Split('/');
        var first = 0;
        if (parts.Length > 1)
        {
            if (!LocalHost().IsMatch(parts[0])) return "name_not_local";
            first = 1;
        }
        return parts.Skip(first).All(p => Component().IsMatch(p)) ? null : "name_not_valid";
    }

    public static bool IsTag(string tag) => TagPattern().IsMatch(tag);

    /// <summary>The image reference a text names, in one spelling (<c>docker.io/library/x:latest</c>), or null. A reference pinned by a fingerprint names no tag.</summary>
    public static string? Canonical(string? reference)
    {
        if (ImageRef.Parse(reference) is not { } r || r.Digest is not null) return null;
        return r.Registry + "/" + r.Repository + ":" + (r.Tag ?? "latest");
    }

    /// <summary>Whether a Compose text names this image (<paramref name="name"/> and <paramref name="tag"/>) on an <c>image:</c> line. A value with a variable counts when its fixed start is the same name.</summary>
    public static bool ComposeUses(string compose, string name, string tag)
    {
        var wanted = Canonical(name + ":" + tag);
        foreach (Match m in ImageLine().Matches(compose))
        {
            var v = m.Groups["v"].Value;
            var dollar = v.IndexOf('$');
            if (dollar < 0) { if (Canonical(v) == wanted) return true; continue; }
            var head = v[..dollar];
            if (head.EndsWith(':') && Canonical(head[..^1]) is { } c && c == Canonical(name + ":latest")) return true;
        }
        return false;
    }

    // ---- the recipe

    public static (RecipeValues? Value, Error? Error) Check(RecipeInput input)
    {
        var name = input.Name?.Trim() ?? "";
        var tag = string.IsNullOrWhiteSpace(input.Tag) ? "latest" : input.Tag.Trim();
        var place = string.IsNullOrWhiteSpace(input.Place) ? BuildWords.Machine : input.Place.Trim();
        var v = new Validator();
        switch (NameRefusal(name))
        {
            case "name_not_local": return (null, Error.Invalid("name_not_local", "Only a name of this machine: a plain name, or one under localhost/."));
            case not null: v.Fail("name", Validator.NotValid); break;
        }
        if (!IsTag(tag)) v.Fail("tag", Validator.NotValid);
        if (place is not (BuildWords.Machine or BuildWords.GitHub)) v.Fail("place", Validator.NotValid);
        if (input.Source is not (BuildWords.Text or BuildWords.GitHub)) v.Fail("source", Validator.NotValid);
        string? url = null, branch = null, folder = null, text = null;
        if (input.Source == BuildWords.GitHub)
        {
            url = GitHubRepository(input.Url);
            branch = string.IsNullOrWhiteSpace(input.Branch) ? "main" : input.Branch.Trim();
            folder = (input.Folder ?? "").Trim().Trim('/');
            if (url is null) v.Fail("url", Validator.NotValid);
            if (!SourceRules.IsBranch(branch)) v.Fail("branch", Validator.NotValid);
            if (!SourceRules.IsFolder(folder)) v.Fail("folder", Validator.NotValid);
        }
        else if (input.Source == BuildWords.Text)
        {
            text = input.Dockerfile?.Replace("\r\n", "\n");
            if (string.IsNullOrWhiteSpace(text)) v.Fail("dockerfile", Validator.NotValid);
        }
        if (v.Error is { } invalid) return (null, invalid);
        if (text is not null)
        {
            if (Encoding.UTF8.GetByteCount(text) > MaxTextBytes) return (null, Error.Invalid("dockerfile_too_large", "The Dockerfile is too large."));
            if (Read(text).Error is { } why) return (null, Error.Invalid(why, "The Dockerfile is not accepted."));
        }
        return (new RecipeValues(name, tag, input.Source!, url, branch, folder, text, place), null);
    }

    /// <summary><c>https://github.com/owner/repository</c> in its normal form, or null: public repositories of GitHub only.</summary>
    public static string? GitHubRepository(string? url) =>
        SourceRules.NormalUrl(url) is { } normal && new Uri(normal) is { Host: "github.com" } u && u.AbsolutePath.Trim('/').Split('/') is { Length: 2 } p && p.All(x => x is not ("" or "." or "..")) ? normal : null;

    /// <summary>The content of a recipe as a short fingerprint: a question about a build names it, and a changed recipe no longer matches.</summary>
    public static string Revision(RecipeRow r) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', r.Name, r.Tag, r.Source, r.Url, r.Branch, r.Folder, r.Place, r.Dockerfile))))[..16].ToLowerInvariant();

    // ---- the Dockerfile

    private sealed record Instruction(string Word, string Args, int LastLine);

    /// <summary>
    /// Reads a Dockerfile as the classic builder does (directives, comments, line continuation). Refused: <c>dockerfile_no_from</c>, <c>dockerfile_add_url</c> (ADD of an address or of a variable is fetched by the engine from the machine's own network),
    /// <c>dockerfile_reserved</c> (our label names). <paramref name="label"/> is added as a line after every <c>FROM</c>.
    /// </summary>
    public static DockerfileRead Read(string dockerfile, string? label = null)
    {
        var lines = dockerfile.Replace("\r\n", "\n").TrimStart('﻿').Split('\n');
        var escape = '\\';
        foreach (var line in lines)
        {
            if (!Directive().IsMatch(line)) break;
            if (EscapeDirective().Match(line) is { Success: true } m && m.Groups["c"].Value is "`" or "\\") escape = m.Groups["c"].Value[0];
        }
        var instructions = new List<Instruction>();
        var pending = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#') continue;
            var more = trimmed[^1] == escape;
            pending.Append(more ? lines[i].TrimEnd()[..^1] : lines[i].TrimEnd());
            if (more && i < lines.Length - 1) continue;
            Add(pending.ToString().Trim(), i);
            pending.Clear();
        }
        if (pending.ToString().Trim() is { Length: > 0 } rest) Add(rest, lines.Length - 1);

        void Add(string text, int last)
        {
            if (text.Length == 0) return;
            var space = text.IndexOfAny([' ', '\t']);
            instructions.Add(space < 0 ? new(text.ToUpperInvariant(), "", last) : new(text[..space].ToUpperInvariant(), text[(space + 1)..].Trim(), last));
        }

        DockerfileRead Refused(string code) => new(code, [], 0, "", []);
        if (dockerfile.Contains(LabelPrefix, StringComparison.OrdinalIgnoreCase)) return Refused("dockerfile_reserved");
        if (!instructions.Any(x => x.Word == "FROM")) return Refused("dockerfile_no_from");
        var images = new List<string>();
        var stages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var froms = 0;
        foreach (var instruction in instructions)
        {
            var (word, args) = (instruction.Word, instruction.Args);
            if (word == "ONBUILD")
            {
                var space = args.IndexOfAny([' ', '\t']);
                (word, args) = space < 0 ? (args.ToUpperInvariant(), "") : (args[..space].ToUpperInvariant(), args[(space + 1)..].Trim());
            }
            var words = args.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (word == "FROM")
            {
                froms++;
                var named = words.Where(w => !w.StartsWith("--", StringComparison.Ordinal)).ToList();
                if (named.Count == 0) continue;
                if (!stages.Contains(named[0]) && named[0] != "scratch") images.Add(named[0]);
                if (named.Count >= 3 && named[1].Equals("as", StringComparison.OrdinalIgnoreCase)) stages.Add(named[2]);
            }
            else if (word == "COPY" && words.FirstOrDefault(w => w.StartsWith("--from=", StringComparison.OrdinalIgnoreCase)) is { } from)
            {
                var source = from["--from=".Length..];
                if (!stages.Contains(source) && !(int.TryParse(source, out var n) && n < froms)) images.Add(source);
            }
            else if (word == "ADD" && AddsAddress(args, escape)) return Refused("dockerfile_add_url");
        }

        var output = new StringBuilder();
        var labelSteps = new List<int>();
        var ends = instructions.Select((x, index) => (x, index)).Where(p => p.x.Word == "FROM").ToDictionary(p => p.x.LastLine, p => p.index);
        var added = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            output.Append(lines[i]).Append('\n');
            if (label is null || !ends.TryGetValue(i, out var index)) continue;
            output.Append(label).Append('\n');
            labelSteps.Add(index + 2 + added++);
        }
        return new(null, [.. images.Distinct(StringComparer.Ordinal)], instructions.Count, output.ToString(), labelSteps);
    }

    /// <summary>Whether an ADD names a source that is an address, or a variable that could be one. Quotes and escapes are taken away first, so a split spelling is seen.</summary>
    private static bool AddsAddress(string args, char escape)
    {
        var rest = args;
        while (rest.StartsWith("--", StringComparison.Ordinal))
        {
            var space = rest.IndexOfAny([' ', '\t']);
            rest = space < 0 ? "" : rest[(space + 1)..].TrimStart();
        }
        string[]? words = null;
        if (rest.StartsWith('['))
        {
            try { words = JsonSerializer.Deserialize<string[]>(rest); }
            catch (JsonException) { }
        }
        words ??= rest.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return words.Take(Math.Max(0, words.Length - 1)).Select(w => w.Replace("\"", "").Replace("'", "").Replace(escape.ToString(), ""))
            .Any(w => w.Contains("://", StringComparison.Ordinal) || w.Contains('$') || w.StartsWith("git@", StringComparison.Ordinal));
    }
}
