using System.Globalization;

namespace Base.Ui;

/// <summary>Where an answer stands. A message of the person is always <see cref="Done"/>.</summary>
public enum ChatState { Running, Done, Stopped, Failed }

public enum ChatWho { Me, Answer }

/// <summary>
/// One message of a chat as the app keeps it: who, when, and the words (the person's as plain text, an answer's as the small Markdown of <see cref="ChatText"/>), or for an answer any components
/// (<see cref="Body"/>: figures, rows, a chart, steps and texts in their order). Every text is written as text.
/// </summary>
public sealed record ChatMessage(ChatWho Who, DateTimeOffset At)
{
    public string Text { get; init; } = "";

    /// <summary>An answer of blocks; null writes <see cref="Text"/>.</summary>
    public IReadOnlyList<IComponent>? Body { get; init; }

    public ChatState State { get; init; } = ChatState.Done;

    /// <summary>The id of the question: the person's message has it, and so does the answer to it. It is what "again" sends back, so a question is never stored twice.</summary>
    public string? Question { get; init; }

    /// <summary>Why the answer failed or was cut off, in the person's words; null writes the base's sentence.</summary>
    public string? Words { get; init; }

    /// <summary>A finished answer also offers "again" (the app answers the question anew).</summary>
    public bool CanAgain { get; init; }

    public static ChatMessage Me(string text, DateTimeOffset at, string? question = null) => new(ChatWho.Me, at) { Text = text, Question = question };

    public static ChatMessage Answer(string markdown, DateTimeOffset at, string? question = null) => new(ChatWho.Answer, at) { Text = markdown, Question = question };

    /// <summary>What the copy key of this answer copies: the Markdown of its texts.</summary>
    internal string Source => Body is null ? Text : string.Join("\n\n", Body.OfType<ChatText>().Select(t => t.Source));
}

/// <summary>What a person sent with the composer (<see cref="ChatView"/>), for a page without script: the words and the question's id; <see cref="Again"/> says the question is stored already (the same id comes back).</summary>
public sealed record ChatAsk(string Text, string Question, bool Again)
{
    /// <summary>Reads the composer's fields; null when there is nothing to send (only spaces).</summary>
    public static ChatAsk? From(FormData form)
    {
        var retry = form.Get("retry");
        if (IsId(retry)) return new("", retry, true);
        var text = form.Get("text").Trim();
        if (text.Length == 0) return null;
        var id = form.Get("id");
        return new(text, IsId(id) ? id : NewId(), false);
    }

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A question's id as the base makes it: 8 to 64 letters, digits and dashes.</summary>
    public static bool IsId(string? id) => id is { Length: >= 8 and <= 64 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}

/// <summary>
/// The chat as a part of a page: the thread (the newest at the bottom) and the composer, with a list of chats beside it on a wide window (<see cref="Chats"/>). Without script the composer posts to <see cref="Action"/> and the page comes back with the answer
/// (PAGE-01). With script (Chat.js) the question goes to <see cref="Turn"/> and the answer is written as it comes: the app's service pushes it into a <see cref="ChatRun"/>, and the run's events carry the markup of the
/// server, so what streams and what is stored is written by one renderer. <see cref="Resume"/> takes a stream up again (a lost connection, a reload), <see cref="Stop"/> ends an answer and keeps what was written. The model, the tools and
/// the storing are the app's.
/// </summary>
public sealed class ChatView(IReadOnlyList<ChatMessage> messages) : IComponent
{
    public const string FormId = "chat-form";

    /// <summary>The page the composer posts to (a path of this server).</summary>
    public required string Action { get; init; }

    /// <summary>The address of the app's streaming service that takes <c>{"text","id","lang",...choices}</c> (POST) and answers with a <see cref="ChatRun"/>'s events. Null: no script stream, the form posts.</summary>
    public string? Turn { get; init; }

    /// <summary>The address that goes on with a running answer (GET, a stream): <c>?after=N&amp;question=id</c> is added.</summary>
    public string? Resume { get; init; }

    /// <summary>The address that stops the running answer (POST, <c>{"question"}</c>).</summary>
    public string? Stop { get; init; }

    /// <summary>The answer that runs right now (a page loaded in the middle of it): written as far as it got and taken up from <see cref="Resume"/>. Its question must be among the messages.</summary>
    public ChatRun? Run { get; init; }

    /// <summary>The app's choices at the left of the field (<see cref="ChatChoices"/>).</summary>
    public IComponent? Choices { get; init; }

    /// <summary>The chats, shown in a column at the left of a wide window (on a phone the list is a page of its own that shows the same <see cref="ChatList"/>).</summary>
    public ChatList? Chats { get; init; }

    /// <summary>What an empty chat says; null writes the base's sentence.</summary>
    public IComponent? Empty { get; init; }

    public string PlaceholderKey { get; init; } = "chatpart.placeholder";

    public int MaxLength { get; init; } = 8000;

    /// <summary>Nothing can be sent (no model, switched off): the key is shut; say why in <see cref="Above"/>.</summary>
    public bool Off { get; init; }

    public IComponent? Above { get; init; }

