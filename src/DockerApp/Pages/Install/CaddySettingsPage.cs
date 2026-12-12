using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Settings;
using DockerApp.Caddy;
using static DockerApp.Databases.Answers;

namespace DockerApp.Install;

/// <summary>
/// The connection to Caddy for the addresses of installed apps (slice 5, decision 73; OPS-03: one setting, one place): where Caddy's door is (a setting, with its default) and the key of the connection of the kind "Installation" that the owner made in Caddy under "Apps".
/// The key is kept sealed and is never shown again; this page only says whether one is set. Setting or removing it asks for a fresh proof (AUTH-15): with it this app can ask Caddy to serve a name. Without a key an install works and says "no address".
/// </summary>
[Page("/settings/caddy", BasePermissions.Settings, MaxBody = 4096)]
public sealed class CaddySettingsPage(ReadCaddyConnection read, SaveInstallationSettings saveSettings, SaveCaddyKey saveKey, SettingRules rules) : Page
{
    private static readonly SettingField[] Fields = [SettingField.Text(CaddyClient.AddressKey, "install.caddy_address", 200, CaddyClient.DefaultAddress, "install.caddy_address_hint")];
    private CaddyConnection _connection = new(false, CaddyClient.DefaultAddress, new Dictionary<string, string>());

    public override async ValueTask Load(PageContext c)
    {
        var connection = await c.Run(read, default);
        if (!connection.Ok) { c.Fail(connection.Error!); return; }
        _connection = connection.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (form.Get("do") is "key" or "remove")
        {
            var result = await c.Run(saveKey, new CaddyKeyInput(form.Get("do") == "key" ? form.Get("key") : null, form.Get("do") == "remove"));
            return result.Ok ? PageResult.Redirect("/settings/caddy", form.Get("do") == "key" ? "install.key_saved" : "install.key_removed") : Failed(result.Error!);
        }
        var (input, error) = SettingsGroup.Read(form, Fields, rules, SettingScope.Instance);
        if (error is not null) return PageResult.Again(error);
        var saved = await c.Run(saveSettings, input!);
        return saved.Ok ? PageResult.Redirect("/settings/caddy", "settings.saved") : PageResult.Again(saved.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("install.caddy_title").Back("/settings").Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        page.Add(SettingsPill.Group("install.caddy_card", Fields, _connection.Stored, Form, "/settings/caddy"));
        page.Add(SettingsPill.Save());
        var actions = new El(Tag.Div, new Button("install.key_save", ButtonKind.Primary) { IconName = "check", Name = "do", Value = "key" }).Class("form-actions");
        if (_connection.KeySet) actions.Add(new Button("install.key_remove", ButtonKind.Danger) { Name = "do", Value = "remove" });
        page.Add(new Card("install.key_card",
            new Notice(_connection.KeySet ? "ok" : "info", new T(_connection.KeySet ? "install.key_set" : "install.key_unset")),
            new Form("/settings/caddy", new FormControl("key", "install.key_field", Form, ControlKind.Password, 200, "").Hint("install.key_hint").Hints("off"), actions)));
    }
}
