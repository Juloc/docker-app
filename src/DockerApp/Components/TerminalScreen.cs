using Base.Ui;

namespace DockerApp.Terminal;

/// <summary>
/// The element of the terminal page (<c>dk-terminal</c>, <c>TerminalPage.js</c>): an empty box that the script fills with a screen, a few keys and the state. Written hidden and empty: without script the page's first state (the notice that a
/// terminal needs script, PAGE-01 workspace rule) is what shows. The addresses and every word the script shows are data attributes the server wrote (I18N-01); no text of a person is here. Stopgap for the base (CODE-07): a terminal element
/// belongs in the base next to <c>Workspace.Terminal</c>; told to the base chief chat.
/// </summary>
public sealed class TerminalScreen(string container) : IComponent
{
    private static readonly Tag Element = Tag.Custom("dk-terminal");
    private static readonly Attr DataName = Attr.Data("name"), DataOpen = Attr.Data("open"), DataApi = Attr.Data("api"), DataLive = Attr.Data("live");

    private static readonly (Attr Attr, string Key)[] Words =
    [
        (Attr.Data("w-connecting"), "term.connecting"), (Attr.Data("w-live"), "term.live"), (Attr.Data("w-ended"), "term.ended"), (Attr.Data("w-lost"), "term.lost"), (Attr.Data("w-failed"), "term.failed"),
        (Attr.Data("w-reconnect"), "term.reconnect"), (Attr.Data("w-close"), "term.close"), (Attr.Data("w-screen"), "term.screen"), (Attr.Data("w-input"), "term.input"), (Attr.Data("w-new"), "term.new"),
        (Attr.Data("w-resumed"), "term.resumed"), (Attr.Data("w-protected"), "err.terminal_protected"), (Attr.Data("w-not-running"), "err.terminal_not_running"), (Attr.Data("w-limit"), "err.terminal_limit"),
        (Attr.Data("w-audit"), "err.terminal_audit"), (Attr.Data("w-esc"), "term.key_esc"), (Attr.Data("w-tab"), "term.key_tab"), (Attr.Data("w-ctrlc"), "term.key_ctrlc"), (Attr.Data("w-up"), "term.key_up"), (Attr.Data("w-down"), "term.key_down"),
    ];

    public void Write(ref Html h)
    {
        h.Open(Element); h.Class("dk-term"u8); h.Flag(Attr.Hidden);
        h.Set(DataName, container); h.Set(DataOpen, "/api/terminal/open"); h.Set(DataApi, "/api/terminal/"); h.Set(DataLive, "/api/live/terminal/");
        foreach (var (attr, key) in Words) h.AttrT(attr, key);
        h.Close(Element);
    }
}
