using System.Globalization;
using System.Net;
using System.Text;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// The time zone picker (<c>&lt;b-zonechoice&gt;</c>, decision 985): every zone of the system, each once, in the groups "your device", Europe, North America, South America, Asia, Africa, Australia and Oceania. The page holds a plain select with
/// these groups, so it works without script; with script a field that shows flag, city, offset and the time there opens a list with a search (under the field, on a phone a sheet from below), chosen with a tap or the arrow keys and Enter. It comes in two
/// forms: A (two lines a zone, the default) and B (compact, one line), said once with <c>PartForms(Zone: PartForm.B)</c> or per part. The value posted is the zone's IANA name (or <see cref="Zones.Device"/>).
/// </summary>
public sealed class ZoneChoice(string name, string labelKey, FormState state, string start) : IComponent
{
    public string? HintKey { get; init; }

    /// <summary>Offers "as this device" (<see cref="Zones.Device"/>) as the first row.</summary>
    public bool WithDevice { get; init; }

    /// <summary>The words of "as at the hub" (decision 1138): then it is the first row, posted as <see cref="ColorChoice.Hub"/>.</summary>
    public string? HubText { get; init; }

    /// <summary>The zone the person's device told, when known: what the row "as this device" shows.</summary>
    public string? DeviceZone { get; init; }

    /// <summary>The form: <c>A</c> two lines a zone, <c>B</c> compact; <c>App</c> (the default) takes <see cref="Look.Forms"/>.</summary>
    public PartForm Form { get; init; }

    private static readonly Attr DataCountry = Attr.Data("c"), DataOffset = Attr.Data("o"), DataDevice = Attr.Data("d"), DataIcons = Attr.Data("icons"),
        DataSearch = Attr.Data("search"), DataPlaceholder = Attr.Data("placeholder"), DataNothing = Attr.Data("nothing"), DataDeviceGroup = Attr.Data("device"), DataList = Attr.Data("list");

    private static readonly (Zones.Group Part, string Key)[] Groups =
    [
        (Zones.Group.Europe, "zonechoice.group.europe"), (Zones.Group.NorthAmerica, "zonechoice.group.north_america"), (Zones.Group.SouthAmerica, "zonechoice.group.south_america"),
        (Zones.Group.Asia, "zonechoice.group.asia"), (Zones.Group.Africa, "zonechoice.group.africa"), (Zones.Group.Oceania, "zonechoice.group.oceania"),
    ];

    private readonly record struct Row(string Value, string City, string Country, int Minutes);

    public void Write(ref Html h)
    {
        h.Use("c/ZoneChoice.css"); h.Use("c/ZoneChoice.js"); h.Use("zone-flags.css");
        var id = "f-" + name;
        var error = state.Error(name);
        var chosen = state.ValueIn(h.FormId, name, start);
        var now = h.Context.Now;

        var device = WithDevice && DeviceZone is { Length: > 0 } told && Zones.IsKnown(told) ? told : null;
        var deviceRow = device is null ? default : RowOf(h.Texts, device, Zones.All.FirstOrDefault(e => e.Id == device).Country ?? "", now);
        var listed = Zones.All;
        // a stored name the list does not have (an older name of a zone) stays chosen: it stands with the device
        var extra = chosen.Length > 0 && chosen != Zones.Device && chosen != "UTC" && Zones.IsKnown(chosen) && !listed.Any(e => e.Id == chosen) ? chosen : null;

        h.Open(Tag.BZoneChoice); h.Class(PartForms.Of(Form, h.Forms.Zone) == PartForm.B ? "slim"u8 : "full"u8);
        h.Set(DataIcons, h.Icons.File);
        h.AttrT(DataSearch, "zonechoice.search"); h.AttrT(DataPlaceholder, "zonechoice.placeholder"); h.AttrT(DataNothing, "zonechoice.nothing");
        h.AttrT(DataDeviceGroup, "zonechoice.group.device"); h.AttrT(DataList, labelKey);
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Label); h.Set(Attr.Id, id + "-label"); h.Set(Attr.For, id); h.T(labelKey); h.Close(Tag.Label);

