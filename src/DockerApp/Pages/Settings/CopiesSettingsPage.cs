using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Copies;

namespace DockerApp.Settings;

/// <summary>
/// How long the copies are kept (decision 62: seven days; OPS-03: one setting, one place). For whoever may change the installation's settings. The rule of the setting (1 to 90 days) is the check; a wrong number stands at its field.
/// </summary>
[Page("/settings/copies", BasePermissions.Settings, MaxBody = 4096)]
public sealed class CopiesSettingsPage(ReadInstallationSettings read, SaveInstallationSettings save, SettingRules rules) : Page
{
    private static readonly SettingField[] Fields = [SettingField.Number(CopyRules.KeepDaysKey, "copies.keep_days", CopyRules.MinKeepDays, CopyRules.MaxKeepDays, CopyRules.DefaultKeepDays, "copies.keep_days_hint")];
    private IReadOnlyDictionary<string, string> _stored = new Dictionary<string, string>();

    public override async ValueTask Load(PageContext c)
    {
        var settings = await c.Run(read, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        _stored = settings.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var (input, error) = SettingsGroup.Read(form, Fields, rules, SettingScope.Instance);
        if (error is not null) return PageResult.Again(error);
        var result = await c.Run(save, input!);
        return result.Ok ? PageResult.Redirect("/settings/copies", "settings.saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("copies.settings.title").Back("/settings").Layout("narrow stack");
        page.Add(SettingsPill.Group("copies.settings.card", Fields, _stored, Form, "/settings/copies"));
        page.Add(new Card(null, new Muted("copies.partial_hint")));
        page.Add(SettingsPill.Save());
    }
}
