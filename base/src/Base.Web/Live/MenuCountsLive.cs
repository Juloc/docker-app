using Base.Service;
using Base.Ui;
using Base.Web.Notifications;

namespace Base.Web;

/// <summary>
/// Tells the open pages that the numbers of the menu changed (decision 1040): call <see cref="Changed()"/> or <see cref="Changed(Guid)"/> after the write that changed what <see cref="IMenuBadges"/> answers. The pages of the people concerned
/// take the new numbers into their menu without a reload. The event <c>menu</c> on the person's own topic carries nothing, neither a number nor a path, because the channel does not know what a person may see: every page asks the base's part
/// <see cref="NotifyHost.MenuAt"/>, which answers for the caller alone. Calls close together become one event (<see cref="Window"/>), so a loop of writes neither floods the streams nor pushes other events out of them. In this process only,
/// like the live channel. A singleton of the base: take it in a service or a worker.
/// </summary>
public sealed class MenuCountsLive(LiveHub live, TimeProvider time)
{
    public const string EventName = "menu";

    /// <summary>How long the calls are gathered before the event goes out.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromMilliseconds(100);

    private readonly object _gate = new();
    private readonly HashSet<Guid> _people = [];
    private bool _everyone, _waiting;

    /// <summary>The numbers changed for everyone who has a page open.</summary>
    public void Changed()
    {
        lock (_gate) { _everyone = true; Start(); }
    }

    /// <summary>The numbers changed for this person alone.</summary>
    public void Changed(Guid person)
    {
        lock (_gate) { _people.Add(person); Start(); }
    }

    private void Start()
    {
        if (_waiting) return;
        _waiting = true;
        _ = SendAsync();
    }

    private async Task SendAsync()
    {
        await Task.Delay(Window, time).ConfigureAwait(false);
        string[] topics;
        lock (_gate)
        {
            topics = _everyone ? live.TopicsStartingWith(Notifier.Topic(Guid.Empty)[..^32]) : [.. _people.Select(Notifier.Topic)];
            _people.Clear();
            _everyone = _waiting = false;
        }
        foreach (var topic in topics) live.Publish(topic, EventName);
    }
}

/// <summary>The badges of the menu for the caller alone, which <c>b-notify</c> asks for after the event <c>menu</c> (decision 1040). The counts come from the app's memory (<see cref="IMenuBadges"/>): no database is asked for them.</summary>
[Part(NotifyHost.MenuAt, Permissions.Session)]
internal sealed class MenuCountsPart(ShellInfo info) : Part
{
    private PageContext? _page;

    public override string? TitleKey => "shell.nav";

    public override ValueTask Load(PageContext c)
    {
        if (c.Caller is null) c.Fail(Base.Core.Error.NotFound());
        _page = c;
        return ValueTask.CompletedTask;
    }

    public override IComponent Define() => new MenuBadgeSnapshot(info, _page!.Caller!, _page.Allows);
}
