using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The example of the list beside its opened entry (<c>SplitView</c>, <c>SplitList</c>). Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Frame", "List and entry side by side", "The list at the left, the opened entry at the right, each with its heading and its own scrolling, from 1280 px of window; below that only the entry, an ordinary page. With <c>Divider</c> the person drags the line between the two (beside each other, or the entry below the list from 700 px of height): arrow keys, Home and End work too, double click or Enter goes back to the default, and this browser keeps the size. A click on a row loads a whole page, so a small classic script sets the list's place again before the first paint and moves between rows with Up and Down; without script the anchor of the row's address brings it into view.", typeof(SplitView), typeof(SplitPane), typeof(SplitList), typeof(SplitRow), typeof(SplitMark), typeof(SplitDivider), Wide = true)]
    private static IComponent SplitViewExample()
    {
        // show
        (string Name, string When, string Subject, string Text)[] mails =
        [
            ("Lena Example", "18:37", "Meeting on Thursday", "Does 3 pm suit you? I bring the papers and we go through them together."),
            ("Example Utilities", "15:49", "Your yearly bill", "Dear customer, your bill for meter 4711 is attached. Credit: 42.10."),
            ("Example Team", "12:49", "Plan for next week", "Monday we agree, Wednesday we hand in."),
            ("Parcel Service", "Sat", "Your parcel comes tomorrow", "Delivery between 9 and 13, tracking number 00340 4343 2112."),
            ("Max Example", "Fri", "Photos of the weekend", "Here are the pictures you wanted. The group photo is the best."),
            ("Example Club", "11 Dec", "Invitation to the assembly", "Dear members, we invite you on 15 January at 7 pm."),
        ];
        var rows = mails.Select((m, i) => new SplitRow($"mail-{i}", $"/base/catalog?mail={i}", m.Name, m.When)
        {
            Lead = new Avatar(m.Name) { Cat = i, Size = AvatarSize.Row },
            Line = m.Subject,
            Third = m.Text,
            Unread = i < 2,
            Current = i == 0,
            Marks = i == 1 ? [new(Ic.Folder, "catalog.split.attachment")] : null,
        });
        return new SplitView(
            new SplitPane(new SplitList("/base/catalog", "catalog.split.list", rows) { MoreHref = "/base/catalog?after=6" }) { TitleKey = "catalog.split.list" },
            new SplitPane(new Card("catalog.nav.open", new El(Tag.P, new Text("Hello Alex, does Thursday at 3 pm suit you? I bring the papers, then we go through them together. If you prefer, we can also talk by video. The list of open points is attached to this mail. Kind regards, Lena (lena@example.com)")))) { Title = "Meeting on Thursday" }) { Divider = SplitDivider.Side };
        // end
    }
}
