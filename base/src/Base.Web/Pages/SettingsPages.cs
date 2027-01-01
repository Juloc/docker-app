using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Notifications;
using Base.Web.Settings;

namespace Base.Web.Pages;

/// <summary>
/// The person's own appearance, the settings every app has (0.x: <c>appearanceCard()</c>): light or dark, the colour of their own, the language and the time zone. It is ONE form that posts to <c>/settings/appearance</c> and leads back to the page that
/// shows the card (<paramref name="next"/>, a path of this server) with a hint, in the new language and light from the first byte. An app puts the card on its own settings page; the page of the base (<c>/settings/appearance</c>) shows it alone.
/// </summary>
/// <param name="state">The state of the form of the page that shows the card (<c>Page.Form</c>), for the entered values and the errors.</param>
/// <param name="scheme">The person's choice now: <c>auto</c>, <c>light</c> or <c>dark</c>.</param>
/// <param name="language">The person's choice now: <c>de</c>, <c>en</c> or <c>system</c>.</param>
/// <param name="accent">The person's own colour <c>#rrggbb</c>, or empty for the app's own.</param>
/// <param name="next">Where the form leads back to after a save.</param>
/// <param name="zone">The person's choice of time zone now: the name of a zone or <c>device</c> (the default).</param>
/// <param name="density">The person's choice of density now: <c>compact</c>, <c>normal</c>, <c>airy</c> or <c>app</c> (the app's own, the default; COLOR-01).</param>
public sealed class AppearanceCard(FormState state, string scheme, string language, string accent, string next, string zone = Zones.Device, string density = Look.AppDensity, string? deviceZone = null) : IComponent
{
    public const string Address = "/settings/appearance";

    /// <summary>Where the form posts: the base's own address. The catalogue shows the card with an address of its own, so that trying it saves nothing.</summary>
    public string Action { get; init; } = Address;

    /// <summary>Whether the card has a heading of its own. The page of the base that shows the card alone has the same word as its title and leaves it out (one heading, not two).</summary>
    public bool Titled { get; init; } = true;

    /// <summary>The card for the person of a request: their current choices are the starting values.</summary>
    public static AppearanceCard For(Caller caller, FormState state, string next, bool titled = true) => new(state, caller.Theme, caller.Language, caller.Accent ?? "", next, caller.Zone, caller.Density ?? Look.AppDensity, caller.DeviceZone) { Titled = titled, Hub = caller.Hub };

    /// <summary>The choice "as at the hub" and the value of every field it may be chosen in: the person's own value here, else this.</summary>
    public const string AtHub = "hub";

    /// <summary>For a person who came through the hub (<see cref="Caller.Hub"/>): every field offers "as at the hub" first, saying what that is, and it is chosen while the person set nothing here.</summary>
    public HubChoices? Hub { get; init; }

    private sealed class HubFields(HubChoices hub, FormState state, string? deviceZone) : IComponent
    {
        public void Write(ref Html h)
        {
            var set = h.Texts;
            string As(string key, Func<string, string> word) => hub.Sent.TryGetValue(key, out var v)
                ? PersonTexts.Plain(set, "settings.as_hub", ("hub", hub.Name), ("value", word(v)))
                : PersonTexts.Plain(set, "settings.as_hub_unset", ("hub", hub.Name));
            string Text(string key) => PersonTexts.Plain(set, key);
            string Own(string key) => hub.Own.GetValueOrDefault(key) ?? AtHub;
            Choice Hubs(string key, Func<string, string> word) => new(AtHub, "", Text: As(key, word));
            new FormSelect("scheme", "settings.scheme", state, [Hubs("scheme", v => Text("settings.scheme_" + v)), .. Schemes], Own("scheme")).Write(ref h);
            new ColorChoice("settings.accent", "settings.accent_hint", state, Own("accent") == "app" ? "" : Own("accent")) { HubText = hub.Sent.ContainsKey("accent") ? PersonTexts.Plain(set, "settings.as_hub_plain", ("hub", hub.Name)) : As("accent", v => v) }.Write(ref h);
            new FormSelect("density", "settings.density", state, [Hubs("density", v => Text("settings.density_" + v)), .. Densities], Own("density")).Write(ref h);
            new FormSelect("lang", "settings.language", state, [Hubs("lang", v => Text("lang." + v)), .. LanguageChoices(set.Offered)], Own("lang")) { Dropdown = true }.Write(ref h);
            new ZoneChoice(Zones.Key, "settings.zone", state, Own(Zones.Key)) { HintKey = "settings.zone_hint", WithDevice = true, DeviceZone = deviceZone, HubText = As(Zones.Key, v => ZoneChoice.CityOf(set, v)) }.Write(ref h);
        }
    }

