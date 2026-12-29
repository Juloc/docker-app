using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Base.Web;

/// <summary>
/// The name of the running build on every answer behind base (decision 1146), as <c>Server-Timing: build;desc="..."</c>: a header the browser lets a script read for the page and for what the page asks, so an open page sees a new version
/// without asking for it. It changes with the app's version, its commit and every file of the client. An answer that may be kept for good (a hashed file) carries none: its header would be that of the build that first served it.
/// </summary>
internal static class BuildMark
{
    public static string Of(AppInfo info, string assets) =>
        "build;desc=\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(info.Version + "\n" + info.Commit + "\n" + info.BaseVersion + "\n" + assets)))[..12] + "\"";

    public static void Write(HttpContext ctx, string mark) => ctx.Response.OnStarting(static state =>
    {
        var (response, value) = ((HttpResponse, string))state;
        if (!response.Headers.CacheControl.ToString().Contains("immutable", StringComparison.Ordinal)) // one header line: a page writes its own times first
        {
            var said = response.Headers["Server-Timing"].ToString();
            response.Headers["Server-Timing"] = said.Length == 0 ? value : said + ", " + value;
        }
        return Task.CompletedTask;
    }, (ctx.Response, mark));
}
