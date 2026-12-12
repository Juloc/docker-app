using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace DockerApp.Settings;

/// <summary>
/// The list of the settings sections (decision 117, F25): the same entries as the wide side menu (the base's <c>SettingsAreas</c>), so a phone, which has no side menu, can reach every one; each section's back arrow leads here.
/// On a wide screen the base hides the list (the side menu has it); this page shows it there too, because the back arrow of a section leads here. Whoever may not change the installation's settings goes to the account.
/// </summary>
[Page("/settings", Permissions.Session, MaxBody = 4096)]
public sealed class SettingsPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (!c.Allows(BasePermissions.Settings)) c.Redirect("/account");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("narrow dk-settings");
        // the app's own first settings page (the foot place) is no "area" of the base's list: it stands first, as in the wide side menu
        page.Add(new El(Tag.Nav, new El(Tag.A,
            new El(Tag.Span, new Icon("sliders")).Class("area-mark"), new El(Tag.Span, new El(Tag.B, new T("upd.settings.title"))).Class("area-text"), new Icon("right")).Class("area-item").Set(Attr.Href, "/settings/updates")).Class("area-list"));
        page.Add(new SettingsAreas());
    }
}
