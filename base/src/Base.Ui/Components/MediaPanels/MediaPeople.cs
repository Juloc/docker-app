namespace Base.Ui;

/// <summary>The people of one task of a work ("Cast", "Direction", "Music") under its name and icon.</summary>
public sealed record PeopleGroup(string TitleKey, string Icon, params MediaCredit[] People);

/// <summary>How <see cref="MediaPeople"/> look: <see cref="Faces"/> large round pictures for the first group (the cast) and beside it the other groups as calm lines (the owner's choice, 24 Dec); <see cref="Lines"/> a small picture and the words beside it, for one or two people in a narrow place.</summary>
public enum PeopleLook { Faces, Lines }

/// <summary>
/// The people of a work, large and in groups: who plays whom, who directed, wrote and composed. A person with a picture shows it, else their initials (the kit's <see cref="Avatar"/>); a person with an address is one link. With <see cref="OneRow"/> only as many as fit in one line are shown
/// (the look at the most important people on an overview, with a link to the whole list beside its heading).
/// </summary>
public sealed class MediaPeople(params PeopleGroup[] groups) : IComponent
{
    public PeopleLook Look { get; init; }

    /// <summary>One line of the first people of all groups, without headings.</summary>
    public bool OneRow { get; init; }

    /// <summary>With <see cref="OneRow"/>: two lines of them, beside a tall column. A row that is not wide has two lines anyway: one would be three people.</summary>
    public bool TwoRows { get; init; }

    public void Write(ref Html h)
    {
        var shown = groups.Where(g => g.People.Length > 0).ToArray();
        if (shown.Length == 0) return;
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("people-wrap"u8); h.Open(Tag.Div); h.Class("media-people"u8); h.Class(Look == PeopleLook.Faces ? "faces"u8 : "people-crew"u8);
        if (OneRow)
        {
            h.Class("one-row"u8); if (TwoRows) h.Class("two"u8);
            h.Open(Tag.Ul);
            foreach (var p in shown.SelectMany(g => g.People).Take(28)) Person(ref h, p);
            h.Close(Tag.Ul);
        }
        else if (Look == PeopleLook.Lines) { h.Open(Tag.Ul); foreach (var p in shown.SelectMany(g => g.People)) Person(ref h, p); h.Close(Tag.Ul); }
        else
        {
            Group(ref h, shown[0], lines: false);
            if (shown.Length > 1) { h.Open(Tag.Div); h.Class("people-crew"u8); foreach (var g in shown.Skip(1)) Group(ref h, g, lines: true); h.Close(Tag.Div); }
        }
        h.Close(Tag.Div); h.Close(Tag.Div);
    }

    private void Group(ref Html h, PeopleGroup g, bool lines)
    {
        h.Open(Tag.Section); h.Class("people-group"u8); if (lines) h.Class("lines"u8);
        h.Open(Tag.H3); Icon.WriteSmall(ref h, g.Icon); h.Open(Tag.Span); h.T(g.TitleKey); h.Close(Tag.Span); h.Close(Tag.H3);
        h.Open(Tag.Ul); foreach (var p in g.People) Person(ref h, p); h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }

    private static void Person(ref Html h, MediaCredit p)
    {
        h.Open(Tag.Li);
        var link = p.Href is not null;
        h.Open(link ? Tag.A : Tag.Div); h.Class("mp-one"u8); if (link) h.Set(Attr.Href, p.Href!);
        h.Open(Tag.Span); h.Class("mp-pic"u8); new Avatar(p.Name) { Image = p.Image, Size = AvatarSize.Head }.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("mp-words"u8); h.Open(Tag.Strong); h.Text(p.Name); h.Close(Tag.Strong); h.Open(Tag.Span); h.Text(p.Role); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Close(link ? Tag.A : Tag.Div);
        h.Close(Tag.Li);
    }
}
