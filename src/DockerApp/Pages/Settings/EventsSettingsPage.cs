using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Events;

namespace DockerApp.Settings;

/// <summary>
/// The events of Docker (decision 75; OPS-03: the settings, one place): which kinds send a message to JulOS (a crash, an out-of-memory kill, a failing health check, a restart loop: all on by default), how long a repeat of the same thing in the same container
/// counts as one line (and sends no second message), and what a restart loop is (so many endings that nobody asked for within so many minutes). It also says plainly how many messages wait because JulOS has no door for them yet.
/// </summary>
[Page("/settings/events", BasePermissions.Settings, MaxBody = 4096)]
public sealed class EventsSettingsPage(ReadInstallationSettings read, ReadOutbox readOutbox, SaveInstallationSettings save, SettingRules rules) : Page
{
    private static readonly SettingField[] Fields =
    [
        SettingField.Switch(EventRules.PushCrashKey, "ev.set.crash", true, "ev.set.crash_hint"),
        SettingField.Switch(EventRules.PushOomKey, "ev.set.oom", true),
        SettingField.Switch(EventRules.PushUnhealthyKey, "ev.set.unhealthy", true),
        SettingField.Switch(EventRules.PushLoopKey, "ev.set.loop", true),
        SettingField.Number(EventRules.RepeatMinutesKey, "ev.set.repeat", 1, EventRules.MaxRepeat, EventRules.DefaultRepeat, "ev.set.repeat_hint"),
        SettingField.Number(EventRules.LoopRestartsKey, "ev.set.loop_n", EventRules.MinLoopRestarts, EventRules.MaxLoopRestarts, EventRules.DefaultLoopRestarts, "ev.set.loop_hint"),
        SettingField.Number(EventRules.LoopMinutesKey, "ev.set.loop_m", 1, EventRules.MaxLoopMinutes, EventRules.DefaultLoopMinutes),
    ];
    private IReadOnlyDictionary<string, string> _stored = new Dictionary<string, string>();
    private OutboxState _outbox = new(0, null, false);

    public override async ValueTask Load(PageContext c)
    {
        var settings = await c.Run(read, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        _stored = settings.Value;
        var waiting = await c.Run(readOutbox, default);
        if (!waiting.Ok) { c.Fail(waiting.Error!); return; }
        _outbox = waiting.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var (input, error) = SettingsGroup.Read(form, Fields, rules, SettingScope.Instance);
        if (error is not null) return PageResult.Again(error);
        var result = await c.Run(save, input!);
        return result.Ok ? PageResult.Redirect("/settings/events", "settings.saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("ev.settings.title").Layout("narrow stack");
        page.Back("/settings");
        page.Add(new SettingsGroup("ev.settings.card", Fields, _stored, Form, "/settings/events"));
        page.Add(new Notice(_outbox.SenderConnected ? "info" : "warn", _outbox.SenderConnected ? new Say("ev.outbox.connected", ("n", _outbox.Waiting.ToString(System.Globalization.CultureInfo.InvariantCulture))) : new Say("ev.outbox.waiting", ("n", _outbox.Waiting.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        page.Add(new El(Tag.P, new T("ev.settings.note")).Class("muted"));
    }
}
