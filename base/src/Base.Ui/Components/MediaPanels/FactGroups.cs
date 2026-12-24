namespace Base.Ui;

/// <summary>One group of facts that belong together ("Published", "Languages", "Made by"): its icon, its name and its lines. The first line is the one a person looks for, the others say more. A group without a line is not written.</summary>
public sealed record FactGroup(string Icon, string TitleKey, params (string KeyText, IComponent Value)[] Lines);

/// <summary>How <see cref="FactGroups"/> stand: <see cref="Tiles"/> a raised card for each group with a large icon and its first fact large, beside each other over the whole width; <see cref="Sheet"/> one raised card with the groups under each other (two or more columns where the card is
/// wide), for a narrow column beside other parts.</summary>
public enum FactGroupsLook { Tiles, Sheet }

/// <summary>The facts of a thing in groups a person takes in at a glance, instead of one thin line of labels: when, where from, who, how good. Words of the page; a value may be a part (flags, a link, a star with its number).</summary>
public sealed class FactGroups(params FactGroup[] groups) : IComponent
{
    public FactGroupsLook Look { get; init; }

    public void Write(ref Html h)
    {
        if (groups.All(g => g.Lines.Length == 0)) return;
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("fact-groups"u8); h.Class(Look == FactGroupsLook.Tiles ? "as-tiles"u8 : "as-sheet"u8);
        foreach (var g in groups)
        {
            if (g.Lines.Length == 0) continue;
            h.Open(Tag.Section); h.Class("fact-group"u8);
            h.Open(Tag.H3); h.Open(Tag.Span); h.Class("fact-icon"u8); h.Set(Attr.AriaHidden, "true"); if (Look == FactGroupsLook.Tiles) Icon.Write(ref h, g.Icon); else Icon.WriteSmall(ref h, g.Icon); h.Close(Tag.Span); h.Open(Tag.Span); h.T(g.TitleKey); h.Close(Tag.Span); h.Close(Tag.H3);
            h.Open(Tag.Dl);
            foreach (var (key, value) in g.Lines) { h.Open(Tag.Div); h.Open(Tag.Dt); h.T(key); h.Close(Tag.Dt); h.Open(Tag.Dd); value.Write(ref h); h.Close(Tag.Dd); h.Close(Tag.Div); }
            h.Close(Tag.Dl);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }
}
