using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Notifications;

/// <summary>
/// The card "Quiet hours" (decision 783, SHELL-05), the person's own: a switch, the two times as 24-hour text fields (<c>HH:MM</c>, never the browser's time control, which shows AM or PM by the device), the weekdays as seven toggle chips that share the row,
/// the line that says what still comes through (<see cref="QuietHours.UrgentKinds"/>), while notices wait the line "N notices wait until HH:MM" and the button. It is ONE form that posts to <c>/settings/notifications</c> and saves at once (decision 877);
/// without script it has a save button, leads back to <paramref name="next"/> and works, and every wrong field is shown at once (FORM-02). An app puts the card on its own notification settings; the page of the base shows it alone.
/// </summary>
public sealed class QuietHoursCard(FormState state, QuietHoursView view, string next) : IComponent
{
    public const string Address = "/settings/notifications";

    /// <summary>Where the form posts: the base's own address. The catalogue shows the card with an address of its own, so that trying it saves nothing.</summary>
    public string Action { get; init; } = Address;

    private static string WaitingKey(int n)
    {
        if (n == 1) return "quiet.waiting.one";
        return "quiet.waiting.other";
    }

    public void Write(ref Html h)
    {
        var s = view.Settings;
        var days = Enumerable.Range(1, 7).Where(s.Has).ToArray();
        var body = new List<IComponent>
        {
            new HiddenField("next", RequestChecks.LocalOrNull(next) ?? Address),
            new FormSwitch(QuietHours.OnKey, "quiet.switch", state, s.On, "quiet.switch_hint"),
            new FieldPair(
                new FormControl(QuietHours.FromKey, "quiet.from", state, ControlKind.Text, 5, QuietHours.Clock(s.From)).Clock(),
                new FormControl(QuietHours.ToKey, "quiet.to", state, ControlKind.Text, 5, QuietHours.Clock(s.To)).Clock()),
            new El(Tag.P, view.ZoneName is { } zone ? (IComponent)new Say("quiet.zone", ("zone", zone.Replace('_', ' '))) : new T("quiet.zone_unknown")).Class("field-hint"),
            new WeekdayChips(QuietHours.DaysKey, "quiet.days_group", days) { State = state, FieldLabelKey = "quiet.days", Plain = true },
            new Notice(NoticeKind.Info, new T("quiet.urgent")) { IconName = Ic.Shield },
        };
        if (view.Waiting > 0 && view.WaitingUntil is { } until) body.Add(new Notice(NoticeKind.Warn, new Say(WaitingKey(view.Waiting), ("n", view.Waiting.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("time", until))) { IconName = Ic.Clock });
        // saves at once (decision 877); the catalogue's own address saves nothing, so there it keeps its button
        if (Action != Address) body.Add(new El(Tag.Div, Button.Primary("common.save")).Class("form-actions"));
        new Card("quiet.title", new Form(Action, [.. body]) { Autosave = Action == Address }).Write(ref h);
    }
}

/// <summary>
/// The notification settings of the person (decision 783): the card <see cref="QuietHoursCard"/> alone, and the address it posts to. Any signed-in person may change their own settings; a wrong field leads back with every error in words at once, a save leads back to
/// <c>next</c> (a path of this server, else this page) with the hint "saved".
/// </summary>
[Page(QuietHoursCard.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class NotificationSettingsPage(ReadQuietHours read, SaveQuietHours save, ShellInfo? shell = null) : Page
{
    private QuietHoursView _view = new(QuietSettings.Default, 0, null);

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var days = form.GetAll(QuietHours.DaysKey).Select(d => int.TryParse(d, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0).ToList();
        var result = await c.Run(save, new SaveQuietHoursInput(form.Get(QuietHours.OnKey) == "1", form.Get(QuietHours.FromKey), form.Get(QuietHours.ToKey), days));
        return result.Ok ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? QuietHoursCard.Address, "settings.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("notif.title").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        page.Add(new QuietHoursCard(Form, _view, Form.Value("next", QuietHoursCard.Address)));
    }
}
