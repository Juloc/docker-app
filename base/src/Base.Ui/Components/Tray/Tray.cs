using System.Globalization;

namespace Base.Ui;

/// <summary>One app's notices for the tray (the phone's status bar shows them as small icons).</summary>
public sealed record TrayApp(AppEntry App, int Count);

/// <summary>
/// What a status area shows, as plain data (decision 850): the desktop's tray at the right of the taskbar and a phone's status bar read the SAME record. <see cref="Notices"/> is the number of unread notices (0: write none),
/// <see cref="Apps"/> the notices per app (a phone shows each as a small icon with its count), <see cref="Status"/> a small status the host gives (a battery, a CPU load, a connection), <see cref="Remote"/> the name of the remote
/// session when one is open (a chip), <see cref="Zone"/> and <see cref="DeviceZone"/> the zones of the clock.
/// </summary>
public sealed record TrayData
{
    public int Notices { get; init; }

    public IReadOnlyList<TrayApp> Apps { get; init; } = [];

    public IComponent? Status { get; init; }

    public string? Remote { get; init; }

    /// <summary>Only for a fixed demo (the catalogue): the charge in percent the phone's status bar shows. A real device gives none: the script asks <c>navigator.getBattery</c> and shows nothing where the browser has no battery (decision 852).</summary>
    public int? Battery { get; init; }

    /// <summary>Only for a fixed demo: whether the connection mark shows "on" (true) or "off" (false). None: the script reads <c>navigator.onLine</c>.</summary>
    public bool? Online { get; init; }

    /// <summary>The charge this browser said on an earlier page (the cookie <see cref="Tray.BatteryCookie"/>): the server writes the mark with it from the first paint.</summary>
    internal (int Percent, bool Charging)? SeenBattery { get; init; }

    public string? Zone { get; init; }

    public string? DeviceZone { get; init; }

    /// <summary>The number the notice badge shows: the given total, else the sum of the notices of the apps.</summary>
    public int Total => TrayText.Total(Notices, Apps);
}

/// <summary>The pure words and numbers of the tray; no markup, so they are tested alone.</summary>
public static class TrayText
{
    public const int MaxBadge = 99;

    /// <summary>The number on a notice badge: nothing at 0 or less, the number up to 99, then <c>99+</c>.</summary>
    public static string Badge(int count) => count <= 0 ? "" : count > MaxBadge ? MaxBadge.ToString(CultureInfo.InvariantCulture) + "+" : count.ToString(CultureInfo.InvariantCulture);

    /// <summary>The total of the notices: the given number when it is set, else the sum of the apps' (never negative).</summary>
    public static int Total(int given, IReadOnlyList<TrayApp> apps) => given > 0 ? given : Math.Max(0, apps.Sum(a => Math.Max(0, a.Count)));

    /// <summary>The apps that have notices, the most first, at most <paramref name="max"/>; the rest are told by <see cref="More"/>.</summary>
    public static IReadOnlyList<TrayApp> Noisy(IReadOnlyList<TrayApp> apps, int max) => [.. apps.Where(a => a.Count > 0).OrderByDescending(a => a.Count).Take(max)];

    /// <summary>How many apps with notices did not fit in <paramref name="max"/> icons.</summary>
    public static int More(IReadOnlyList<TrayApp> apps, int max) => Math.Max(0, apps.Count(a => a.Count > 0) - max);

    /// <summary>The unread notices counted per app (a phone's status bar shows one small icon with its count for each): an entry belongs to the app whose name it carries (without case); read entries and names no app has are not counted; the apps stay in the order of the list.</summary>
    public static IReadOnlyList<TrayApp> PerApp(IEnumerable<NoticeEntry> entries, IReadOnlyList<AppEntry> apps)
    {
        var unread = entries.Where(e => !e.Read).GroupBy(e => e.App, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var list = new List<TrayApp>();
        foreach (var app in apps)
            if (unread.TryGetValue(app.Name, out var count) && list.TrueForAll(t => t.App.Name != app.Name)) list.Add(new TrayApp(app, count));
        return list;
    }

    /// <summary>A load or charge as a short word: <c>24 %</c> (rounded, kept between 0 and 100).</summary>
    public static string Percent(double value) => Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 100).ToString(CultureInfo.InvariantCulture) + " %";

