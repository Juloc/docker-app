using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Terminal;

namespace DockerApp.Settings;

/// <summary>
/// The limits of the terminals (decision 77, OPS-03: each setting has one place): how many may be open, how long one may stay without a key, how long one may live, and for how many days a recording is kept. For whoever may change the
/// installation's settings; the rule of each setting is the check, a wrong number stands at its field.
/// </summary>
[Page("/settings/terminal", BasePermissions.Settings, MaxBody = 4096)]
public sealed class TerminalSettingsPage(ReadInstallationSettings read, SaveInstallationSettings save, SettingRules rules) : Page
{
    private static readonly SettingField[] Fields =
    [
        SettingField.Number(TerminalRules.MaxSessionsKey, "term.max_sessions", TerminalRules.MinMaxSessions, TerminalRules.MaxMaxSessions, TerminalRules.DefaultMaxSessions, "term.max_sessions_hint"),
        SettingField.Number(TerminalRules.IdleMinutesKey, "term.idle_minutes", TerminalRules.MinIdleMinutes, TerminalRules.MaxIdleMinutes, TerminalRules.DefaultIdleMinutes, "term.idle_minutes_hint"),
        SettingField.Number(TerminalRules.MaxMinutesKey, "term.max_minutes", TerminalRules.MinMaxMinutes, TerminalRules.MaxMaxMinutes, TerminalRules.DefaultMaxMinutes, "term.max_minutes_hint"),
        SettingField.Number(TerminalRules.KeepDaysKey, "term.keep_days", TerminalRules.MinKeepDays, TerminalRules.MaxKeepDays, TerminalRules.DefaultKeepDays, "term.keep_days_hint"),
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
        return result.Ok ? PageResult.Redirect("/settings/terminal", "settings.saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("term.settings.title").Back("/settings").Layout("narrow stack");
        page.Add(SettingsPill.Group("term.settings.card", Fields, _stored, Form, "/settings/terminal"));
        page.Add(SettingsPill.Save());
    }
}
