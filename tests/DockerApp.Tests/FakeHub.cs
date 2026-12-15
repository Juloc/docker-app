using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DockerApp.Tests;

/// <summary>A stand-in for the hub's door of the docker app's tools (decision 177, <c>/api/store/v1</c>): it records the calls, the bearer and the bodies, and answers a code or a refusal.</summary>
internal sealed class FakeHub : IAsyncDisposable
{
    private readonly WebApplication _app;
    public readonly List<string> Calls = [];
    public readonly List<string> Bodies = [];
    public readonly List<string> Bearers = [];
    /// <summary>The refusal to answer link-code with (status and code); null for a code.</summary>
    public (int Status, string Code)? Refuse;
    public string Code = "jos_inst_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789";
    public string Pending = "";
    public string State = "{\"linked\":false,\"app\":null,\"scopes\":[]}";
    public string Address { get; }

    public FakeHub()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        _app = b.Build();
        _app.Run(async c =>
        {
            var body = await new StreamReader(c.Request.Body).ReadToEndAsync();
            lock (Calls) { Calls.Add(c.Request.Method + " " + c.Request.Path.Value + c.Request.QueryString.Value); Bodies.Add(body); Bearers.Add(c.Request.Headers.Authorization.ToString()); }
            c.Response.ContentType = "application/json";
            if (c.Request.Path.Value == "/api/store/v1/link-code" && Refuse is { } r)
            {
                c.Response.StatusCode = r.Status;
                await c.Response.WriteAsync("{\"error\":{\"code\":\"" + r.Code + "\",\"message\":\"no\"}}");
            }
            else if (c.Request.Path.Value == "/api/store/v1/link-code") await c.Response.WriteAsync("{\"hub\":\"https://hub.example.com\",\"code\":\"" + Code + "\",\"inner\":null,\"pending\":[" + Pending + "]}");
            else if (c.Request.Path.Value == "/api/store/v1/link-state") await c.Response.WriteAsync(State);
            else c.Response.StatusCode = 404;
        });
        _app.Start();
        Address = _app.Urls.First();
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
