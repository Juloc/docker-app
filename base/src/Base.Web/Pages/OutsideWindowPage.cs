using Base.Core;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// Where a connect that ran in a window of its own ends (decision 1054, <see cref="OutsideWindow"/>): the page says the result word to the waiting page and closes; while nothing closes it, "Continue" leads to the app's landing page. It changes nothing
/// and takes only the name of a provider of this app (or the connect page's own, decision 1145) and a fixed word. With <c>go=1</c> it is the waiting page's way on: a redirect to the landing page of that word.
/// </summary>
[Page(OutsideWindow.DonePath, PageAttribute.Public)]
internal sealed class OutsideWindowPage(OutsideRegistry registry, DoorBrand brand, BaseAppOptions options) : Page
{
    private static readonly string[] Words = ["ready", "denied", "failed", "noclient", "allowed"];

    private string? _name;
    private string _landing = "/";
    private string _result = "failed";

    public override ValueTask Load(PageContext c)
    {
        var word = c.QueryOnce("result");
        var outside = c.QueryOnce("outside");
        if (word is null || !Words.Contains(word)) { c.Fail(Error.NotFound()); return default; }
        if (outside == OutsideAllow.Connect && word is "ready" or "denied")
            (_name, _landing) = (outside, ConnectAskPage.Address + "?r=" + (word == "ready" ? ConnectOutcome.Ok : ConnectOutcome.Denied));
        else if (AiLink.Find(registry, outside, options.BaseApp.HasFlag(BasePageSet.Ai)) is { } p) (_name, _landing) = (p.Name, p.LandingFor(word));
        else { c.Fail(Error.NotFound()); return default; }
        _result = word;
        if (c.QueryOnce("go") == "1") c.Redirect(_landing);
        return default;
    }

    public override void Define(PageBody page)
    {
        if (_name is null) return;
        page.Door().Title("outside.window_title").Add(new AuthCard(brand.Mark, "outside.window_title", new T("outside.window_line"), null, 0, 0,
            new OutsideWindowDone(_name, _result), new LinkButton(_landing, "outside.window_go", ButtonKind.Primary) { Wide = true }));
    }
}
