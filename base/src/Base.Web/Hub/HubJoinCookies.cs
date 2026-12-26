using Base.Accounts;
using Base.Service;

namespace Base.Web;

/// <summary>
/// The two cookies of a sign-in through the hub that waits for a press: <c>hubjoin</c> holds the random value of the pending row (HttpOnly, <c>SameSite=Strict</c>, ten minutes), and <c>hubjoinwin</c> only says that the row is finished in the window a
/// frame opened, so the pages of the sign-in there keep their opener (decision 759).
/// </summary>
internal sealed class HubJoinCookies(AppId app)
{
    private string Pending(bool https) => Cookies.Name(app, "hubjoin", https);

    private string Window(bool https) => Cookies.Name(app, "hubjoinwin", https);

    public string? Read(HttpRequest request) => request.Cookies.TryGetValue(Pending(request.IsHttps), out var v) && v.Length is > 0 and <= 100 ? v : null;

    public bool InWindow(HttpRequest request) => request.Cookies.ContainsKey(Window(request.IsHttps));

    public void Write(HttpContext ctx, string token) => ctx.Response.Cookies.Append(Pending(ctx.Request.IsHttps), token, Cookies.Options(ctx.Request, HubJoinStore.Lifetime));

    public void MarkWindow(HttpContext ctx) => ctx.Response.Cookies.Append(Window(ctx.Request.IsHttps), "1", Cookies.Options(ctx.Request, HubJoinStore.Lifetime));

    public void Clear(HttpContext ctx)
    {
        ctx.Response.Cookies.Append(Pending(ctx.Request.IsHttps), "", Cookies.Options(ctx.Request, TimeSpan.Zero));
        if (InWindow(ctx.Request)) ctx.Response.Cookies.Append(Window(ctx.Request.IsHttps), "", Cookies.Options(ctx.Request, TimeSpan.Zero));
    }
}
