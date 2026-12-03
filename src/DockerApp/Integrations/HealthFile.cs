using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerApp;

/// <summary>The health check of one stack (DEPLOY-TOOLS 5): the host and path the guard asks through the proxy, the status that counts, TLS or not, the port.</summary>
public sealed record DeployHealth(string Host, string Path, int Status, bool Tls, int Port);

/// <summary>
/// The health rows, one per stack, from <c>health.json</c> in the data folder (<c>DOCKER_HEALTH</c> names another file), until a settings page exists (DECISIONS 45). Read strictly, 64 KiB at most, every value by its pattern;
/// a file that breaks one rule is refused as a whole and no stack has a row (so no guarded update runs). <c>{"web": {"host": "app.example.com", "path": "/health"}}</c>, with optional status, tls and port.
/// </summary>
public sealed partial class HealthFile(IConfiguration configuration)
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,62}\z")] private static partial Regex StackPattern();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.-]{0,252}\z")] private static partial Regex HostPattern();
    [GeneratedRegex(@"^/[A-Za-z0-9._~/%-]{0,200}\z")] private static partial Regex PathPattern();

    public string Path => configuration["DOCKER_HEALTH"] is { Length: > 0 } p ? p : System.IO.Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data", "health.json");

    public IReadOnlyDictionary<string, DeployHealth> Read()
    {
        try
        {
            var info = new FileInfo(Path);
            return !info.Exists || info.Length > 64 * 1024 ? Empty : Parse(File.ReadAllBytes(Path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Empty; }
    }

    private static readonly IReadOnlyDictionary<string, DeployHealth> Empty = new Dictionary<string, DeployHealth>();

    /// <summary>Strict reading. Public for the tests. Empty for anything that is not exactly what is described above.</summary>
    public static IReadOnlyDictionary<string, DeployHealth> Parse(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return Empty;
            var rows = new Dictionary<string, DeployHealth>();
            foreach (var stack in doc.RootElement.EnumerateObject())
            {
                if (!StackPattern().IsMatch(stack.Name) || stack.Value.ValueKind != JsonValueKind.Object || rows.ContainsKey(stack.Name)) return Empty;
                string? host = null, path = null; var status = 200; var tls = true; var port = 443; var seen = new HashSet<string>();
                foreach (var f in stack.Value.EnumerateObject())
                {
                    if (!seen.Add(f.Name)) return Empty;
                    switch (f.Name)
                    {
                        case "host" when f.Value.ValueKind == JsonValueKind.String && HostPattern().IsMatch(f.Value.GetString()!): host = f.Value.GetString(); break;
                        case "path" when f.Value.ValueKind == JsonValueKind.String && PathPattern().IsMatch(f.Value.GetString()!): path = f.Value.GetString(); break;
                        case "status" when f.Value.TryGetInt32(out var s) && s is >= 100 and <= 599: status = s; break;
                        case "port" when f.Value.TryGetInt32(out var p) && p is >= 1 and <= 65535: port = p; break;
                        case "tls" when f.Value.ValueKind is JsonValueKind.True or JsonValueKind.False: tls = f.Value.GetBoolean(); break;
                        default: return Empty;
                    }
                }
                if (host is null || path is null) return Empty;
                rows[stack.Name] = new DeployHealth(host, path, status, tls, port);
            }
            return rows;
        }
        catch (JsonException) { return Empty; }
    }
}
