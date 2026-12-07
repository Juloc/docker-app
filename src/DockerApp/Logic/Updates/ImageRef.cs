using System.Text.RegularExpressions;

namespace DockerApp.Updates;

/// <summary>
/// An image reference of a Compose file taken apart, pure (slice 6, decision 74): the name as it was written (registry and repository), the tag and the fingerprint. What is written stays as it was, so a changed reference differs from the old one
/// in its tag or fingerprint only. The registry's address for the API (Docker Hub is <c>registry-1.docker.io</c>, a name with no slash is <c>library/name</c>) is worked out from the name. A reference with a variable, a space or a pattern that is no image name
/// is not parsed at all (null): it is not looked at.
/// </summary>
public sealed partial record ImageRef(string Name, string Registry, string Repository, string? Tag, string? Digest)
{
    [GeneratedRegex(@"^[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)*\z")] private static partial Regex RepositoryPattern();
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9.-]{0,251}[A-Za-z0-9])?(?::[0-9]{1,5})?\z")] private static partial Regex HostPattern();
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}\z")] private static partial Regex TagPattern();
    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")] private static partial Regex DigestPattern();

    public const string DockerHub = "docker.io", HubApi = "registry-1.docker.io";

    public static bool IsDigest(string? text) => text is not null && DigestPattern().IsMatch(text);

    public static ImageRef? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 300 || text.Any(ch => ch <= ' ' || ch == '$' || ch > '~')) return null;
        string? digest = null;
        var at = text.IndexOf('@');
        var rest = text;
        if (at >= 0)
        {
            digest = text[(at + 1)..];
            rest = text[..at];
            if (!IsDigest(digest)) return null;
        }
        string? tag = null;
        var colon = rest.LastIndexOf(':');
        if (colon > rest.LastIndexOf('/'))
        {
            tag = rest[(colon + 1)..];
            rest = rest[..colon];
            if (!TagPattern().IsMatch(tag)) return null;
        }
        var slash = rest.IndexOf('/');
        string registry, repository;
        if (slash > 0 && (rest[..slash].Contains('.') || rest[..slash].Contains(':') || rest[..slash] == "localhost"))
        {
            registry = rest[..slash];
            repository = rest[(slash + 1)..];
            if (!HostPattern().IsMatch(registry)) return null;
        }
        else
        {
            registry = DockerHub;
            repository = rest;
        }
        if (registry is "docker.io" or "index.docker.io" or "registry-1.docker.io") { registry = DockerHub; if (!repository.Contains('/')) repository = "library/" + repository; }
        if (repository.Length is 0 or > 255 || !RepositoryPattern().IsMatch(repository)) return null;
        return new ImageRef(rest, registry, repository, tag, digest);
    }

    /// <summary>The host that answers the API: Docker Hub's real address for the Hub, else the registry as written.</summary>
    public string ApiHost => Registry == DockerHub ? HubApi : Registry;

    /// <summary>The reference as it is written: the name, then <c>:tag</c> and <c>@fingerprint</c> when there are.</summary>
    public override string ToString() => Name + (Tag is null ? "" : ":" + Tag) + (Digest is null ? "" : "@" + Digest);

    /// <summary>The same name with another tag; the fingerprint of the old one goes (it named another tag's content). <paramref name="digest"/> pins the new one.</summary>
    public string With(string tag, string? digest) => Name + ":" + tag + (digest is null ? "" : "@" + digest);

    /// <summary>The same name pinned by a fingerprint alone (the tag stands no longer: it would say something the fingerprint does not).</summary>
    public string Pinned(string digest) => Name + "@" + digest;

    /// <summary>The page of the release notes when it can be told from the name: an image of GitHub's registry is a repository of GitHub (<c>ghcr.io/owner/name</c>); anything else has none that is known.</summary>
    public string? ReleasePage()
    {
        if (Registry != "ghcr.io") return null;
        var parts = Repository.Split('/');
        return parts.Length >= 2 ? "https://github.com/" + parts[0] + "/" + parts[1] + "/releases" : null;
    }
}
