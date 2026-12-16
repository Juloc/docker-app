using Base.Accounts;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// Where the hub's flow ends when an installed app opened it in a window of its own (decision 749, <see cref="HubWindow"/>): with script the page tells the app's window that the sign-in is done and closes;
/// without script, or when the browser keeps the window open, it says so and links on. It changes nothing: the session was made by the hub's way back before it came here.
/// The next stop is a path of this server only.
/// With <c>frame=1</c> and the cookie of the flow (decision 759; the server's word that the flow began for a frame, <see cref="Cookies.FrameFlowName"/>) the window was opened by an app in a cross-site frame of a desk: with a session the page makes a one-time hand-over code (60 seconds, single use, bound to the person of the session) and posts it to the window that opened this one, to
/// its own origin only; the documents of that window's way (the begin door, the way back, this page) send <c>Cross-Origin-Opener-Policy: unsafe-none</c> so the opener survives, and every other page keeps <c>same-origin</c>. Without an opener the page says to go back to the
/// app's window and tap again; there is no other way to deliver the code (never in an address a frame could read: an attacker could hand a victim his own pairing).
/// </summary>
[Page(HubWindow.DonePath, PageAttribute.Public)]
internal sealed class HubWindowPage(DoorBrand brand, MakeFrameHandover handover) : Page
{
    private string _next = "/";
    private bool _frame;
    private string? _code;

    public override async ValueTask Load(PageContext c)
    {
        _next = RequestChecks.LocalOrNull(c.Query("next")) ?? "/";
        // the server says it is a frame flow, not the address: the way back of a flow that began for a frame left a short cookie, which this page spends. Without it the page acts as if there were no frame=1
        var ctx = c.Request.HttpContext;
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        if (c.Query("frame") != "1" || !c.Request.Cookies.ContainsKey(Cookies.FrameFlowName(app, c.Request.IsHttps))) return;
        ctx.Response.Cookies.Delete(Cookies.FrameFlowName(app, c.Request.IsHttps), Cookies.FrameFlowOptions(c.Request));
        _frame = true;
        SecurityHeaders.KeepOpener(ctx);
        if (c.Caller is not null && await c.Run(handover, default) is { Ok: true } made) _code = made.Value;
    }

    public override void Define(PageBody page) =>
        page.Door().Title("auth.window_title").Add(new AuthCard(brand.Mark, "auth.window_title", new T("auth.window_line"), null, 0, 0,
            new HubWindowDone(_next, _frame, _code), new LinkButton(_next, "auth.window_go", ButtonKind.Primary) { Wide = true }));
}
