using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Updates;

namespace DockerApp.Settings;

/// <summary>
/// The update window (decision 60 and 74; OPS-03: the settings, one place): on or off, which days, from which hour and for how many hours (in the installation's time zone), and how often the registries are asked. Off by default: the first night of the update
/// window is the owner's choice. The rule of each setting is the check; a wrong value stands at its field.
/// </summary>
[Page("/settings/updates", BasePermissions.Settings, MaxBody = 4096)]
public sealed class UpdatesSettingsPage(ReadInstallationSettings read, SaveInstallationSettings save, SettingRules rules) : Page
{
    private static readonly SettingField[] Fields =
    [
        SettingField.Switch(UpdateRules.WindowOnKey, "upd.set.on", false, "upd.set.on_hint"),
        SettingField.OneOf(UpdateRules.WindowDaysKey, "upd.set.days", [.. UpdateRules.DayWords.Select(w => new Choice(w, "upd.day." + w))], "all"),
        SettingField.Number(UpdateRules.WindowStartKey, "upd.set.start", 0, 23, UpdateRules.DefaultStart, "upd.set.start_hint"),
        SettingField.Number(UpdateRules.WindowHoursKey, "upd.set.hours", 1, UpdateRules.MaxHours, UpdateRules.DefaultHours),
        SettingField.Number(UpdateRules.CheckHoursKey, "upd.set.check", 1, UpdateRules.MaxCheckHours, UpdateRules.DefaultCheckHours, "upd.set.check_hint"),
    ];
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
        return result.Ok ? PageResult.Redirect("/settings/updates", "settings.saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("upd.settings.title").Layout("narrow stack");
        page.Back("/settings");
        page.Add(new SettingsGroup("upd.settings.card", Fields, _stored, Form, "/settings/updates"));
        page.Add(new El(Tag.P, new T("upd.settings.core_note")).Class("muted"));
    }
}
