using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using DockerApp.Updates;

namespace DockerApp.Settings;

/// <summary>
/// The settings of updates: the update window (decision 260) and the two switches of the release rule (decision 255). Whoever may not change the installation's settings is led to the Updates page. The second
/// switch shows only while the first is on.
/// </summary>
[Page("/settings/updates", "docker.read", MaxBody = 4096)]
public sealed class UpdatesSettingsPage(ReadVersionSwitches read, SaveVersionSwitches save, ReadInstallationSettings readSettings, SaveInstallationSettings saveSettings, SettingRules rules) : Page
{
    public static readonly SettingField[] WindowFields =
    [
        SettingField.Switch(UpdateRules.WindowOnKey, "upd.set.on", false, "upd.set.on_hint"),
        SettingField.OneOf(UpdateRules.WindowDaysKey, "upd.set.days", [.. UpdateRules.DayWords.Select(w => new Choice(w, "upd.day." + w))], "all"),
        SettingField.Number(UpdateRules.WindowStartKey, "upd.set.start", 0, 23, UpdateRules.DefaultStart, "upd.set.start_hint"),
        SettingField.Number(UpdateRules.WindowHoursKey, "upd.set.hours", 1, UpdateRules.MaxHours, UpdateRules.DefaultHours, "upd.set.hours_hint"),
        SettingField.Number(UpdateRules.CheckHoursKey, "upd.set.check", 1, UpdateRules.MaxCheckHours, UpdateRules.DefaultCheckHours, "upd.set.check_hint"),
    ];

    private IReadOnlyDictionary<string, string> _stored = new Dictionary<string, string>();
    private DockerApp.Install.VersionSwitches _now = new();

    public override async ValueTask Load(PageContext c)
    {
        if (!c.Allows(BasePermissions.Settings)) { c.Redirect("/updates"); return; }
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _now = result.Value;
        var settings = await c.Run(readSettings, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        _stored = settings.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // the window's card has its own save, with the rules it had on the updates page
        if (c.Query("card") == "window")
        {
            await Load(c);
            var (input, error) = SettingsGroup.Read(form, WindowFields, rules, SettingScope.Instance);
            if (error is not null) return PageResult.Again(error);
            var saved = await c.Run(saveSettings, input!);
            return saved.Ok ? PageResult.Redirect("/settings/updates", "settings.saved") : PageResult.Again(saved.Error!);
        }
        var result = await c.Run(save, new VersionSwitchesInput(form.Get("need") == "1", form.Get("ai") == "1"));
        return result.Ok ? PageResult.Redirect("/settings/updates", "settings.saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("upd.settings.card").Back("/settings").Layout("narrow stack");
        page.Add(new SettingsGroup("upd.window", WindowFields, _stored, Form, "/settings/updates?card=window"));
        page.Add(new Card("ver.card", new Form("/settings/updates",
            new FormSwitch("need", "ver.need_release", Form, _now.NeedRelease, "ver.need_release_hint"),
            new ShownWhen(Form, "need", ["1"], new FormSwitch("ai", "ver.ai_release", Form, _now.AiRelease, "ver.ai_release_hint")),
            new Button("common.save") { IconName = Ic.Check })));
    }
}
