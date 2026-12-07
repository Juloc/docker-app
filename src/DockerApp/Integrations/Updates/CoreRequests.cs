using System.Text.Json;
using DockerApp.Stacks;

namespace DockerApp.Updates;

/// <summary>
/// The contract with the machine's core program and with JulOS (slice 6, decision 74, docs/UPDATES-CONTRACT.md): the docker app never updates the core (caddy, julos, the docker app itself, the database server). It writes a request, a small file in the
/// folder <c>DOCKER_CORE_REQUESTS</c> (default <c>core-requests</c> in the data folder), and the side that holds the way to the core program reads it (JulOS passes it on as <c>core.update {stack}</c>, DESIGN 7.3). The request names the STACK and nothing the
/// program should run (DESIGN T1): the program reads the catalog itself; <c>from</c> and <c>to</c> are only for people. The same folder holds what comes back: the answer of the core program for a stack and what JulOS says of its use. Every file is read strictly
/// (4 KiB, one object, known keys, every value by its pattern); a file that breaks a rule counts as not there.
/// <list type="bullet">
/// <item><c>update-&lt;stack&gt;.request.json</c> (written here, once: it is not written again while one stands): <c>{"v":1,"command":"core.update","stack":"caddy","from":"2.8.3","to":"2.8.4","asked_at":"2026-12-07T03:00:00Z","by":"window"}</c></item>
/// <item><c>update-&lt;stack&gt;.result.json</c> (written by the other side): <c>{"v":1,"state":"queued|watching|good|put_back|needs_person|refused","at":"2026-12-07T03:05:00Z"}</c>; a result younger than the request is the answer to another one and is ignored.</item>
/// <item><c>julos-activity.json</c> (written by JulOS): <c>{"v":1,"active_sessions":0,"at":"2026-12-07T02:59:30Z"}</c>.</item>
/// </list>
/// </summary>
public sealed class CoreRequests(IConfiguration configuration, TimeProvider time, ILogger<CoreRequests> log)
{
    public const string ActivityFile = "julos-activity.json";
    private const int MaxBytes = 4096;
    public static readonly string[] States = ["queued", "watching", "good", "put_back", "needs_person", "refused"];

    public string Directory => configuration["DOCKER_CORE_REQUESTS"] is { Length: > 0 } d ? d : Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } b ? b : "data", "core-requests");

    private string RequestPath(string stack) => Path.Combine(Directory, "update-" + stack + ".request.json");
    private string ResultPath(string stack) => Path.Combine(Directory, "update-" + stack + ".result.json");

    private static bool Plain(string text, int max) => text.Length is > 0 && text.Length <= max && text.All(ch => ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_' or '+' or ':' or ' ');

    /// <summary>
    /// Asks for the update of a core stack: <c>true</c> when the request was written now, <c>false</c> when one stands already (it is not asked twice) or the folder cannot be written (the caller says which through <see cref="Writable"/>).
    /// </summary>
    public bool Ask(string stack, string from, string to, string by)
    {
        if (!StackNames.IsValid(stack) || !Plain(from, 60) || !Plain(to, 60) || by is not ("window" or "person")) return false;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var path = RequestPath(stack);
            if (File.Exists(path)) return false;
            var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { v = 1, command = "core.update", stack, from, to, asked_at = time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"), by }));
            File.Move(temp, path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A request for the core program could not be written: {Reason}", e.GetType().Name);
            return false;
        }
    }

    /// <summary>Whether the folder can be written (a request can be made at all).</summary>
    public bool Writable()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var probe = Path.Combine(Directory, ".probe-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static JsonDocument? Open(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBytes) return null;
            var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 4 });
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("v", out var v) && v.TryGetInt32(out var n) && n == 1) return doc;
            doc.Dispose();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static DateTimeOffset? At(JsonElement o, string name) =>
        o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(p.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    /// <summary>What is asked of a core stack and what came back; null when no request stands. An answer that is not younger than the request is not read.</summary>
    public CoreAsk? Of(string stack)
    {
        if (!StackNames.IsValid(stack)) return null;
        using var request = Open(RequestPath(stack));
        if (request is null || At(request.RootElement, "asked_at") is not { } asked) return null;
        using var result = Open(ResultPath(stack));
        if (result is not null && At(result.RootElement, "at") is { } answered && answered >= asked
            && result.RootElement.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String && s.GetString() is { } state && States.Contains(state))
            return new CoreAsk(asked, state, answered);
        return new CoreAsk(asked, null, null);
    }

    /// <summary>
    /// The request is done with once the other side has given a final answer (good, put back, needs a person, refused): the file goes, so the next version can be asked for. An answer "queued" or "watching" keeps it.
    /// </summary>
    public void Settle(string stack, CoreAsk? ask)
    {
        if (ask?.State is not ("good" or "put_back" or "needs_person" or "refused")) return;
        try { File.Delete(RequestPath(stack)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("A settled request for the core program could not be removed: {Reason}", e.GetType().Name); }
    }

    /// <summary>What JulOS said of its use last (null: no word, or a word that is not understood). Whether it still counts is <see cref="UpdateRules.JulosInUse"/>'s.</summary>
    public JulosActivity? Activity()
    {
        using var doc = Open(Path.Combine(Directory, ActivityFile));
        if (doc is null || At(doc.RootElement, "at") is not { } at) return null;
        return doc.RootElement.TryGetProperty("active_sessions", out var n) && n.TryGetInt32(out var count) && count >= 0 ? new JulosActivity(count, at) : null;
    }
}
