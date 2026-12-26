using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Pages;

/// <summary>
/// The person's own switch for the AI through the hub (0.x: <c>aiCard()</c> of <c>ui/account.js</c>, AI-01): whether the AI may be asked for them (off until they switch it on) and their limit of calls a day, with how many of today are used. Without a hub it says the AI is
/// not available and nothing else (CODE-01). It is ONE form that posts to <c>/settings/ai</c> and leads back to the page that shows the card (<paramref name="next"/>, a path of this server) with a hint, as <see cref="AppearanceCard"/> does: an app puts it on its own
/// settings page, and the page of the base shows it alone.
/// </summary>
/// <param name="state">The state of the form of the page that shows the card (<c>Page.Form</c>).</param>
/// <param name="ai">Whether a hub is set up, the person's switch, the calls of today and the limit (<see cref="ReadAiState"/>).</param>
/// <param name="next">Where the form leads back to after a save.</param>
public sealed class AiCard(FormState state, AiState ai, string next) : IComponent
{
    public const string Address = "/settings/ai";

    /// <summary>Where the form posts: the base's own address. The catalogue shows the card with an address of its own, so that trying it saves nothing.</summary>
    public string Action { get; init; } = Address;

    /// <summary>Whether the card has a heading of its own; the page of the base that shows the card alone has the same word as its title and leaves it out.</summary>
    public bool Titled { get; init; } = true;

    public void Write(ref Html h)
    {
        if (!ai.Configured)
        {
            new Card(Titled ? "ai.title" : null, new Muted("ai.intro"), ai.Way is { Kind: OutsideWayKind.NeedsHubRight } way ? new OutsideMissing(way, AiLink.Name) : Notice.Info("ai.not_available")).Write(ref h);
            return;
        }
        new Card(Titled ? "ai.title" : null,
            new Muted("ai.intro"),
            new Form(Action,
                [new HiddenField("next", RequestChecks.LocalOrNull(next) ?? Address),
                new FormSwitch("ai_enabled", "ai.enable", state, ai.Enabled, "ai.enable_hint"),
                new FormControl("ai_limit", "ai.limit", state, ControlKind.Number, start: ai.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture)).Hint("ai.limit_hint").Range("1", "100").Hints(inputmode: "numeric"),
                new Muted(new Say("ai.today", ("used", ai.UsedToday.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("limit", ai.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
                .. Action == Address ? [] : new IComponent[] { new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("form-actions") }]) { Autosave = Action == Address }).Write(ref h);       // saves at once (decision 877)
    }
}

/// <summary>
/// The page of the base that shows <see cref="AiCard"/> alone, and the address the card posts to. Any signed-in person may change their own settings, whatever the role (<see cref="Permissions.Session"/>); the values go through the rules of the settings
/// (<c>ai.enabled</c>, <c>ai.daily_calls</c> of 1 to 100, OPS-03). A save leads back to <c>next</c> (a path of this server, else this page) with a hint.
/// </summary>
[Page(AiCard.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class AiPage(ReadAiState read, SaveSettings save, BaseAppOptions options, ShellInfo? shell = null) : Page
{
    private AiState _state = new(false, false, 0, HubAi.DefaultDailyCalls);
    private bool _allowed;          // the person comes from "Allow in JulOS" (OutsideAllowPage)

    public override async ValueTask Load(PageContext c)
    {
        _allowed = c.QueryOnce("outside") == AiLink.Name && c.QueryOnce("result") == "allowed";
        var state = await c.Run(read, default);
        if (!state.Ok) { c.Fail(state.Error!); return; }
        _state = state.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var changes = new List<SettingChange> { SettingChange.Flag(HubAi.EnabledKey, form.Get("ai_enabled") == "1") };
        var limit = form.Get("ai_limit").Trim();
        if (limit.Length > 0)
        {
            if (!(int.TryParse(limit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 100))
                return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Please check the marked fields.", new Dictionary<string, string> { ["ai_limit"] = "out_of_range" }));
            changes.Add(new SettingChange(HubAi.CallsKey, n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        var result = await c.Run(save, new SaveSettingsInput(changes));
        return result.Ok ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? AiCard.Address, "settings.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("ai.title").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        page.Add(AiTabs.Bar(options, AiCard.Address));
        // only what is true now: a made-up address says nothing. The right is the app's; the switch below stays the person's own
        if (_allowed && _state.Configured) page.Add(Notice.State(NoticeKind.Ok, "ai.allowed", _state.Enabled ? null : "ai.allowed_switch"));
        page.Add(new AiCard(Form, _state, Form.Value("next", AiCard.Address)) { Titled = false });
    }
}
