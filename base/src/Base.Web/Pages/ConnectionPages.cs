using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Pages;

/// <summary>
/// The connections page (0.x: <c>hubCard()</c> and <c>connectionsCard()</c> of <c>ui/hub.js</c>, in their words and order), for whoever holds <see cref="BasePermissions.Settings"/> (the role admin always). Three cards, each a plain form to this page:
/// the hub for signing in (address, client id, secret, the switch, what to enter at the hub), the hub for the AI (public address, optional inner address, the app key) and the level of the AI (model, effort, the cap, the pseudonym switch). Which button was
/// pressed is the field <c>do</c>: every button carries its own value, the first button of a form (Save) is what Enter presses, and no form has a second <c>do</c> of its own. Nothing needs script: "Check connection" is a post that shows its result on the page. The secret and the key are stored encrypted, never written into a page again (the field is empty and says "a secret is stored"), and
/// saving one is a step with a step-up (AUTH-15): without a fresh proof the post leads to the confirm page and back, and the page says so above, so the person confirms before typing. A wrong address stands at its field in words. The checks call another
/// server, which the services mark as exempt from the time budget; the page itself reads one service.
/// </summary>
// Budget: saving a connection checks it against the other server and writes through its own connection (5 trips), PERF-02.
[Budget(Calls = 3, Trips = 5)]
[Page("/settings/connections", BasePermissions.Settings, MaxBody = 8192)]
internal sealed class ConnectionsPage(ReadConnections read, SaveHubSettings saveHub, SetHubSecret setSecret, CheckHubSignIn checkHub, SaveAiAddress saveAi, SetAiKey setKey, CheckAiConnection checkAi, SaveAiOwnAddress saveOwn, SaveAiConnection saveOwnAll, RemoveAiOwnConnection removeOwn,
    SaveInstallationSettings saveLevel, AppRoles roles, TimeProvider clock, ShellInfo? shell = null, ShownPages? pages = null) : Page
{
    public const string Address = "/settings/connections";

    private ConnectionsView _view = new(new HubSettingsDto(null, null, false, false, null), new HubConnectionDto(null, false, null, null), new Dictionary<string, string>());
    private bool _fresh;
    private string _origin = "";
    private HubCheckDto? _hubChecked;
    private Error? _hubCheckError;
    private AiModels? _models;
    private Error? _aiCheckError;
    private bool _aiChecked, _checkedOwn;

    public override async ValueTask Load(PageContext c)
    {
        _fresh = StepUpRule.IsFresh(c.Caller!.ConfirmedAt, clock.GetUtcNow());
        _origin = c.Origin;
        var view = await c.Run(read, default);
        if (!view.Ok) { c.Fail(view.Error!); return; }
        _view = view.Value;
    }

    // ---- the post: which card, which button ----

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _fresh = StepUpRule.IsFresh(c.Caller!.ConfirmedAt, clock.GetUtcNow());
        _origin = c.Origin;
        switch (form.Get("do"))
        {
            case "hub-save": return await SaveHub(c, form);
            case "hub-check": return await Check(c, hub: true);
            case "ai-save": return await SaveAi(c, form);
            case "ai-check": return await Check(c, hub: false);
            case "own-save": return await SaveOwn(c, form);
            case "own-check": return await Check(c, hub: false, own: true);
            case "level-save": return await SaveLevel(c, form);
            default: return PageResult.Fail(Error.Invalid("invalid", "This page takes no such step."));
        }
    }

    /// <summary>A failure of a service with the names of its fields turned into the names of this page's fields (every card has fields of its own, so the ids stay unique).</summary>
    private static PageResult Again(Error error, params (string Service, string Field)[] names)
    {
        if (error.Fields is not { Count: > 0 } fields) return PageResult.Again(error);
        var renamed = fields.ToDictionary(f => names.FirstOrDefault(n => n.Service == f.Key) is { Field: { } mine } ? mine : f.Key, f => f.Value);
        return PageResult.Again(new Error(error.Kind, error.Code, error.Message, renamed, error.RetryAfter));
    }

    private async ValueTask<PageResult> SaveHub(PageContext c, FormData form)
    {
        var secret = form.Get("hub_secret");
        var names = new[] { ("url", "hub_url"), ("clientId", "hub_client_id"), ("secret", "hub_secret"), ("enabled", "hub_enabled") };
        if (secret.Length > 0 && !ConnectionRules.SecretOk(secret)) return Again(ConnectionRules.Wrong("secret", "hub.secret", "The secret has 8 to 200 characters."), names);
        var saved = await c.Run(saveHub, new HubSignInInput(form.Get("hub_url"), form.Get("hub_client_id"), form.Get("hub_enabled") == "1", secret.Length > 0));
        // the switch has no place for an error of its own: the card says in words that something is still missing
        if (!saved.Ok && saved.Error!.Code == "hub.incomplete") return PageResult.Again(new Error(saved.Error.Kind, saved.Error.Code, saved.Error.Message));
        if (!saved.Ok) return Again(saved.Error!, names);
        if (secret.Length > 0)
        {
            // a secret needs a fresh proof: without one nothing of it is stored and the pipeline leads to the confirm page (what was saved above stays, and the switch waits for the secret)
            var stored = await c.Run(setSecret, secret);
            if (!stored.Ok) return Again(stored.Error!, names);
        }
        return PageResult.Redirect(Address, "settings.saved");
    }

    private async ValueTask<PageResult> SaveAi(PageContext c, FormData form)
    {
        var key = form.Get("ai_key");
        var names = new[] { ("url", "ai_url"), ("innerUrl", "ai_inner_url"), ("key", "ai_key") };
        if (key.Length > 0 && !HubKeyStore.KeyOk(key.Trim())) return Again(ConnectionRules.Wrong("key", "hub.key", "The key has 8 to 300 characters without spaces."), names);
        var saved = await c.Run(saveAi, new AiAddressInput(form.Get("ai_url"), form.Get("ai_inner_url")));
        if (!saved.Ok) return Again(saved.Error!, names);
        if (key.Length > 0)
        {
            var stored = await c.Run(setKey, key);
            if (!stored.Ok) return Again(stored.Error!, names);
        }
        return PageResult.Redirect(Address, "settings.saved");
    }

    /// <summary>The AI at an address of its own (1.0.3): the switch off sends the AI back to the connection of the hub (the own address and key are forgotten); on saves the address and the key in one step when a key is typed (one step-up), else the address alone.</summary>
    private async ValueTask<PageResult> SaveOwn(PageContext c, FormData form)
    {
        if (form.Get("ai_own") != "1")
        {
            // P-05: the switch is off while there is no own connection and something was typed: saving would drop it without a word. Say so and keep what was typed (not the key).
            if (form.Get("own_url").Length > 0 || form.Get("own_inner_url").Length > 0 || form.Get("own_key").Length > 0)
            {
                var current = await c.Run(read, default);
                if (current.Ok && current.Value.Own?.Url is null) return PageResult.Again(new Error(ErrorKind.Invalid, "own_switch_off", "Switch on \"The AI has its own address\" to save these."));
            }
            var gone = await c.Run(removeOwn, default);
            return gone.Ok ? PageResult.Redirect(Address, "settings.saved") : PageResult.Again(gone.Error!);
        }
        var key = form.Get("own_key");
        var names = new[] { ("url", "own_url"), ("innerUrl", "own_inner_url"), ("key", "own_key") };
        if (key.Length > 0 && !HubKeyStore.KeyOk(key.Trim())) return Again(ConnectionRules.Wrong("key", "hub.key", "The key has 8 to 300 characters without spaces."), names);
        var saved = key.Length > 0
            ? await c.Run(saveOwnAll, new AiConnectionInput(form.Get("own_url"), form.Get("own_inner_url"), key))
            : await c.Run(saveOwn, new AiAddressInput(form.Get("own_url"), form.Get("own_inner_url")));
        return saved.Ok ? PageResult.Redirect(Address, "settings.saved") : Again(saved.Error!, names);
    }

    private async ValueTask<PageResult> SaveLevel(PageContext c, FormData form)
    {
        var cap = form.Get("ai_cap").Trim();
        if (cap.Length > 0 && !(int.TryParse(cap, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 1000))
            return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Please check the marked fields.", new Dictionary<string, string> { ["ai_cap"] = "conn.cap_bad" }));
        var model = form.Get("ai_model");
        var effort = form.Get("ai_effort");
        var changes = new List<SettingChange>
        {
            model is "" or "default" ? SettingChange.Reset(HubAi.ModelKey) : SettingChange.Text(HubAi.ModelKey, model),
            effort.Length == 0 ? SettingChange.Reset(HubAi.EffortKey) : SettingChange.Text(HubAi.EffortKey, effort),
            cap.Length == 0 ? SettingChange.Reset(HubAi.CapKey) : new SettingChange(HubAi.CapKey, cap),
            form.Get("ai_person_header") == "1" ? SettingChange.Reset(HubAi.PersonHeaderKey) : SettingChange.Flag(HubAi.PersonHeaderKey, false),     // on is the default, so only "off" is stored
        };
        var saved = await c.Run(saveLevel, new SaveSettingsInput(changes));
        if (saved.Ok) return PageResult.Redirect(Address, "settings.saved");
        // the rule refused the model or the effort (the form offers only good ones, so this is a made-up post): said at the model
        var error = saved.Error!;
        if (error.Fields is { Count: > 0 }) error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["ai_model"] = "invalid" });
        return PageResult.Again(error);
    }

    /// <summary>"Check connection": the result stands on the page, in the card it belongs to. The page is shown as the post left it, loaded again (a post keeps nothing of the visit); nothing is stored.</summary>
    private async ValueTask<PageResult> Check(PageContext c, bool hub, bool own = false)
    {
        if (hub)
        {
            var done = await c.Run(checkHub, default);
            if (done.Ok) _hubChecked = done.Value; else _hubCheckError = done.Error;
        }
        else
        {
            var done = await c.Run(checkAi, default);
            _aiChecked = true;
            _checkedOwn = own;
            if (done.Ok) _models = done.Value; else _aiCheckError = done.Error;
        }
        var view = await c.Run(read, default);
        if (!view.Ok) return PageResult.Fail(view.Error!);
        _view = view.Value;
        return PageResult.Render();
    }

    // ---- the page ----

    public override void Define(PageBody page)
    {
        page.Title("conn.title").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        var hub = _view.Hub;
        var ai = _view.Ai;
        var level = _view.Level;
        IComponent confirmFirst = _fresh ? new Nothing() : new Notice("warn", new T("conn.confirm_first"), new Text(" "), new LinkButtonText(StepUpRule.ConfirmPath + "?purpose=conn&next=" + Uri.EscapeDataString(Address), "stepup.confirm"));

        // ---- the hub for signing in ----
        var hubCheckNotice = _hubCheckError is not null ? (IComponent)new ProblemNotice(_hubCheckError) : _hubChecked is not null ? new Notice("ok", new Say("hub.check_ok", ("name", _hubChecked.Name))) : new Nothing();
        page.Add(new Card("hub.title",
            new Muted("hub.intro"),
            new ProblemNotice(IsStep("hub-save") ? Form.Problem : null),
            new Form(Address,
                new FormControl("hub_url", "hub.url", Form, maxLength: 200, start: hub.Url ?? "").Hint("hub.url_hint").Hints("off").Raw(),
                new FormControl("hub_client_id", "hub.client_id", Form, maxLength: 100, start: hub.ClientId ?? "").Hints("off").Raw(),
                Masked(new FormControl("hub_secret", "hub.secret", Form, ControlKind.Password, maxLength: 200).Hint(hub.SecretSet ? "hub.secret_kept" : "hub.secret_hint").Hints("off").NoEcho(), hub.SecretSet),
                new FormSwitch("hub_enabled", "hub.enabled", Form, hub.Enabled, "hub.enabled_hint"),
                confirmFirst,
                hubCheckNotice,
                new El(Tag.Div,
                    new Button("common.save") { Name = "do", Value = "hub-save", IconName = Ic.Check },
                    new Button("hub.check", ButtonKind.Outline) { Name = "do", Value = "hub-check", IconName = Ic.CheckCircle },
                    hub.Url is null ? new Nothing() : new LinkButton(Address + "/hub/remove", "hub.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash }).Class("form-actions").Class("reverse"))));
        page.Add(new Card("hub.enter",
            new EnterLine("hub.return_address", _origin + HubPaths.Callback),
            new EnterLine("hub.signed_out_address", _origin + HubPaths.SignedOut),
            new EnterLine("hub.logout_address", _origin + HubPaths.BackChannelLogout),
            new El(Tag.P, new RolesLine(roles)).Class("field-hint")));

        // ---- the messages to people through the hub (decision 404): only for an app that sends them; plain text, no script ----
        if (_view.Messages is { } messages)
            page.Add(new Card("hubmsg.title",
                new Muted("hubmsg.intro"),
                messages.Connected ? new Notice("ok", new T("hubmsg.state_ready")) : new Notice("warn", new T("hubmsg.state_off")),
                new El(Tag.P, new Say("hubmsg.waiting", ("count", messages.Waiting.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
                messages.LastCode is { } code ? new El(Tag.P, new Say("hubmsg.last", ("code", code))) : new Nothing(),
                messages.Connected ? new Nothing() : new El(Tag.Div, new LinkButton(ConnectAskPage.Address, "hubmsg.connect", ButtonKind.Outline)).Class("form-actions")));

        if (pages is not null && !pages.Set.HasFlag(BasePageSet.Ai)) return;     // an app that is itself the AI gateway: no AI through the centre

        // ---- the hub for the AI ----
        var state = ai.Url is null ? new Notice("", new T("conn.state_none")) : !ai.KeySet ? new Notice("warn", new T("conn.state_no_key")) : new Notice("ok", new Say("conn.state_ready", ("host", ai.Host ?? "")));
        IComponent CheckNotice(bool ownCard) => _aiCheckError is not null && _checkedOwn == ownCard ? new ProblemNotice(_aiCheckError)
            : _aiChecked && _models is not null && _checkedOwn == ownCard ? new Notice("ok", new Say("conn.check_ok", ("host", _view.AiHost ?? ""))) : new Nothing();
        var aiCheckNotice = CheckNotice(false);
        var own = _view.Own ?? new HubConnectionDto(null, false, null, null);
        var ownOn = own.Url is not null;
        page.Add(new Card("conn.ai",
            new Muted("conn.intro"),
            state,
            new ProblemNotice(IsStep("ai-save") ? Form.Problem : null),
            new Form(Address,
                new FormControl("ai_url", "conn.url", Form, maxLength: 200, start: ai.Url ?? "").Hint("conn.url_hint").Hints("off").Raw(),
                new FormControl("ai_inner_url", "conn.inner_url", Form, maxLength: 200, start: ai.InnerUrl ?? "").Hint("conn.inner_url_hint").Hints("off").Raw(),
                Masked(new FormControl("ai_key", "conn.key", Form, ControlKind.Password, maxLength: 300).Hint(ai.KeySet ? "conn.key_kept" : "conn.key_hint").Hints("off").NoEcho(), ai.KeySet),
                confirmFirst,
                aiCheckNotice,
                new El(Tag.Div,
                    new Button("common.save") { Name = "do", Value = "ai-save", IconName = Ic.Check },
                    new Button("conn.check", ButtonKind.Outline) { Name = "do", Value = "ai-check", IconName = Ic.CheckCircle },
                    ai.Url is null ? new Nothing() : new LinkButton(Address + "/ai/remove", "conn.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash }).Class("form-actions").Class("reverse"))));

        // ---- the AI at an address of its own (1.0.3) ----
        var ownState = !ownOn ? new Notice("", new T("own.state_off")) : !own.KeySet ? new Notice("warn", new T("conn.state_no_key")) : new Notice("ok", new Say("conn.state_ready", ("host", own.Host ?? "")));
        page.Add(new Card("own.title",
            new Muted("own.intro"),
            ownState,
            new ProblemNotice(IsStep("own-save") ? Form.Problem : null),
            new Form(Address,
                new FormSwitch("ai_own", "own.switch", Form, ownOn, "own.switch_hint"),
                new FormControl("own_url", "own.url", Form, maxLength: 200, start: own.Url ?? "").Hint("own.url_hint").Hints("off").Raw(),
                new FormControl("own_inner_url", "own.inner_url", Form, maxLength: 200, start: own.InnerUrl ?? "").Hint("own.inner_url_hint").Hints("off").Raw(),
                Masked(new FormControl("own_key", "own.key", Form, ControlKind.Password, maxLength: 300).Hint(own.KeySet ? "conn.key_kept" : "own.key_hint").Hints("off").NoEcho(), own.KeySet),
                confirmFirst,
                CheckNotice(true),
                new El(Tag.Div,
                    new Button("common.save") { Name = "do", Value = "own-save", IconName = Ic.Check },
                    new Button("conn.check", ButtonKind.Outline) { Name = "do", Value = "own-check", IconName = Ic.CheckCircle },
                    ownOn ? new LinkButton(Address + "/ai-own/remove", "own.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash } : new Nothing()).Class("form-actions").Class("reverse"))));

        // ---- the level of the AI ----
        level.TryGetValue(HubAi.CapKey, out var cap);
        level.TryGetValue(HubAi.ModelKey, out var modelJson);
        level.TryGetValue(HubAi.EffortKey, out var effortJson);
        page.Add(new Card("conn.level",
            new Muted("conn.level_hint"),
            new ProblemNotice(IsStep("level-save") ? Form.Problem : null),
            new Form(Address,
                new ModelSelect(Form, _models, Plain(modelJson) ?? "default"),
                new FormSelect("ai_effort", "conn.effort", Form, EffortChoices, Plain(effortJson) ?? "") { Dropdown = true },
                new FormControl("ai_cap", "conn.cap", Form, ControlKind.Number, start: cap ?? "").Hint("conn.cap_hint").Range("1", "1000").Placeholder("conn.cap_placeholder"),
                new FormSwitch("ai_person_header", "conn.person_header", Form, !(level.TryGetValue(HubAi.PersonHeaderKey, out var ph) && ph == "false"), "conn.person_header_hint"),
                new El(Tag.Div, new Button("conn.save_level") { Name = "do", Value = "level-save", IconName = Ic.Check }).Class("form-actions"))));
    }

    /// <summary>A secret that is stored shows only dots as its placeholder (the field itself stays empty and is never filled from the store).</summary>
    private static FormControl Masked(FormControl field, bool set) => set ? field.Placeholder("hub.secret_mask") : field;

    /// <summary>Whether the form shown again after a failed post is this card's (the pressed button's <c>do</c> was entered).</summary>
    private bool IsStep(string step) => Form.Value("do") == step;

    private static string? Plain(string? json) => json is null ? null : System.Text.Json.JsonSerializer.Deserialize<string>(json);

    private static readonly Choice[] EffortChoices =
    [
        new("", "conn.effort_default"), new("minimal", "conn.effort.minimal"), new("low", "conn.effort.low"), new("medium", "conn.effort.medium"), new("high", "conn.effort.high"), new("xhigh", "conn.effort.xhigh"),
    ];
}

/// <summary>A link that stands inside a line of text (a notice that leads on): the label is a text key, the address a path of this server.</summary>
internal sealed class LinkButtonText(string href, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Set(Attr.Href, href); h.T(labelKey); h.Close(Tag.A);
    }
}

/// <summary>Nothing: a place where a part of a page is left out (a notice that is not needed now) writes no markup at all.</summary>
internal sealed class Nothing : IComponent
{
    public void Write(ref Html h) { }
}

/// <summary>One address the administrator enters at the hub: its label and the full address of this very server (the origin the browser used plus the path), as text that a tap selects whole (<see cref="LinkField"/>).</summary>
internal sealed class EnterLine(string labelKey, string address) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("field"u8);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("line"u8);
        new LinkField(address, labelKey).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>"Roles of this app: admin (Administrator), member (Member)": the keys the hub must send in its <c>role</c> claim, with their names in the language of the page.</summary>
internal sealed class RolesLine(AppRoles roles) : IComponent
{
    public void Write(ref Html h)
    {
        var language = h.Texts.Language;
        var list = string.Join(", ", roles.All.Select(r => r.Key + " (" + r.Name.For(language) + ")"));
        h.T("hub.roles_line", ("roles", list));
    }
}

/// <summary>
/// The model of the AI as the hub's list: the default of the hub, then every model the last "Check connection" read (the name, the id as its hint, "default" for the hub's own), then the one stored if the list does not have it. Before a check only the stored
/// one is there, so the page needs no call to the hub (0.x filled the list the same way).
/// </summary>
internal sealed class ModelSelect(FormState state, AiModels? models, string current) : IComponent
{
    public void Write(ref Html h)
    {
        var defaultWord = Encoding.UTF8.GetString(h.Texts.Get("conn.model_is_default"));
        var choices = new List<Choice> { new("default", "conn.model_default") };
        if (models is not null)
            foreach (var m in models.Models)
                choices.Add(new Choice(m.Id, "conn.model_default", Text: (m.Name ?? m.Id) + (m.Default || m.Id == models.Default ? " · " + defaultWord : "")));
        if (current != "default" && choices.All(c => c.Value != current)) choices.Add(new Choice(current, "conn.model_default", Text: current));
        new FormSelect("ai_model", "conn.model", state, [.. choices], current) { Dropdown = true }.Write(ref h);
        if (models is { Unavailable.Length: > 0 }) { h.Open(Tag.P); h.Class("field-hint"u8); h.T("conn.unavailable", ("list", string.Join(", ", models.Unavailable))); h.Close(Tag.P); }
    }
}

/// <summary>The question before the connection for signing in is removed. People who sign in only through the hub cannot get in afterwards.</summary>
[Page(ConnectionsPage.Address + "/hub/remove", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class HubRemovePage(RemoveHubSignIn remove) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(remove, default);
        return done.Ok ? PageResult.Redirect(ConnectionsPage.Address, "conn.removed") : PageResult.Again(done.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("hub.remove_title").AddDialog(new ConfirmDialog("hub.remove_title", [new Muted("hub.remove_text")], "hub.remove", ConnectionsPage.Address + "/hub/remove", ConnectionsPage.Address, problem: Form.Problem));
}

/// <summary>The question before the connection for the AI is removed. Every AI feature then says it is not available; everything else works.</summary>
[Page(ConnectionsPage.Address + "/ai/remove", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class AiRemovePage(RemoveAiConnection remove) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(remove, default);
        return done.Ok ? PageResult.Redirect(ConnectionsPage.Address, "conn.removed") : PageResult.Again(done.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("conn.remove_title").AddDialog(new ConfirmDialog("conn.remove_title", [new Muted("conn.remove_text")], "conn.remove", ConnectionsPage.Address + "/ai/remove", ConnectionsPage.Address, problem: Form.Problem));
}

/// <summary>The question before the AI's own connection is removed. The AI then uses the connection of the central sign-in again; the hub's address and key stay.</summary>
[Page(ConnectionsPage.Address + "/ai-own/remove", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class AiOwnRemovePage(RemoveAiOwnConnection remove) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(remove, default);
        return done.Ok ? PageResult.Redirect(ConnectionsPage.Address, "conn.removed") : PageResult.Again(done.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("own.remove_title").AddDialog(new ConfirmDialog("own.remove_title", [new Muted("own.remove_text")], "own.remove", ConnectionsPage.Address + "/ai-own/remove", ConnectionsPage.Address, problem: Form.Problem));
}
