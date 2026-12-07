using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The clients of the outside providers (decision 367, 381), for whoever holds <see cref="BasePermissions.Settings"/>: per provider the app names, a card with the address to register at the provider, the client id and the secret. The secret is write-only:
/// the field is empty and only says whether one is stored; saving needs a fresh proof (AUTH-15), without one the post leads to the confirm page and back, and the page says so above. An empty secret keeps the stored one. Exists only for an app that names a provider.
/// </summary>
// Budget: the read is one statement; a save writes through the store's own connection.
[Budget(Calls = 2, Trips = 4)]
[Page(OutsideClientsPage.Address, BasePermissions.Settings, MaxBody = 4096)]
internal sealed class OutsideClientsPage(ReadOutsideClients read, SaveOutsideClient save, TimeProvider clock, ShellInfo? shell = null) : Page
{
    public const string Address = "/settings/outside";

    private OutsideClientsView _view = new([]);
    private bool _fresh;
    private string _origin = "";

    public override async ValueTask Load(PageContext c)
    {
        _fresh = StepUpRule.IsFresh(c.Caller!.ConfirmedAt, clock.GetUtcNow());
        _origin = c.Origin;
        var view = await c.Run(read, default);
        if (!view.Ok) { c.Fail(view.Error!); return; }
        _view = view.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _fresh = StepUpRule.IsFresh(c.Caller!.ConfirmedAt, clock.GetUtcNow());
        _origin = c.Origin;
        var step = form.Get("do");
        var name = step.StartsWith("save:", StringComparison.Ordinal) ? step[5..] : "";
        var read1 = await c.Run(read, default);
        if (!read1.Ok) return PageResult.Fail(read1.Error!);
        _view = read1.Value;
        if (_view.Providers.All(p => p.Name != name)) return PageResult.Fail(Error.Invalid("invalid", "This page takes no such step."));
        var saved = await c.Run(save, new OutsideClientInput(name, form.Get(name + "_client_id"), form.Get(name + "_secret")));
        if (saved.Ok) return PageResult.Redirect(Address, "settings.saved");
        var error = saved.Error!;
        if (error.Fields is { Count: > 0 } fields)
            error = new Error(error.Kind, error.Code, error.Message, fields.ToDictionary(f => f.Key switch { "client_id" => name + "_client_id", "client_secret" => name + "_secret", _ => f.Key }, f => f.Value), error.RetryAfter);
        return PageResult.Again(error);
    }

    public override void Define(PageBody page)
    {
        page.Title("outside.title").Sub("outside.intro").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        IComponent confirmFirst = _fresh ? new Nothing() : new Notice("warn", new T("outside.confirm_first"), new Text(" "), new LinkButtonText(StepUpRule.ConfirmPath + "?purpose=outside.client&next=" + Uri.EscapeDataString(Address), "stepup.confirm"));
        foreach (var p in _view.Providers)
        {
            var mine = Form.Value("do") == "save:" + p.Name;
            var secret = new FormControl(p.Name + "_secret", "outside.secret", Form, ControlKind.Password, maxLength: 500).Hint(p.SecretSet ? "outside.secret_kept" : "outside.secret_hint").Hints("off").NoEcho();
            page.Add(new Card(null,
                new El(Tag.H2, new Say("outside.card", ("name", p.Display))).Class("ct"),
                new Muted("outside.enter"),
                new EnterLine("outside.callback", _origin + p.CallbackPath),
                new ProblemNotice(mine ? Form.Problem : null),
                new Form(Address,
                    new FormControl(p.Name + "_client_id", "outside.client_id", Form, maxLength: 200, start: p.ClientId ?? "").Hints("off").Raw(),
                    p.SecretSet ? secret.Placeholder("hub.secret_mask") : secret,
                    confirmFirst,
                    new El(Tag.Div, new Button("common.save") { Name = "do", Value = "save:" + p.Name, IconName = Ic.Check }).Class("form-actions").Class("reverse"))));
        }
    }
}
