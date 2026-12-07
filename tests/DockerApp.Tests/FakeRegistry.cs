using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DockerApp.Registry;

namespace DockerApp.Tests;

/// <summary>A stand-in for a container registry on a local port (Kestrel): the v2 tag list and manifest HEAD behind an anonymous Bearer token, in memory. Records the requests.</summary>
internal sealed class FakeRegistry : IAsyncDisposable
{
    private readonly WebApplication _app;
    public Dictionary<string, string[]> Tags { get; } = new();
    public Dictionary<string, string> Digests { get; } = new();
    public List<string> Requests { get; } = [];
    public int TokenCalls;
    public int Status; // when set, every API call answers it
    public bool PadTags;
    public bool Paged;
    public string Host { get; private set; } = "";

    public FakeRegistry()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.Map("/token", (HttpContext c) => { Interlocked.Increment(ref TokenCalls); return Results.Json(new { token = "t0k3n", expires_in = 120 }); });
        _app.Map("/v2/{**rest}", (HttpContext c, string rest) =>
        {
            Requests.Add(c.Request.Method + " " + c.Request.Path + c.Request.QueryString);
            if (c.Request.Headers.Authorization != "Bearer t0k3n")
            {
                c.Response.Headers.WWWAuthenticate = $"Bearer realm=\"http://{c.Request.Host}/token\",service=\"fake\"";
                return Results.StatusCode(401);
            }
            if (Status != 0) return Results.StatusCode(Status);
            if (rest.EndsWith("/tags/list"))
            {
                var repo = rest[..^"/tags/list".Length];
                if (!Tags.TryGetValue(repo, out var tags)) return Results.NotFound();
                if (PadTags) return Results.Text(new string('x', 600 * 1024), "application/json");
                if (Paged && c.Request.Query["last"] != "b")
                {
                    c.Response.Headers.Link = $"</v2/{repo}/tags/list?n=1&last=b>; rel=\"next\"";
                    return Results.Json(new { name = repo, tags = tags.Take(1) });
                }
                return Results.Json(new { name = repo, tags = Paged ? tags.Skip(1) : tags });
            }
            var at = rest.IndexOf("/manifests/");
            if (at > 0 && Digests.TryGetValue(rest[..at] + ":" + rest[(at + 11)..], out var d)) { c.Response.Headers["Docker-Content-Digest"] = d; return Results.Ok(); }
            return Results.NotFound();
        });
        _app.Start();
        Host = _app.Urls.First()["http://".Length..];
    }

    /// <summary>The routes that send the client here and accept this server's token realm.</summary>
    public RegistryRoutes Routes => new(_ => "http://" + Host, (_, uri) => uri.Host == "127.0.0.1");

    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); }
}