    /// <summary>The time of day in a zone, 24 hours: <c>23:41</c>.</summary>
    public static string Time(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>
/// The status area (decision 850): at the right of the desktop's taskbar the status, the number of notices and the time over the date; the whole clock key opens the notices above the calendar (<paramref name="popover"/>).
/// With <see cref="Compact"/> it is the phone's status bar: the clock, the notice icons of the apps and the remote chip, no popover key. The time is a <c>b-clock</c>: the server writes it in the person's zone, the script
/// keeps it running (and sets it in the device's zone when the person has none).
/// </summary>
public sealed class Tray(TrayData data, string? popover = null) : IComponent
{
    public const int MaxAppIcons = 4;

    /// <summary>The phone's status bar: the time and date in one line, the apps with notices as small icons, the remote chip; the desktop's tray is the default.</summary>
    public bool Compact { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css"); h.Use("c/Tray.css");
        h.Open(Tag.Span); h.Class(Compact ? "tray compact"u8 : "tray"u8);
        if (!Compact && data.Status is { } status) { h.Open(Tag.Span); h.Class("tray-status"u8); status.Write(ref h); h.Close(Tag.Span); }
        if (data.Remote is { Length: > 0 } remote) { h.Open(Tag.Span); h.Class("tray-remote"u8); Icon.WriteSmall(ref h, Ic.Monitor); h.Open(Tag.Span); h.Text(remote); h.Close(Tag.Span); h.Close(Tag.Span); }
        if (Compact) { AppIcons(ref h); WriteSystem(ref h); }
        if (!Compact && popover is not null) { h.Open(Tag.Button); h.Class("tray-key"u8); h.Class("d-clockkey"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, popover); h.AttrT(Attr.AriaLabel, "desk.clock"); }
        else { h.Open(Tag.Span); h.Class("tray-key"u8); }
        h.Open(Tag.Span); h.Class("d-rel"u8); Bell.Count(ref h, data.Total, "d-cnt"u8); h.Close(Tag.Span);
        WriteClock(ref h, data);
        h.Close(!Compact && popover is not null ? Tag.Button : Tag.Span);
        // the thin bar at the right end of the taskbar shows the desktop (all windows to the taskbar, a second press brings them back, as on Windows; Desk.js); without the script of the desk it is only a mark
        if (!Compact) { h.Open(Tag.Button); h.Class("tray-div"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("act"), "desktop"); h.AttrT(Attr.AriaLabel, "desk.show_desktop"); h.AttrT(Attr.Title, "desk.show_desktop"); h.Close(Tag.Button); }
        h.Close(Tag.Span);
    }

    /// <summary>The clock (<c>b-clock</c>): the time over the date, in the person's zone, else the device's; the script keeps it running. The notices panel of a phone writes the same one, larger.</summary>
    internal static void WriteClock(ref Html h, TrayData data, string cls = "d-clock", bool longDate = false, bool seconds = false)
    {
        h.Use("c/Clock.js");
        h.Open(Tag.BClock); h.Class(cls); if (longDate) h.Set(Attr.Data("long"), "1"); if (seconds) h.Set(Attr.Data("seconds"), "1");
        if (data.Zone is { Length: > 0 } chosen && chosen != Base.Service.Zones.Device) h.Set(Attr.Data("zone"), chosen);
        else if (data.DeviceZone is { Length: > 0 } device) h.Set(Attr.Data("zone"), device);
        h.Open(Tag.B); h.Clock(h.Context.Now); h.Close(Tag.B);
        h.Open(Tag.Span); h.ShortDate(h.Context.Now); h.Close(Tag.Span);
        h.Close(Tag.BClock);
    }

    /// <summary>
    /// The right end of the phone's status bar (decision 852): a connection mark and a battery, both written as they stand at the first paint (decision 878). The page came from the server, so the connection is on until <c>Phone.js</c> hears otherwise. The
    /// battery is something only the browser knows: <c>Phone.js</c> puts it into the cookie <see cref="BatteryCookie"/>, and the mark is there from the next page on, never later on the same one; a device that tells nothing shows nothing.
    /// A fixed demo gives <see cref="TrayData.Battery"/> and <see cref="TrayData.Online"/>.
    /// </summary>
    private void WriteSystem(ref Html h)
    {
        h.Open(Tag.Span); h.Class("tray-sys"u8);
        if (data.Battery is { } battery) h.Set(Attr.Data("battery"), battery.ToString(CultureInfo.InvariantCulture));
        if (data.Online is { } online) h.Set(Attr.Data("online"), online ? "1" : "0");
        h.AttrT(Attr.Data("battery-label"), "tray.battery", ("n", "{n}"));
        h.AttrT(Attr.Data("online-label"), "tray.online");
        h.AttrT(Attr.Data("offline-label"), "tray.offline");
        h.Open(Tag.Span); h.Class("tray-net"u8); if (data.Online is false) h.Class("off"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, data.Online is false ? "tray.offline" : "tray.online"); Icon.WriteSmall(ref h, Ic.Wifi); h.Close(Tag.Span);
        var seen = data.Battery is { } demo ? (Percent: demo, Charging: false) : data.SeenBattery;
        h.Open(Tag.Span); h.Class("tray-batt"u8);
        if (seen is { } charge) { if (charge.Charging) h.Class("charging"u8); else if (charge.Percent <= 15) h.Class("low"u8); h.AttrT(Attr.AriaLabel, "tray.battery", ("n", charge.Percent.ToString(CultureInfo.InvariantCulture))); }
        else h.Set(Attr.Hidden, "");
        h.Set(Attr.Role, "img"); h.Open(Tag.I); if (seen is { } level) PercentClass.Write(ref h, level.Percent); h.Close(Tag.I); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The cookie <c>Phone.js</c> writes: the charge in percent, with <c>c</c> while it charges.</summary>
    internal const string BatteryCookie = "b_battery";

    /// <summary>The charge the cookie says, or null: anything but 0 to 100 (with an optional <c>c</c>) is nothing.</summary>
    internal static (int Percent, bool Charging)? ReadBattery(string? cookie)
    {
        if (cookie is not { Length: > 0 and <= 4 }) return null;
        var charging = cookie[^1] == 'c';
        return int.TryParse(charging ? cookie[..^1] : cookie, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) && percent <= 100 ? (percent, charging) : null;
    }

    /// <summary>The apps that have notices, as their small icons with the count (a phone's status bar).</summary>
    private void AppIcons(ref Html h)
    {
        var noisy = TrayText.Noisy(data.Apps, MaxAppIcons);
        if (noisy.Count == 0) return;
        h.Open(Tag.Span); h.Class("tray-apps"u8);
        foreach (var a in noisy)
        {
            h.Open(Tag.Span); h.Class("tray-app"u8); h.Set(Attr.Title, a.App.Name);
            new AppIcon(a.App).Write(ref h);
            h.Open(Tag.Span); h.Class("d-kn"u8); h.Text(TrayText.Badge(a.Count)); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        var more = TrayText.More(data.Apps, MaxAppIcons);
        if (more > 0) { h.Open(Tag.Span); h.Class("tray-more"u8); h.Text("+"); h.Number(more); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }
}
