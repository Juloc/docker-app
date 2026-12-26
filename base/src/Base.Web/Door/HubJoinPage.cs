using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The one question of a sign-in through the hub with an id this app does not know yet (<see cref="HubJoins"/>): "Connect your hub account with your account X?", or "Do you already have an account here?" (an app with <c>HubAsksFirst</c>). The pending row
/// is found by the cookie of this browser only; no address names an account. In a frame of the hub's desk "I have an account" opens a window of the app, where the older session is (<see cref="HubFrame"/>, decision 759): the window gets a single-use
/// code with the post, and the frame gets its session by the same hand-over as after a sign-in there.
/// </summary>
// Budget: the read of the pending row and, on a press, the join with its transaction are Execute logic on their own connections (PERF-02).
[Budget(Calls = 4, Trips = 6)]
[Page(Address, PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class HubJoinPage(ReadHubJoin read, PressHubJoin press, ReadHubOffer hubOffer, SignOut signOut, HubJoinCookies cookies, HubProof proofs, DoorBrand brand) : Page
{
    public const string Address = "/sign-in/join";

    private HubLook _look = new(HubStep.Gone);
    private string _hub = "";
    private string? _next;
    private string? _code;
    private bool _framed;
    private Error? _failed;

    public override async ValueTask Load(PageContext c)
    {
        var request = c.Request;
        var found = await c.Run(read, await AskAsync(c));
        if (!found.Ok) { c.Fail(found.Error!); return; }
        _look = found.Value;
        // anything but a question is the continue door's to do (it never comes back here without one)
        if (_look.Step is not (HubStep.Question or HubStep.Choice)) { c.Redirect(HubPaths.Continue); return; }
        _next = HubSignIn.SafePath(_look.Pending!.Back);
        if (cookies.InWindow(request) || HubDoors.IsFrameWindow(_next)) SecurityHeaders.KeepOpener(request.HttpContext);
        if (await c.Run(hubOffer, default) is { Ok: true } offer) _hub = offer.Value;
        _framed = request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe";
        if (_look.Step == HubStep.Choice && _framed && await c.Run(press, new HubJoinPress(HubJoinStep.Code, cookies.Read(request), null, null)) is { Ok: true } made) _code = made.Value.Code;
    }

    private async ValueTask<HubJoinAsk> AskAsync(PageContext c) => new(cookies.Read(c.Request), c.Caller?.UserId, await proofs.HostAsync(c.Request.HttpContext));

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var ctx = c.Request.HttpContext;
        var ask = await AskAsync(c);
        // what the person pressed; the values only compare or name a path of this server
        HubJoinStep? step = form.Get("step") switch { "join" => HubJoinStep.Join, "new" => HubJoinStep.New, "have" or "other" => HubJoinStep.Declare, "window" => HubJoinStep.Window, _ => null };
        if (step is null) return PageResult.Redirect(HubPaths.Continue);
        // the row's way on, before the press takes the row
        var look = await c.Run(read, ask);
        var back = HubSignIn.SafePath(look is { Ok: true } ? look.Value.Pending?.Back : null) ?? "/";
        var next = HubSignIn.SafePath(form.Get("next"));
        var shown = Guid.TryParse(form.Get("as"), out var account) ? account : Guid.Empty;
        var result = await c.Run(press, new HubJoinPress(step.Value, ask.Token, ask.Session, ask.Host, shown, c.Caller?.SessionId, form.Get("code"), next is not null && HubDoors.IsFrameWindow(next) ? next : null));
        if (!result.Ok)
        {
            _failed = result.Error;
            cookies.Clear(ctx);
            return PageResult.Render(result.Error!.Status);
        }
        if (result.Value.Signed is { } signed)
        {
            cookies.Clear(ctx);
            if (HubDoors.IsFrameWindow(back)) { HubDoors.MarkFrameFlow(ctx); SecurityHeaders.KeepOpener(ctx); }
            return PageResult.SignedIn(back, signed.Token);
        }
        // only when the window really took the row: a row that is gone leaves no mark behind
        if (result.Value.Window)
        {
            cookies.MarkWindow(ctx);
            SecurityHeaders.KeepOpener(ctx);
        }
        // "another account": the app's own sign-in asks for it (the pending row stays in its cookie), after this one is signed out. Straight there, not by the continue door: a session of the host would name the same account again
        if (form.Get("step") == "other")
        {
            var signIn = "/sign-in?next=" + Uri.EscapeDataString(HubPaths.Continue) + "&local=1";
            if (c.Caller is null) return PageResult.Redirect(signIn);
            await c.Run(signOut, default);
            return PageResult.SignedOut(signIn);
        }
        return PageResult.Redirect(HubPaths.Continue);
    }

    public override void Define(PageBody page)
    {
        page.Door().Title("hub.join_title");
        if (_failed is not null)
        {
            page.Add(new AuthCard(brand.Mark, "hub.join_title", null, _failed, 0, 0, new LinkButton("/", "auth.window_go", ButtonKind.Primary) { Wide = true }));
            return;
        }
        if (_look.Step == HubStep.Question)
        {
            page.Add(HubAskCards.Question(brand.Mark, _hub, _look.Pending!.Name, _look.AccountName!, _look.AccountId!.Value, Address));
            return;
        }
        IComponent have = HubAskCards.Have(Address);
        if (_framed && _code is not null)
            have = new HubFrame(new Form(Address, new HiddenField("step", "window"), new HiddenField("code", _code), new HiddenField("next", _next ?? "/"), new Button("hub.have_yes", ButtonKind.Primary) { Wide = true }) { Layout = "auth-form" }, _next);
        page.Add(HubAskCards.Choice(brand.Mark, have, Address));
    }
}
