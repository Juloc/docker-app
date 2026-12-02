using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Pages;
using Base.Web.Settings;

namespace DockerApp.Items;

/// <summary>
/// The settings of the start app: the base's appearance card (light or dark, the colour of their own, the language: it posts to the base's own address and leads back here with a hint) and the one setting of the list, the card of
/// this app, and the person's own switch for the AI (<see cref="AiCard"/>, which posts to the base's address and leads back here). The account, the devices, the people and the installation are pages of the base (step 6a of 1.0). Any signed-in person may change their own settings, whatever the role.
/// </summary>
[Page("/settings", Permissions.Session, MaxBody = 4096)]
public sealed class SettingsPage(ReadListSettings readList, ReadAiState readAi, SaveSettings save) : Page
{
    private bool _hideDone;
    private AiState _ai = new(false, false, 0, 0);
    private Caller _caller = null!;

    public override async ValueTask Load(PageContext c)
    {
        _caller = c.Caller!;
        var result = await c.Run(readList, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _hideDone = result.Value;
        var ai = await c.Run(readAi, default);
        if (!ai.Ok) { c.Fail(ai.Error!); return; }
        _ai = ai.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(save, new SaveSettingsInput([SettingChange.Flag("items.hideDone", form.Get("hideDone") == "1")]));
        return result.Ok ? PageResult.Redirect("/settings", "hint.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("columns");
        page.Add(AppearanceCard.For(_caller, Form, "/settings"));
        page.Add(new AiCard(Form, _ai, "/settings"));
        page.Add(new Card("settings.list",
            new Form("/settings",
                new FormSwitch("hideDone", "items.hide_done", Form, _hideDone, "settings.hide_done_hint"),
                new El(Tag.Div, new Button("common.save")).Class("form-actions"))));
    }
}
