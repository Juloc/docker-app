using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Door;

/// <summary>
/// What the small forms of the person menu post: light or dark (<c>scheme</c>), the switch of the keyboard shortcuts (<c>page_keys</c>), the language (<c>lang</c>) and, from the small script <c>&lt;b-zone&gt;</c>, the zone of the person's device (<c>zone_device</c>). It writes the person's own setting through <see cref="SaveSettings"/> and leads back to the page
/// the person came from (<c>next</c>, a path of this server, else the start): the page then renders in the new language and light from its first byte. It has no page of its own, so a get answers 405.
/// </summary>
[Page("/preferences", Permissions.Session, PostOnly = true, MaxBody = DoorPage.MaxBody)]
internal sealed class PreferencesPage(SaveSettings save) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var changes = new List<SettingChange>();
        if (form.Get("scheme") is { Length: > 0 } scheme) changes.Add(SettingChange.Text("scheme", scheme));
        if (form.Get("lang") is { Length: > 0 } lang) changes.Add(SettingChange.Text("lang", lang));
        if (form.Get(Zones.DeviceKey) is { Length: > 0 } device) changes.Add(SettingChange.Text(Zones.DeviceKey, device));       // from <b-zone>: the zone of the person's device, which a server cannot know without script
        // an unticked box sends nothing, so the form says that it is the switch of the keys (decision 950)
        if (form.Get(PageKeys.Setting + "_form") == "1") changes.Add(SettingChange.Flag(PageKeys.Setting, form.Get(PageKeys.Setting) == "1"));
        var back = RequestChecks.LocalOrNull(form.Get("next")) ?? "/";
        if (changes.Count == 0) return PageResult.Redirect(back);
        var result = await c.Run(save, new SaveSettingsInput(changes));
        // a value the rule refuses is a forged form (the menu offers only good ones): the same short error as any other bad request
        return result.Ok ? PageResult.Redirect(back) : PageResult.Fail(result.Error!);
    }
}
