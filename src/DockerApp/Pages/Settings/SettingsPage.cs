using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace DockerApp.Settings;

/// <summary>The settings of the app: the base's appearance card (light or dark, colour, language). The account, the people, the installation and the sign-in through the centre are pages of the base. Any signed-in person may change their own.</summary>
[Page("/settings", Permissions.Session, MaxBody = 4096)]
public sealed class SettingsPage : Page
{
    private Caller _caller = null!;

    public override ValueTask Load(PageContext c)
    {
        _caller = c.Caller!;
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("columns");
        page.Add(AppearanceCard.For(_caller, Form, "/settings"));
    }
}
