using Base.Service;

namespace Base.Ui;

/// <summary>
/// The small script that tells the server the zone of the person's device (<c>&lt;b-zone&gt;</c>, Zone.js). Without script a server cannot know it, so a person whose zone is "as this device" sees the installation's zone until the script has run once (<see cref="Zones"/>).
/// The element names where to post (<c>/preferences</c>) and carries the session's token (SEC-04, the same value a form's hidden field holds); with script it posts the zone in the background when the browser's zone differs from the one the server
/// knows (<c>data-known</c>), once per tab and zone. No cookie, nothing in the address, and no form that could not be sent without script. The shell writes it on every page of a person on "as this device"; nothing shows.
/// </summary>
internal static class ZoneReporter
{
    private static readonly Attr DataKnown = Attr.Data("known"), DataAction = Attr.Data("action"), DataTokenName = Attr.Data("token-name"), DataToken = Attr.Data("token"), DataField = Attr.Data("field");

    public static void Write(ref Html h, Caller caller)
    {
        if (caller.Zone != Zones.Device) return;
        h.Use("c/Zone.js");
        h.Open(Tag.BZone); h.Flag(Attr.Hidden); h.Set(DataKnown, caller.DeviceZone ?? "");
        h.Set(DataAction, ShellFrame.PreferencesPath); h.Set(DataField, Zones.DeviceKey);
        if (h.FormToken is { } token) { h.Set(DataTokenName, RequestChecks.TokenField); h.Set(DataToken, token); }
        h.Close(Tag.BZone);
    }
}
