using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the chat (decision 1143). Everything shown is made up. Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Messages", "Chat", "The chat as a part of a page: the person's words at the right, the answers over the full width, the composer at the bottom. The app keeps the messages and runs the model; a ChatRun streams the answer with the server's own markup. Try it with a made-up stream at /base/catalog/chat (slow, long, failure, lost connection, blocks). Without script the form posts the page.", typeof(ChatView), typeof(ChatText), typeof(ChatChoices), typeof(ChatStep), typeof(ChatNote), Wide = true)]
    private static IComponent ChatExample()
    {
        // show
        var at = new DateTimeOffset(2026, 12, 3, 12, 3, 0, TimeSpan.Zero);
        return new El(Tag.Div,
            new LinkButton("/base/catalog/chat", "catalog.chat.open", ButtonKind.Outline) { IconName = Ic.Chat },
            new ChatView([
                ChatMessage.Me("What did the heating cost?", at, "catalog-q1"),
                new ChatMessage(ChatWho.Answer, at)
                {
                    Question = "catalog-q1",
                    Body = [new ChatStep("Looked up the made-up bookings"), new ChatText("In **December** it was `143,90 €`:\n\n- more cold days\n- a new tariff"), new ChatNote("A write waits for your yes in JulOS.") { Waits = true }],
                },
            ])
            {
                Action = "/base/catalog",
                Choices = new ChatChoices([new ChatChoice("model", "catalog.chat.scenario", [new("a", "Model A", "fast"), new("b", "Model B", "thorough")], "a")], [new ChatSwitch("tools", "catalog.chat.tools", true)]),
            }).Class("stack");
        // end
    }

    [Example("Messages", "Chat blocks", "The small blocks an answer may hold: a figure, at most three rows (the rest fold open in place), a chart at most 140 px high and a quiet source. Nothing in an answer is larger than a normal card row.", typeof(ChatFigure), typeof(ChatRows), typeof(ChatChart), typeof(ChatSource))]
    private static IComponent ChatBlocksExample()
    {
        // show
        return new El(Tag.Div,
            new ChatFigure(Ic.Coin, "412,80 €", "groceries in December, 38 € more than in November"),
            new ChatRows(
                new ListRow(new Lead(Ic.Coin), new Text("Markt Sonnenhof"), new Text("3 December"), new Text("54,20 €")),
                new ListRow(new Lead(Ic.Coin), new Text("Bakery Anne"), new Text("5 December"), new Text("12,60 €")),
                new ListRow(new Lead(Ic.Coin), new Text("Farm shop"), new Text("12 December"), new Text("23,00 €")),
                new ListRow(new Lead(Ic.Coin), new Text("Markt Sonnenhof"), new Text("19 December"), new Text("88,40 €"))),
            new ChatChart("catalog-chat-chart", [new ChartSeries("Groceries")], [new ChartPoint("Oct", [355]), new ChartPoint("Nov", [374]), new ChartPoint("Dec", [413])]),
            new ChatSource("Bookings of December", "/base/catalog")).Class("stack");
        // end
    }

    [Example("Messages", "Chat list and head", "The chats with a search over them: a quiet column beside the thread of a wide window, a page of its own on a phone. The head (page.ChatHeader) has the title, the way back, New chat and one menu with words.", typeof(ChatList))]
    private static IComponent ChatListExample()
    {
        // show
        var at = new DateTimeOffset(2026, 12, 3, 12, 3, 0, TimeSpan.Zero);
        return new ChatList([new ChatListItem("Heating costs in December", "/base/catalog", at, Current: true), new ChatListItem("", "/base/catalog", at.AddDays(-2))]) { Search = "/base/catalog" };
        // end
    }
}
