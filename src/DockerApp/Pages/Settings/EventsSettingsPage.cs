using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Base.Web.Settings;
using DockerApp.Events;

namespace DockerApp.Settings;

/// <summary>
/// The events of Docker (decision 75; OPS-03: the settings, one place): which kinds send a message to JulOS (a crash, an out-of-memory kill, a failing health check, a restart loop, a failed update, a nearly full disk: all on by default), how long a repeat of the same thing in the same container
/// counts as one line (and sends no second message), and what a restart loop is (so many endings that nobody asked for within so many minutes). It also says plainly how many messages wait because JulOS has no door for them yet.
/// </summary>
[Page("/settings/events", BasePermissions.Settings, MaxBody = 4096)]
public sealed class EventsSettingsPage(ReadInstallationSettings read, Base.Web.ReadHubMessages readMessages, SaveInstallationSettings save, SettingRules rules) : Page
{
    private static readonly SettingField[] Fields =
    [
        SettingField.Switch(EventRules.PushCrashKey, "ev.set.crash", true, "ev.set.crash_hint"),
        SettingField.Switch(EventRules.PushOomKey, "ev.set.oom", true),
        SettingField.Switch(EventRules.PushUnhealthyKey, "ev.set.unhealthy", true),
        SettingField.Switch(EventRules.PushLoopKey, "ev.set.loop", true),
        SettingField.Switch(EventRules.PushUpdateKey, "ev.set.update", true),
        SettingField.Switch(EventRules.PushDiskKey, "ev.set.disk", true, "ev.set.disk_hint"),
        SettingField.Number(EventRules.RepeatMinutesKey, "ev.set.repeat", 1, EventRules.MaxRepeat, EventRules.DefaultRepeat, "ev.set.repeat_hint"),
        SettingField.Number(EventRules.LoopRestartsKey, "ev.set.loop_n", EventRules.MinLoopRestarts, EventRules.MaxLoopRestarts, EventRules.DefaultLoopRestarts, "ev.set.loop_hint"),
        SettingField.Number(EventRules.LoopMinutesKey, "ev.set.loop_m", 1, EventRules.MaxLoopMinutes, EventRules.DefaultLoopMinutes),
    ];
    private IReadOnlyDictionary<string, string> _stored = new Dictionary<string, string>();
    private Base.Web.HubMessagesState _messages = new(false, 0, null);

    public override async ValueTask Load(PageContext c)
    {
        var settings = await c.Run(read, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        _stored = settings.Value;
        var messages = await c.Run(readMessages, default);
        if (!messages.Ok) { c.Fail(messages.Error!); return; }
        _messages = messages.Value;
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
        page.Title("ev.settings.title").Back("/settings").Layout("narrow stack");
        page.Add(SettingsPill.Group("ev.settings.card", Fields, _stored, Form, "/settings/events"));
        page.Add(SettingsPill.Save());
        var waiting = _messages.Waiting.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // what waits, in one card with its notes as hints (D1: no loose text under a card)
        var card = new List<IComponent> { new Notice(_messages.Connected && _messages.LastCode is null ? "info" : "warn", new Say(_messages.Connected ? "ev.hub.connected" : "ev.hub.off", ("n", waiting))) };
        if (_messages.LastCode is { } code) card.Add(new El(Tag.P, new Say("ev.hub.last", ("code", code))).Class("field-hint"));
        card.Add(new El(Tag.P, new T("ev.settings.note")).Class("field-hint"));
        page.Add(new Card("ev.hub.card", [.. card]));
    }
}