    private static readonly Choice[] Schemes = [new("auto", "settings.scheme_auto", Ic.Monitor), new("light", "settings.scheme_light", Ic.Sun), new("dark", "settings.scheme_dark", Ic.Moon)];
    private static readonly Choice[] Densities = [new(Look.AppDensity, "settings.density_app"), new("compact", "settings.density_compact"), new("normal", "settings.density_normal"), new("airy", "settings.density_airy")];
    private static Choice[] LanguageChoices(IReadOnlyList<string> offered) => [.. offered.Select(l => new Choice(l, "lang." + l)), new("system", "lang.system")];

    private sealed class LanguageSelect(FormState state, string language) : IComponent
    {
        public void Write(ref Html h) => new FormSelect("lang", "settings.language", state, LanguageChoices(h.Texts.Offered), language) { Dropdown = true }.Write(ref h);
    }

    public void Write(ref Html h)
    {
        var saves = Action == Address;       // saves at once (decision 877); the catalogue's own address saves nothing and keeps the button
        IComponent[] own =
        [
                new FormSegmented("scheme", "settings.scheme", state, Schemes, scheme),
                new ColorChoice("settings.accent", "settings.accent_hint", state, accent),
                new FormSegmented("density", "settings.density", state, Densities, density),
                new LanguageSelect(state, language),
                new ZoneChoice(Zones.Key, "settings.zone", state, zone) { HintKey = "settings.zone_hint", WithDevice = true, DeviceZone = deviceZone },
        ];
        IComponent[] fields =
        [
                new HiddenField("next", RequestChecks.LocalOrNull(next) ?? Address),
                .. Hub is null ? own : [new HubFields(Hub, state, deviceZone)],
                .. saves ? [] : new IComponent[] { new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("form-actions") },
        ];
        new Card(Titled ? "settings.appearance" : null, new Form(Action, fields) { Autosave = saves, Reload = (Hub is null ? "" : "scheme accent ") + "density lang " + Zones.Key }).Write(ref h);
    }
}

