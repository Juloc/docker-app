using System.Net.Http;

namespace DockerApp.Tests;

/// <summary>The id of the job an action started: it leads to <c>/actions/&lt;id&gt;</c> while the job runs, and when the person stays on the page (decision 165) it is the link of the one-time note in the hint cookie.</summary>
internal static class Jobs
{
    public static string IdOf(HttpResponseMessage response)
    {
        if (response.Headers.Location?.OriginalString is { } to && to.StartsWith("/actions/", StringComparison.Ordinal)) return to["/actions/".Length..];
        foreach (var cookie in response.Headers.TryGetValues("Set-Cookie", out var all) ? all : [])
        {
            var text = Uri.UnescapeDataString(cookie);
            var at = text.IndexOf("/actions/", StringComparison.Ordinal);
            if (at < 0) continue;
            var rest = text[(at + "/actions/".Length)..];
            var end = rest.IndexOfAny(['|', ';', ' ']);
            return end < 0 ? rest : rest[..end];
        }
        throw new InvalidOperationException("The answer names no job: " + response.StatusCode + " " + response.Headers.Location);
    }
}
