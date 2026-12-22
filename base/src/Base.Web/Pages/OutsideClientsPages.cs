using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The clients of the outside providers (decision 367, 381), for whoever holds <see cref="BasePermissions.Settings"/>: per provider the app names, a card with the address to register at the provider, the client id and the secret. The secret is write-only:
/// the field is empty and only says whether one is stored; saving is a critical step (AUTH-15): the Save button is the press that confirms it (decision 465). An empty secret keeps the stored one. A provider with a guide (<see cref="OutsideProvider.HasGuide"/>) links to it
/// (<see cref="OutsidePaths.Guide"/>), and a stored client file whose return addresses lack the callback is warned about. Exists only for an app that names a provider.
/// </summary>
// Budget: the read is one statement; a save writes through the store's own connection.
[Budget(Calls = 2, Trips = 4)]
[Page(OutsideClientsPage.Address, BasePermissions.Settings, MaxBody = 4096)]
internal sealed class OutsideClientsPage(OutsideRegistry registry, ReadOutsideClients read, SaveOutsideClient save, OutsideClientResolver resolver, ShellInfo? shell = null) : Page
{
    public const string Address = "/settings/outside";

    private OutsideClientsView _view = new([]);
    private string _origin = "";
    private readonly Dictionary<string, string> _fromHub = [];       // provider -> the id of the client the linked hub gives (only where no own client is stored)
    private readonly HashSet<string> _unreadable = [];               // providers whose own client is stored but cannot be opened: no client is used, the hub's never stands in

    /// <summary>Where each provider without an own client gets one: from the linked hub, when it gives one (the resolver asks the hub only when a call is due). The secret is never read here, only the id.</summary>
    private async Task ReadHubAsync(PageContext c)
    {
        _fromHub.Clear();
        _unreadable.Clear();
        foreach (var p in _view.Providers)
        {
            var used = await resolver.ResolveAsync(p.Name, c.Ct);
            if (p.ClientId is not null) { if (used is null) _unreadable.Add(p.Name); }
            else if (used is { Source: OutsideClientSource.Hub } hub) _fromHub[p.Name] = hub.Client.ClientId;
        }
    }

    public override async ValueTask Load(PageContext c)
    {
        _origin = c.Origin;
        var view = await c.Run(read, default);
        if (!view.Ok) { c.Fail(view.Error!); return; }
        _view = view.Value;
        await ReadHubAsync(c);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _origin = c.Origin;
        var step = form.Get("do");
        var name = step.StartsWith("save:", StringComparison.Ordinal) ? step[5..] : "";
        var read1 = await c.Run(read, default);
        if (!read1.Ok) return PageResult.Fail(read1.Error!);
        _view = read1.Value;
        await ReadHubAsync(c);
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
        foreach (var p in _view.Providers)
        {
            var mine = Form.Value("do") == "save:" + p.Name;
            var secret = new FormControl(p.Name + "_secret", "outside.secret", Form, ControlKind.Password, maxLength: 500).Hint(p.SecretSet ? "outside.secret_kept" : "outside.secret_hint").Hints("off").NoEcho();
            page.Add(new Card(null,
                new El(Tag.H2, new Say("outside.card", ("name", p.Display))).Class("ct"),
                new Muted("outside.enter"),
                // where the client comes from (decision 857): the own one always wins; with none, the linked hub's
                p.ClientId is not null ? (_unreadable.Contains(p.Name) ? Notice.Warn(new Say("outside.source_unreadable", ("name", p.Display))) : new Muted("outside.source_own")) : _fromHub.TryGetValue(p.Name, out var hubId) ? Notice.Info(new Say("outside.source_hub", ("id", OutsideClientFile.Shorten(hubId)))) : (IComponent)new Nothing(),
                new EnterLine("outside.callback", _origin + p.CallbackPath),
                // the file's return addresses lack this app's callback: the provider will refuse the connection (null: unknown, nothing to say)
                p.HoldsCallback(_origin) == false ? Notice.Warn(new Say("outside.mismatch", ("name", p.Display))) : (IComponent)new Nothing(),
                registry.Find(p.Name) is { HasGuide: true } ? new El(Tag.Div, new LinkButton(OutsidePaths.Guide(p.Name), "outside.guide_link", ButtonKind.Tonal) { IconName = Ic.Key }).Class("cluster") : (IComponent)new Nothing(),
                new ProblemNotice(mine ? Form.Problem : null),
                new Form(Address,
                    new FormControl(p.Name + "_client_id", "outside.client_id", Form, maxLength: 200, start: p.ClientId ?? "").Hints("off").Raw(),
                    p.SecretSet ? secret.Placeholder("hub.secret_mask") : secret,
                    new El(Tag.Div, new Button("common.save", ButtonKind.Primary) { Name = "do", Value = "save:" + p.Name, IconName = Ic.Check }).Class("form-actions").Class("reverse")) { Confirms = "outside.client" }));
        }
    }
}
