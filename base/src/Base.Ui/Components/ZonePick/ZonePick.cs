using Base.Service;

namespace Base.Ui;

/// <summary>
/// The time zone field of the welcome step (decision 802): a select of the short list of zones (<see cref="Zones.Offered"/>) with the zone the browser says it is in, found by the small script (<c>&lt;b-zonepick&gt;</c>, ZonePick.js) and chosen for the person with the line
/// "Europe/Berlin detected. You can change it." under it. Without script nothing is detected: the select starts at <paramref name="start"/> (the installation's zone, UTC until set) and the line asks for a choice. The server takes any zone it knows (<see cref="Zones.IsKnown"/>), so a
/// detected zone that is not in the short list is added to the select by the script and is valid. A zone that was posted and is not in the list is added here, so going back to the step keeps it.
/// </summary>
public sealed class ZonePick(string name, FormState state, string start) : IComponent
{
    private static readonly Attr DataFound = Attr.Data("found"), DataKept = Attr.Data("kept");

    /// <summary>The person chose this zone before (they came back to the step): the script leaves it as it is.</summary>
    public bool Kept { get; init; }

    public void Write(ref Html h)
    {
        var chosen = state.ValueIn(h.FormId, name, start);
        List<Choice> choices = [.. Zones.Offered.Select(z => new Choice(z, "settings.zone", Text: z.Replace('_', ' ')))];
        if (chosen.Length > 0 && Zones.IsKnown(chosen) && !Zones.Offered.Contains(chosen)) choices.Add(new Choice(chosen, "settings.zone", Text: chosen.Replace('_', ' ')));
        h.Use("c/ZonePick.js");
        h.Open(Tag.BZonePick); h.AttrT(DataFound, "zonepick.found", ("zone", "{zone}")); if (Kept) h.Set(DataKept, "1");
        new FormSelect(name, "zonepick.label", state, [.. choices], start).Hint("zonepick.hint").Write(ref h);
        h.Close(Tag.BZonePick);
    }
}
