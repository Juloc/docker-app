namespace Base.Ui;

/// <summary>One chat in the list: its title (words of the data; an empty one says "New chat"), its address and when it last changed.</summary>
public sealed record ChatListItem(string Title, string Href, DateTimeOffset At, bool Current = false);

/// <summary>
/// The chats of a person with a search over them (a plain GET form, <c>?q=</c>, the app filters): the column beside the thread of a wide window (<see cref="ChatView.Chats"/>), and on a phone the content of a page of its own
/// (whose "New chat" is the page's action, like every page's).
/// </summary>
public sealed class ChatList(IReadOnlyList<ChatListItem> chats) : IComponent
{
    /// <summary>The page that answers the search (a path); null: no search.</summary>
    public string? Search { get; init; }

    public string? Query { get; init; }

    /// <summary>The page with older chats.</summary>
    public string? Older { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Chat.css");
        h.Open(Tag.Div); h.Class("chat-list"u8);
        if (Search is not null)
        {
            Form.Begin(ref h, Search, "chat-search", get: true);
            h.Open(Tag.Input); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, Query ?? ""); h.AttrT(Attr.Placeholder, "chatpart.search"); h.AttrT(Attr.AriaLabel, "chatpart.search"); h.Set(Attr.Autocomplete, "off");
            h.Close(Tag.Form);
        }
        if (chats.Count == 0) { h.Open(Tag.P); h.Class("chat-none"u8); h.T(string.IsNullOrEmpty(Query) ? "chatpart.none" : "chatpart.nothing"); h.Close(Tag.P); }
        else
        {
            h.Open(Tag.Ul); h.Class("chat-names"u8);
            foreach (var c in chats)
            {
                h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, c.Href); if (c.Current) h.Set(Attr.AriaCurrent, "page");
                h.Open(Tag.Span); h.Class("chat-name"u8); if (c.Title.Length == 0) h.T("chatpart.untitled"); else h.Text(c.Title); h.Close(Tag.Span);
                h.Open(Tag.Small); h.Ago(c.At); h.Close(Tag.Small);
                h.Close(Tag.A); h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
        }
        if (Older is not null) new LinkButton(Older, "chatpart.older", ButtonKind.Quiet).Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The head of a chat page, the same in every app: the title, the way back, "New chat" and ONE menu with words. They stand where the framework puts the actions of a page: in the pill on a wide window (the composer stays above it), in the top bar on a phone.</summary>
public static class ChatHead
{
    public static PageBody ChatHeader(this PageBody page, string title, string back, string? newHref = null, params MenuItem[] menu)
    {
        if (title.Length == 0) page.Title("chatpart.untitled"); else page.TitleOf(title);
        page.Back(back);
        var actions = new List<IComponent>(2);
        if (newHref is not null) actions.Add(new LinkButton(newHref, "chatpart.new", ButtonKind.Primary) { IconName = Ic.Plus });
        if (menu.Length > 0) actions.Add(new Menu("chatpart.menu", menu) { ShowLabel = true });
        if (actions.Count > 0) page.Add(new ActionBar(null, null, [.. actions]) { InHeadWide = true });
        return page;
    }
}
