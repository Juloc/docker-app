using Base.Ui;

namespace Base.Web.Door;

/// <summary>The two questions of a sign-in through the hub for a person the app does not know yet (<see cref="HubJoinPage"/>, also in the catalogue): the card of the door with one form per answer.</summary>
internal static class HubAskCards
{
    /// <summary>"Connect your hub account with your account X?": connect, or another account. <paramref name="accountId"/> travels back to be compared, never to find an account.</summary>
    public static AuthCard Question(Glyph mark, string hub, string person, string account, Guid accountId, string action) =>
        new(mark, "hub.join_title", new HubSay("hub.join_ask", hub, ("person", person), ("account", account)), null, 0, 0,
            new Form(action, new HiddenField("step", "join"), new HiddenField("as", accountId.ToString("D")), new Button("hub.join_do", ButtonKind.Primary) { Wide = true }) { Layout = "auth-form" },
            new Form(action, new HiddenField("step", "other"), new Button("hub.join_other", ButtonKind.Neutral) { Wide = true }) { Layout = "auth-form" });

    /// <summary>"Do you already have an account here?": <paramref name="have"/> (<see cref="Have"/>, or the frame's window) or start new.</summary>
    public static AuthCard Choice(Glyph mark, IComponent have, string action) =>
        new(mark, "hub.have_title", null, null, 0, 0, have,
            new Form(action, new HiddenField("step", "new"), new Button("hub.have_new", ButtonKind.Neutral) { Wide = true }) { Layout = "auth-form" });

    /// <summary>The answer "I have an account" of a page that is not in a frame.</summary>
    public static Form Have(string action) => new(action, new HiddenField("step", "have"), new Button("hub.have_yes", ButtonKind.Primary) { Wide = true }) { Layout = "auth-form" };
}
