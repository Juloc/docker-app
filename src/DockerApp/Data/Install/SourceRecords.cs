using System.Text.RegularExpressions;

namespace DockerApp.Install;

/// <summary>A source of apps as the pages and tools show it. Never the token: <see cref="Authed"/> only says that one is kept.</summary>
public sealed record SourceRow(Guid Id, string Name, string Url, string Branch, string Folder, bool Authed, string State, DateTimeOffset? LastFetchAt, string? LastError, DateTimeOffset AddedAt, string AddedBy, int Entries, int Listed);

/// <summary>A file of a source as it was read. <see cref="State"/> is <c>ok</c>, <c>needs_grant</c> (it is listed; its Compose file needs exceptions that only the owner grants) or <c>error</c> (not listed, <see cref="Error"/> says why).</summary>
public sealed record SourceEntryRow(Guid SourceId, string Source, string Path, string? AppId, string? Name, string? Tagline, string? Description, string? Category, string? IconUrl, string? Homepage, string State, string? Error);

/// <summary>An entry that is listed: valid, and the first of its id.</summary>
public sealed record ForeignEntry(string AppId, string Label, string Source, string? Tagline, string? Description, bool NeedsGrant, bool? DockerAccess = null,
    string? Category = null, string? Homepage = null, string? StartPath = null, bool HasIcon = false, IReadOnlyList<ForeignShot>? Shots = null, string? SourceUrl = null);

/// <summary>A screenshot an entry has stored: its number for the door (from 0) and its caption.</summary>
public sealed record ForeignShot(int Index, string? Caption);

/// <summary>What a person or a tool gives to add a source. The token is optional and is never in an answer.</summary>
public sealed record SourceInput(string Name, string Url, string? Branch, string? Folder, string? Token);

public sealed record SourceKey(Guid Id);

public sealed record SourceList(IReadOnlyList<SourceRow> Sources, IReadOnlyList<SourceEntryRow> Entries);

/// <summary>The rules of a source's address, branch and folder; pure.</summary>
public static partial class SourceRules
{
    public const int MaxSources = 20, MaxFileBytes = 2 * 1024 * 1024, MaxFiles = 200, MaxTotalBytes = 20 * 1024 * 1024;
    public static readonly TimeSpan FetchLimit = TimeSpan.FromSeconds(90);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\z")] private static partial Regex BranchPattern();
    [GeneratedRegex(@"^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*\z")] private static partial Regex FolderPattern();

    /// <summary>An https address without credentials, a host with a dot, no query and no fragment; the normal form (no end slash, no .git).</summary>
    public static string? NormalUrl(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t) || t.Length > 300 || t.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || !t.StartsWith("https://", StringComparison.Ordinal) || t.Contains("..", StringComparison.Ordinal)) return null;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0 || !u.IsDefaultPort) return null;
        if (!u.DnsSafeHost.Contains('.') || u.HostNameType == UriHostNameType.IPv6) return null;
        var path = u.AbsolutePath.TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.Ordinal)) path = path[..^4];
        if (path.Contains("..", StringComparison.Ordinal) || path.Contains("//", StringComparison.Ordinal)) return null;
        return "https://" + u.DnsSafeHost.ToLowerInvariant() + path;
    }

    public static bool IsBranch(string? b) => b is not null && BranchPattern().IsMatch(b) && !b.Contains("..", StringComparison.Ordinal) && !b.EndsWith('/') && !b.Contains("//", StringComparison.Ordinal);

    /// <summary>A folder inside the repository: empty for the root, else plain names with slashes (no leading or end slash, no <c>..</c>).</summary>
    public static bool IsFolder(string? f) => f is "" || (f is not null && f.Length <= 200 && FolderPattern().IsMatch(f) && !f.Split('/').Any(p => p is "." or ".."));

    /// <summary>The address the archive of a branch is fetched from. A text that ends in <c>.zip</c> is the archive itself; the forges' own archive addresses are used otherwise (GitLab's, the one with <c>/-/archive</c>, for a host named gitlab; github.com's and Gitea's and Forgejo's for the rest).</summary>
    public static string ArchiveUrl(string url, string branch)
    {
        if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return url;
        var u = new Uri(url);
        var b = string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
        if (u.Host.Contains("gitlab", StringComparison.Ordinal)) return url + "/-/archive/" + b + "/" + Uri.EscapeDataString(u.AbsolutePath.TrimEnd('/').Split('/')[^1]) + ".zip";
        if (u.Host == "github.com") return url + "/archive/refs/heads/" + b + ".zip";
        return url + "/archive/" + b + ".zip";
    }
}

/// <summary>Removes a source. <see cref="Confirm"/> is the short yes that is asked only when installed apps came from it.</summary>
public sealed record SourceRemoval(Guid Id, bool? Confirm = null);
