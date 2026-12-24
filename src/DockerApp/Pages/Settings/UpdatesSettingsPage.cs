using Base.Accounts;
using Base.Service;
using Base.Ui;

namespace DockerApp.Settings;

/// <summary>
/// The settings of updates: the two switches of the release rule (decision 255), and the way to the update window, which is edited on the Updates page (owner's C5). Whoever may not change the installation's settings is led to the Updates page. The second
/// switch shows only while the first is on.
/// </summary>
[Page("/settings/updates", "docker.read", MaxBody = 4096)]
public sealed class UpdatesSettingsPage(ReadVersionSwitches read, SaveVersionSwitches save) : Page
{
    private DockerApp.Install.VersionSwitches _now = new();

    public override async ValueTask Load(PageContext c)
    {
        if (!c.Allows(BasePermissions.Settings)) { c.Redirect("/updates"); return; }
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _now = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(save, new VersionSwitchesInput(form.Get("need") == "1", form.Get("ai") == "1"));
        return result.Ok ? PageResult.Redirect("/settings/updates", "settings.saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("upd.settings.card").Back("/settings").Layout("narrow stack");
        page.Add(new Card("ver.card", new Form("/settings/updates",
            new FormSwitch("need", "ver.need_release", Form, _now.NeedRelease, "ver.need_release_hint"),
            new ShownWhen(Form, "need", ["1"], new FormSwitch("ai", "ver.ai_release", Form, _now.AiRelease, "ver.ai_release_hint")),
            new Button("common.save") { IconName = Ic.Check })));
        page.Add(new LinkButton("/updates?edit=window", "ver.window", ButtonKind.Tonal));
    }
}