    private static readonly Attr DataTurn = Attr.UrlOf("data-turn"), DataResume = Attr.UrlOf("data-resume"), DataStop = Attr.UrlOf("data-stop"), DataLang = Attr.Data("lang"), DataSeq = Attr.Data("seq"),
        DataQ = Attr.Data("q"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataMax = Attr.Data("max");

    private static readonly (Attr Attr, string Key)[] Words =
    [
        (Attr.Data("w-thinking"), "chatpart.thinking"), (Attr.Data("w-seconds"), "chatpart.thinking_seconds"), (Attr.Data("w-coming"), "chatpart.coming"), (Attr.Data("w-lost"), "chatpart.lost"),
        (Attr.Data("w-gone"), "chatpart.gone"), (Attr.Data("w-reload"), "chatpart.reload"), (Attr.Data("w-notsent"), "chatpart.not_sent"), (Attr.Data("w-stopped"), "chatpart.stopped"),
        (Attr.Data("w-copied"), "copy.done"), (Attr.Data("w-nocopy"), "copy.failed"), (Attr.Data("w-send"), "chatpart.send"), (Attr.Data("w-stop"), "chatpart.stop"),
        (Attr.Data("w-me"), "chatpart.me"), (Attr.Data("w-answer"), "chatpart.answer"),
    ];

    public void Write(ref Html h)
    {
        h.Use("c/Chat.css"); h.Use("c/Chat.js");
        if (Run is not null) foreach (var file in Run.Files) h.Use(file);
        h.Open(Tag.BChat); h.Class("chat"u8); if (Chats is not null) h.Class("has-side"u8);
        if (Turn is not null) { h.Set(DataTurn, Turn); if (Resume is not null) h.Set(DataResume, Resume); if (Stop is not null) h.Set(DataStop, Stop); }
        h.Set(DataLang, h.Texts.Language); h.Set(DataMax, MaxLength.ToString(CultureInfo.InvariantCulture));
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        foreach (var (attr, key) in Words) h.AttrT(attr, key);
        if (Chats is not null)
        {
            h.Open(Tag.Aside); h.Class("chat-side"u8); h.AttrT(Attr.AriaLabel, "chatpart.chats");
            Chats.Write(ref h);
            h.Close(Tag.Aside);
        }
        h.Open(Tag.Div); h.Class("chat-main"u8);
        Above?.Write(ref h);
        h.Open(Tag.Div); h.Class("chat-thread"u8); h.Set(Attr.Role, "log"); h.Set(Attr.AriaLive, "off"); h.AttrT(Attr.AriaLabel, "chatpart.thread");
        if (messages.Count == 0 && Run is null)
        {
            h.Open(Tag.Div); h.Class("chat-empty"u8);
            if (Empty is not null) Empty.Write(ref h); else { h.Open(Tag.P); h.T("chatpart.empty"); h.Close(Tag.P); }
            h.Close(Tag.Div);
        }
        // the question of a running answer is written by the app as the last message; its answer comes from the run
        foreach (var m in messages)
        {
            if (Run is not null && m.Who == ChatWho.Answer && m.Question == Run.Question) continue;
            Message(ref h, m);
        }
        if (Run is not null)
        {
            var html = Run.Snapshot(out var seq);
            h.Open(Tag.Div); h.Class("chat-msg"u8); h.Class("ai"u8); if (Run.State == ChatState.Running) h.Class("running"u8);
            h.Set(DataQ, Run.Question); if (Run.State == ChatState.Running) h.Set(DataSeq, seq.ToString(CultureInfo.InvariantCulture));
            Who(ref h, "chatpart.answer");
            h.Open(Tag.Div); h.Class("chat-body"u8);
            foreach (var block in html) h.Raw(block);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        Dock(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.BChat);
    }

    private static void Who(ref Html h, string key)
    {
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T(key); h.Close(Tag.Span);
    }

    private static void Message(ref Html h, ChatMessage m)
    {
        h.Open(Tag.Div); h.Class("chat-msg"u8); h.Class(m.Who == ChatWho.Me ? "me"u8 : "ai"u8);
        if (m.Question is not null) h.Set(DataQ, m.Question);
        if (m.Who == ChatWho.Me)
        {
            Who(ref h, "chatpart.me");
            h.Open(Tag.Div); h.Class("chat-bubble"u8); h.Text(m.Text); h.Close(Tag.Div);
        }
        else
        {
            Who(ref h, "chatpart.answer");
            h.Open(Tag.Div); h.Class("chat-body"u8);
            if (m.Body is null)
            {
                var lines = ChatMarkdown.Lines(m.Text);
                for (var i = 0; i < lines.Length;)
                {
                    if (lines[i].AsSpan().Trim().Length == 0) { i++; continue; }
                    i = ChatMarkdown.Block(ref h, lines, i, 0);
                }
            }
            else foreach (var part in m.Body) Part(ref h, part);
            ChatTail.Write(ref h, m.State, m.Words, m.Question, m.At, m.Source, m.CanAgain);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>A part of an answer as it stands in the thread: texts as their blocks, anything else in a box of its own, so a streaming answer and a stored one are the same markup.</summary>
    internal static void Part(ref Html h, IComponent part)
    {
        if (part is ChatText) { part.Write(ref h); return; }
        h.Open(Tag.Div); h.Class("chat-part"u8); part.Write(ref h); h.Close(Tag.Div);
    }

    private void Dock(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chat-dock"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("neutral"u8); h.Class("chat-latest"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Hidden);
        Icon.WriteSmall(ref h, Ic.ArrowDown); h.Open(Tag.Span); h.T("chatpart.latest"); h.Close(Tag.Span); h.Open(Tag.I); h.Class("chat-new"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.I);
        h.Close(Tag.Button);
        h.Open(Tag.P); h.Class("chat-line"u8); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
        new Form(Action, new Composer(this)) { Id = FormId, Layout = "chat-composer" }.Write(ref h);
        h.Close(Tag.Div);
    }

    private sealed class Composer(ChatView view) : IComponent
    {
        public void Write(ref Html h)
        {
            view.Choices?.Write(ref h);
            h.Open(Tag.Label); h.Class("sr-only"u8); h.Set(Attr.For, "chat-text"); h.T("chatpart.input"); h.Close(Tag.Label);
            h.Open(Tag.Textarea); h.Class("chat-input"u8); h.Set(Attr.Id, "chat-text"); h.Set(Attr.NameOf, "text"); h.Set(Attr.Rows, "1");
            h.Set(Attr.Maxlength, view.MaxLength.ToString(CultureInfo.InvariantCulture)); h.AttrT(Attr.Placeholder, view.PlaceholderKey); h.Set(Attr.Autocomplete, "off");
            h.Close(Tag.Textarea);
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "id"); h.Set(Attr.Value, ChatAsk.NewId());
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("icon-only"u8); h.Class("chat-send"u8); h.Set(Attr.Type, "submit"); h.AttrT(Attr.AriaLabel, "chatpart.send"); h.AttrT(Attr.Title, "chatpart.send"); if (view.Off) h.Flag(Attr.Disabled);
            h.Open(Tag.Span); h.Class("chat-go"u8); Icon.Write(ref h, Ic.Send); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("chat-halt"u8); Icon.Write(ref h, Ic.Stop); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
    }
}

/// <summary>What stands under an answer: the stopped or failed line, and the quiet time with its keys. One writer for stored and streaming answers.</summary>
internal static class ChatTail
{
    public static void Write(ref Html h, ChatState state, string? words, string? question, DateTimeOffset at, string source, bool canAgain)
    {
        if (state == ChatState.Running) return;
        if (state == ChatState.Stopped) Stopped(ref h);
        if (state == ChatState.Failed) Failed(ref h, words, question);
        var keys = source.Length > 0;
        if (state == ChatState.Failed && !keys) return;
        Under(ref h, state, question, at, source, canAgain);
    }

    public static void Under(ref Html h, ChatState state, string? question, DateTimeOffset at, string source, bool canAgain)
    {
        var keys = source.Length > 0;
        h.Open(Tag.Div); h.Class("chat-under"u8);
        h.Open(Tag.Span); h.Class("chat-time"u8); h.Clock(at); h.Close(Tag.Span);
        if (keys)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("icon-only"u8); h.Class("chat-copy"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "chatpart.copy"); h.AttrT(Attr.Title, "chatpart.copy");
            Icon.WriteSmall(ref h, Ic.Copy); h.Close(Tag.Button);
            if (canAgain && question is not null && state != ChatState.Failed) Again(ref h, question, "chat-again-key", words: false);
            h.Open(Tag.Span); h.Class("chat-src"u8); h.Flag(Attr.Hidden); h.Text(source); h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
    }

    public static void Stopped(ref Html h)
    {
        h.Open(Tag.P); h.Class("chat-stopped"u8); h.T("chatpart.stopped"); h.Close(Tag.P);
    }

    public static void Failed(ref Html h, string? words, string? question)
    {
        h.Open(Tag.Div); h.Class("chat-failed"u8);
        h.Open(Tag.Span); h.Class("chat-failed-words"u8); if (words is null) h.T("chatpart.failed"); else h.Text(words); h.Close(Tag.Span);
        if (question is not null) Again(ref h, question, "chat-retry", words: true);
        h.Close(Tag.Div);
    }

    // a submit of the composer's form with the question's id, so without script it posts the page and with script Chat.js sends it
    private static void Again(ref Html h, string question, string name, bool words)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class(words ? "outline"u8 : "quiet"u8); if (!words) h.Class("icon-only"u8); h.Class(name);
        h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, ChatView.FormId); h.Flag(Attr.FormNoValidate); h.Set(Attr.NameOf, "retry"); h.Set(Attr.Value, question);
        if (!words) { h.AttrT(Attr.AriaLabel, "chatpart.again"); h.AttrT(Attr.Title, "chatpart.again"); }
        Icon.WriteSmall(ref h, Ic.Refresh);
        if (words) { h.Open(Tag.Span); h.T("chatpart.again"); h.Close(Tag.Span); }
        h.Close(Tag.Button);
    }
}
