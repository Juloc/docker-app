using Microsoft.Extensions.Configuration;

namespace Base.Web;

/// <summary>
/// What a hosting platform sets by environment variables (decision 782, CONTRACT-05): the key of its management contract (<c>MAT_API_KEY</c>), the origins that may frame the pages (<c>MAT_FRAME_ANCESTORS</c>, space separated), the door for messages
/// (<c>MATOS_NOTIFY_URL</c> and <c>MATOS_NOTIFY_TOKEN</c>) and an OpenAI-style AI (<c>MATAI_URL</c>, <c>MATAI_KEY</c>, <c>MATAI_MODEL</c>). They are read once at the start, never stored, never shown (the values are secrets or addresses of the platform), and every one of them
/// is optional: with none set an app behaves exactly as it did before. A value that is not usable (an address that is no http or https address, an origin of the wrong shape) is dropped and said once in the log; the key of the platform needs 32 characters at least.
/// </summary>
public sealed record PlatformEnv(string? ApiKey, IReadOnlyList<string> FrameAncestors, Uri? NotifyUrl, string? NotifyToken, Uri? AiUrl, string? AiKey, string? AiModel)
{
    /// <summary>The names of the variables whose value was not usable and was left out (never the value): the start says them in the log.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public const string ApiKeyVar = "MAT_API_KEY", FrameAncestorsVar = "MAT_FRAME_ANCESTORS", NotifyUrlVar = "MATOS_NOTIFY_URL", NotifyTokenVar = "MATOS_NOTIFY_TOKEN",
        AiUrlVar = "MATAI_URL", AiKeyVar = "MATAI_KEY", AiModelVar = "MATAI_MODEL";

    /// <summary>The shortest key that counts (a guessable one would be a door): a shorter <c>MAT_API_KEY</c> is as good as none.</summary>
    public const int MinKeyLength = 32;

    /// <summary>Nothing set: the app as it always was.</summary>
    public static readonly PlatformEnv None = new(null, [], null, null, null, null, null);

    /// <summary>The key of the private endpoints is set. Without it every one of them answers 401.</summary>
    public bool HasApiKey => ApiKey is { Length: > 0 };

    /// <summary>Every message of the hub's outbox is also posted to the platform.</summary>
    public bool NotifyOn => NotifyUrl is not null && NotifyToken is { Length: > 0 };

    /// <summary>The AI can be asked at an address of the platform (used only while no hub or own AI is linked).</summary>
    public bool AiOn => AiUrl is not null && AiKey is { Length: > 0 } && AiModel is { Length: > 0 };

    public static PlatformEnv From(IConfiguration cfg)
    {
        var problems = new List<string>();
        static string? Get(IConfiguration c, string name) => c[name] is { } v && v.Trim() is { Length: > 0 } t ? t : null;
        var frames = new List<string>();
        foreach (var raw in (Get(cfg, FrameAncestorsVar) ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Base.Service.SecurityHeaders.FrameOrigin(raw) is { } origin) { if (!frames.Contains(origin)) frames.Add(origin); }
            else if (!problems.Contains(FrameAncestorsVar)) problems.Add(FrameAncestorsVar);
            if (frames.Count == Base.Service.SecurityHeaders.MaxConnectOrigins) break;
        }
        Uri? Address(string name)
        {
            if (Get(cfg, name) is not { } text) return null;
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && uri.Host.Length > 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0) return uri;
            problems.Add(name);
            return null;
        }
        var apiKey = Get(cfg, ApiKeyVar);
        if (apiKey is { Length: < MinKeyLength }) { problems.Add(ApiKeyVar); apiKey = null; }       // too short: as good as not set, so every private endpoint answers 401 (the name is said in the log, never the value)
        return new PlatformEnv(apiKey, frames, Address(NotifyUrlVar), Get(cfg, NotifyTokenVar), Address(AiUrlVar), Get(cfg, AiKeyVar), Get(cfg, AiModelVar)) { Problems = problems };
    }

    /// <summary>The address as text without a trailing slash, for joining a path.</summary>
    public static string Joined(Uri uri, string path) => uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + path;

    /// <summary>Whether the environment variable named here is set to something (for a setting that the platform fixes, <c>PlatformField.Env</c>).</summary>
    internal static string? Read(IConfiguration cfg, string? name) => name is null ? null : cfg[name] is { } v && v.Trim() is { Length: > 0 } t ? t : null;

}