/// <summary>
/// The page of the base that shows <see cref="AppearanceCard"/> alone, and the address the card posts to. Any signed-in person may change their own settings, whatever the role (<see cref="Permissions.Session"/>); the values go through
/// the rules of the settings (<c>SaveSettings</c>: unknown keys and values are refused, OPS-03). A save leads back to <c>next</c> (a path of this server, else this page) with a hint.
/// </summary>
[Page(AppearanceCard.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class AppearancePage(SaveSettings save, ShellInfo? shell = null) : Page
{
    private Caller _caller = null!;
    private bool _installs, _apple;

    public override ValueTask Load(PageContext c)
    {
        _caller = c.Caller!;
        // in a window of the hub's desk the browser installs nothing: the key stands only on the app's own page
        _installs = shell is { Installable: true } && !(c.Request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe");
        _apple = InstallKey.IsApple(c.Request.Headers.UserAgent.ToString());
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // "as at the hub" takes the person's own value away. For a person of the hub every other choice is stored, also the default one: it is a choice against what the hub sent
        var atHub = c.Caller!.Hub is not null;
        static SettingChange Say(string key, string value) => value == AppearanceCard.AtHub ? SettingChange.Reset(key) : SettingChange.Text(key, value);
        var changes = new List<SettingChange> { Say("scheme", form.Get("scheme")), Say("lang", form.Get("lang")) };
        if (form.Get("density") is { Length: > 0 } density) changes.Add(Say("density", density));       // a form without the field (an older card) leaves it alone
        var accent = ColorChoice.Read(form);
        // a colour that is none is refused like any other wrong value; the app's own colour takes the setting away
        // the zone: "as this device" is the default, so it takes the setting away; a form without the field (an older card) leaves it alone
        if (form.Get(Zones.Key) is { Length: > 0 } zone) changes.Add(zone == Zones.Device && !atHub ? SettingChange.Reset(Zones.Key) : Say(Zones.Key, zone));
        changes.Add(accent is null ? SettingChange.Text("accent", form.Get(ColorChoice.Custom)) : accent.Length > 0 ? Say("accent", accent) : atHub ? SettingChange.Text("accent", "app") : SettingChange.Reset("accent"));
        var result = await c.Run(save, new SaveSettingsInput(changes));
        return result.Ok ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? AppearanceCard.Address, "settings.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.appearance").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        page.Add(AppearanceCard.For(_caller, Form, Form.Value("next", AppearanceCard.Address), titled: false));
        if (_installs && shell is not null) page.Add(new InstallKey(shell.NameFor) { Image = shell.Mark.Picture, Apple = _apple });
    }
}

/// <summary>
/// The settings of the installation, for whoever holds <see cref="BasePermissions.Settings"/> (the role admin always): the reverse proxies the server believes (0.x: <c>installationCard()</c>), the installation's time zone (1.0; UTC until set) and the address of this app, the one thing passkeys are bound to (AUTH-17; empty: no passkeys). One address or network per line; an empty
/// list takes the setting back to its default (only this machine counts as a proxy, as always; <c>BASE_PROXY_TRUSTED</c> stays). A wrong line stands at the field.
/// </summary>
[Page("/settings/installation", BasePermissions.Settings, MaxBody = 8192)]
internal sealed class InstallationSettingsPage(ReadInstallationSettings read, SaveInstallationSettings save, ProxyTrust proxies, RegistrationPolicy registration, BaseAppOptions options, TextCatalog texts, ShellInfo? shell = null) : Page
{
    private string _proxies = "", _zone = "", _lang = "", _site = "", _registration = RegistrationWords.Of(RegistrationMode.Invite), _filesMax = "", _filesQuota = "";

    public override async ValueTask Load(PageContext c)
    {
        var settings = await c.Run(read, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        if (settings.Value.TryGetValue(ProxyTrust.SettingKey, out var json))
        {
            try { _proxies = string.Join('\n', JsonSerializer.Deserialize<string[]>(json) ?? []); }
            catch (JsonException) { _proxies = ""; }
        }
        if (settings.Value.TryGetValue(PasskeySite.SettingKey, out var siteJson))
        {
            try { _site = JsonSerializer.Deserialize<string>(siteJson) ?? ""; }
            catch (JsonException) { _site = ""; }
        }
        if (registration.Enabled && settings.Value.TryGetValue(RegistrationPolicy.SettingKey, out var modeJson))
        {
            try { _registration = JsonSerializer.Deserialize<string>(modeJson) ?? _registration; }
            catch (JsonException) { /* a value that is no word is mode 1, as the policy reads it */ }
        }
        if (options.Files is not null)
        {
            _filesMax = settings.Value.GetValueOrDefault(FileRules.MaxMbKey, "");
            _filesQuota = settings.Value.GetValueOrDefault(FileRules.QuotaMbKey, "");
        }
        if (settings.Value.TryGetValue(Zones.Key, out var zoneJson))
        {
            try { _zone = JsonSerializer.Deserialize<string>(zoneJson) ?? ""; }
            catch (JsonException) { _zone = ""; }
        }
        if (settings.Value.TryGetValue(SettingRules.DefaultLanguageKey, out var langJson))
        {
            try { _lang = JsonSerializer.Deserialize<string>(langJson) ?? ""; }
            catch (JsonException) { _lang = ""; }
        }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var list = form.Get("proxies").Split([' ', ',', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var change = list.Length == 0 ? SettingChange.Reset(ProxyTrust.SettingKey) : new SettingChange(ProxyTrust.SettingKey, JsonSerializer.Serialize(list));
        var zone = form.Get(Zones.Key).Trim();
        var zoneChange = zone.Length == 0 ? SettingChange.Reset(Zones.Key) : SettingChange.Text(Zones.Key, zone);
        var lang = form.Get("lang").Trim();
        var langChange = lang.Length == 0 ? SettingChange.Reset(SettingRules.DefaultLanguageKey) : SettingChange.Text(SettingRules.DefaultLanguageKey, lang);
        var site = form.Get("site").Trim();
        var siteChange = site.Length == 0 ? SettingChange.Reset(PasskeySite.SettingKey) : SettingChange.Text(PasskeySite.SettingKey, site);
        var changes = new List<SettingChange> { change, zoneChange, langChange, siteChange };
        if (registration.Enabled && form.Get(RegistrationPolicy.SettingKey) is { Length: > 0 } mode) changes.Add(SettingChange.Text(RegistrationPolicy.SettingKey, mode));       // how people come in (decision 401); a form without the field leaves it alone
        // the file part (decision 407): two whole numbers; empty takes the setting back to its default
        if (options.Files is not null)
        {
            changes.Add(NumberChange(FileRules.MaxMbKey, form.Get("files_max")));
            changes.Add(NumberChange(FileRules.QuotaMbKey, form.Get("files_quota")));
        }
        var result = await c.Run(save, new SaveSettingsInput(changes));
        if (result.Ok) return PageResult.Redirect("/settings/installation", "settings.saved");
        // the rule refuses a line that is no address or network (or too many lines): it stands at the field in words, as the 0.x card showed it
        var error = result.Error!;
        if (error.Fields is { Count: > 0 } wrong)
        {
            var fields = new Dictionary<string, string>();
            if (wrong.ContainsKey(ProxyTrust.SettingKey)) fields["proxies"] = "install.proxies_bad";
            if (wrong.ContainsKey(Zones.Key)) fields[Zones.Key] = "install.zone_bad";
            if (wrong.ContainsKey(SettingRules.DefaultLanguageKey)) fields["lang"] = "install.lang_bad";
            if (wrong.ContainsKey(PasskeySite.SettingKey)) fields["site"] = "install.site_bad";
            if (wrong.ContainsKey(RegistrationPolicy.SettingKey)) fields[RegistrationPolicy.SettingKey] = "install.registration_bad";
            if (wrong.ContainsKey(FileRules.MaxMbKey)) fields["files_max"] = "install.files_bad";
            if (wrong.ContainsKey(FileRules.QuotaMbKey)) fields["files_quota"] = "install.files_bad";
            error = new Error(error.Kind, error.Code, error.Message, fields);
        }
        return PageResult.Again(error);
    }

    /// <summary>A whole number setting from a field: empty takes it back to its default, anything else goes to the rule (which refuses what is no number in range).</summary>
    private static SettingChange NumberChange(string key, string value) =>
        value.Trim() is { Length: 0 } ? SettingChange.Reset(key) : new SettingChange(key, int.TryParse(value.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "\"" + "x" + "\"");

    public override void Define(PageBody page)
    {
        page.Title("install.title").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        var fields = new List<IComponent>();
        if (proxies.IgnoredForwardedSeen) fields.Add(Notice.Warn("install.proxies_ignored"));       // a proxy sent forwarded headers while nothing is set: they were ignored
        else if (proxies.Unresolved) fields.Add(Notice.Warn("install.proxies_unresolved"));       // a host name is set and has not resolved (yet): its headers are ignored
        fields.AddRange(new IComponent[]
        {
            new FormControl("proxies", "install.proxies", Form, ControlKind.Multiline, start: _proxies).Hint("install.proxies_hint").Raw(),
            new FormControl("site", "install.site", Form, ControlKind.Text, 200, _site).Hint("install.site_hint").Raw(),
            new FormControl(Zones.Key, "install.zone", Form, ControlKind.Text, 40, _zone).Hint("install.zone_hint"),
            new FormSelect("lang", "install.lang", Form, [new Choice("", "install.lang_none"), .. texts.Languages.Select(l => new Choice(l, "lang." + l))], _lang).Hint("install.lang_hint"),
        });
        // how people come into the app (decision 401): only for an app that takes people in by itself
        if (registration.Enabled)
            fields.Add(new ChoiceTiles(RegistrationPolicy.SettingKey, "install.registration", Form,
                [new("invite", "install.registration.invite", "install.registration.invite_line"), new("members", "install.registration.members", "install.registration.members_line"),
                 new("approval", "install.registration.approval", "install.registration.approval_line"), new("open", "install.registration.open", "install.registration.open_line")], _registration));
        // the space of the file part: the largest file and the space of a person, in MB (decision 407)
        if (options.Files is not null)
        {
            fields.Add(new FormControl("files_max", "install.files_max", Form, ControlKind.Number, 4, _filesMax).Range("1", FileRules.MaxMbLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)).Hint("install.files_max_hint"));
            fields.Add(new FormControl("files_quota", "install.files_quota", Form, ControlKind.Number, 7, _filesQuota).Range("1", FileRules.QuotaMbLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)).Hint("install.files_quota_hint"));
        }
        fields.Add(new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("form-actions"));
        page.Add(new Card(null, new ProblemNotice(Form.Problem), new Form("/settings/installation", [.. fields])));
    }
}

internal static class SettingsBack
{
    /// <summary>
    /// Since decision 859 the frame writes the way back of every page under the settings or the administration itself (to the list it belongs to, or to the parent area), so the page names none; kept so the pages that call it stay as they are.
    /// </summary>
    public static void Apply(PageBody page, ShellInfo? shell) { }
}