        // the field with script: a button that looks like a row of the list (the stylesheet shows it only where scripts run)
        h.Open(Tag.Button); h.Class("zfield"u8); h.Class("zrow"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaHasPopup, "listbox"); h.Set(Attr.Of("aria-expanded"), "false");
        h.Set(Attr.AriaLabelledBy, id + "-label " + id + "-value");
        FieldFrame.Described(ref h, id, HintKey, error);
        h.Open(Tag.Span); h.Class("zval"u8); h.Set(Attr.Id, id + "-value");
        if (chosen == ColorChoice.Hub && HubText is not null) Value(ref h, new Row(ColorChoice.Hub, HubText, "", 0), false, false);
        else if (chosen == Zones.Device && WithDevice) Value(ref h, deviceRow, device is not null, true);
        else if (Zones.IsKnown(chosen)) Value(ref h, RowOf(h.Texts, chosen, listed.FirstOrDefault(e => e.Id == chosen).Country ?? "", now), true, false);
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down, "zchev");
        h.Close(Tag.Button);

        h.Open(Tag.Select); h.Class("select"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name);
        if (error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
        FieldFrame.Described(ref h, id, HintKey, error);

        OpenGroup(ref h, "zonechoice.group.device");
        if (HubText is not null)
        {
            h.Open(Tag.Option); h.Set(Attr.Value, ColorChoice.Hub); if (chosen == ColorChoice.Hub) h.Flag(Attr.Selected);
            h.Text(HubText);
            h.Close(Tag.Option);
        }
        if (WithDevice)
        {
            h.Open(Tag.Option); h.Set(Attr.Value, Zones.Device); if (chosen == Zones.Device) h.Flag(Attr.Selected);
            if (device is not null)
            {
                h.Set(DataCountry, deviceRow.Country.ToLowerInvariant()); h.Set(DataOffset, deviceRow.Minutes.ToString(CultureInfo.InvariantCulture));
                h.Set(DataDevice, deviceRow.City);
            }
            h.T("settings.zone_device");
            h.Close(Tag.Option);
        }
        Option(ref h, new Row("UTC", "UTC", "", 0), chosen);
        if (extra is not null) Option(ref h, RowOf(h.Texts, extra, "", now), chosen);
        h.Close(Tag.Optgroup);

        foreach (var (part, key) in Groups)
        {
            var rows = new List<Row>();
            foreach (var e in listed) if (e.Part == part) rows.Add(RowOf(h.Texts, e.Id, e.Country, now));
            if (rows.Count == 0) continue;
            rows.Sort(static (a, b) => string.CompareOrdinal(Fold(a.City), Fold(b.City)));
            OpenGroup(ref h, key);
            foreach (var row in rows) Option(ref h, row, chosen);
            h.Close(Tag.Optgroup);
        }
        h.Close(Tag.Select);
        FieldFrame.End(ref h, id, HintKey, error);
        h.Close(Tag.BZoneChoice);
    }

    private static void OpenGroup(ref Html h, string key) { h.Open(Tag.Optgroup); h.AttrT(Attr.Label, key); }

    private static void Option(ref Html h, Row row, string chosen)
    {
        h.Open(Tag.Option); h.Set(Attr.Value, row.Value); if (row.Value == chosen) h.Flag(Attr.Selected);
        if (row.Country.Length > 0) h.Set(DataCountry, row.Country.ToLowerInvariant());
        h.Set(DataOffset, row.Minutes.ToString(CultureInfo.InvariantCulture));
        h.Text(row.City); h.Text(" (" + Offset(row.Minutes) + ")");
        h.Close(Tag.Option);
    }

    /// <summary>What the field shows: flag, the city (or "as this device"), the offset and the time there now.</summary>
    private static void Value(ref Html h, Row row, bool known, bool asDevice)
    {
        h.Open(Tag.Span); h.Class("zflag"u8);
        if (known && row.Country.Length > 0) h.Class("zf-" + row.Country.ToLowerInvariant()); else h.Class("zf-none"u8);
        h.Set(Attr.AriaHidden, "true");
        if (!known || row.Country.Length == 0) Icon.WriteSmall(ref h, Ic.Globe);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("znm"u8);
        h.Open(Tag.B); if (asDevice) h.T("settings.zone_device"); else h.Text(row.City); h.Close(Tag.B);
        if (known) { h.Open(Tag.Span); h.Text(asDevice ? row.City + " \u00b7 " + Offset(row.Minutes) : Offset(row.Minutes)); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        if (known)
        {
            h.Open(Tag.Span); h.Class("zclk"u8);
            h.Text(h.Context.Now.ToOffset(TimeSpan.FromMinutes(row.Minutes)).ToString("HH:mm", CultureInfo.InvariantCulture));
            h.Close(Tag.Span);
        }
    }

    private static Row RowOf(TextSet texts, string id, string country, DateTimeOffset now) =>
        new(id, CityOf(texts, id), country, Zones.TryFind(id, out var zone) ? (int)zone.GetUtcOffset(now).TotalMinutes : 0);

    /// <summary>The offset of a zone as it is written: <c>UTC±0</c>, <c>UTC+1</c>, <c>UTC−3</c>, <c>UTC+5:30</c>.</summary>
    internal static string Offset(int minutes)
    {
        if (minutes == 0) return "UTC\u00b10";
        var abs = Math.Abs(minutes);
        return string.Create(CultureInfo.InvariantCulture, $"UTC{(minutes < 0 ? "\u2212" : "+")}{abs / 60}") + (abs % 60 == 0 ? "" : ":" + (abs % 60).ToString("00", CultureInfo.InvariantCulture));
    }

    /// <summary>The city of a zone: the text <c>zonecity.area.city</c> where the name differs from the zone's own, else the last part of the name (with the region of a three-part name, except Argentina's).</summary>
    public static string CityOf(TextSet texts, string id)
    {
        var key = "zonecity." + id.Replace('/', '.').ToLowerInvariant();
        if (texts.Has(key)) return WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.Get(key)));
        var parts = id.Split('/');
        var city = parts[^1].Replace('_', ' ');
        return parts.Length == 3 && parts[1] != "Argentina" ? city + ", " + parts[1].Replace('_', ' ') : city;
    }

    // the order of the list: letters with a mark stand with their plain letter (the server has no culture data)
    private static string Fold(string city)
    {
        var b = new StringBuilder(city.Length);
        foreach (var c in city)
            b.Append(c switch { 'ä' or 'á' or 'ã' or 'â' or 'ă' => 'a', 'ö' or 'ó' or 'õ' or 'ô' => 'o', 'ü' or 'ú' => 'u', 'é' or 'è' or 'ê' => 'e', 'í' => 'i', 'ș' => 's', _ => char.ToLowerInvariant(c) });
        return b.ToString().Replace("ç", "c");
    }
}
