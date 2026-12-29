using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The made-up chats of the catalogue's chat page (<c>/base/catalog/chat</c>): per person, in memory, bounded. Nothing of it is real and nothing is stored.</summary>
internal sealed class ChatDemo(TimeProvider clock)
{
    internal const string Chat = "catalog";
    private const int People = 100, Kept = 40;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, List<ChatMessage>> _threads = [];

    public IReadOnlyList<ChatMessage> Thread(Guid person)
    {
        lock (_gate) return _threads.TryGetValue(person, out var t) ? [.. t] : [];
    }

    public void Clear(Guid person)
    {
        lock (_gate) _threads.Remove(person);
    }

    /// <summary>Keeps the question once: the same id again is the same question.</summary>
    public void Ask(Guid person, string id, string text)
    {
        lock (_gate)
        {
            var t = Of(person);
            if (!t.Any(m => m.Who == ChatWho.Me && m.Question == id)) t.Add(ChatMessage.Me(text, clock.GetUtcNow(), id));
            t.RemoveAll(m => m.Who == ChatWho.Answer && m.Question == id && m.State == ChatState.Failed);
            while (t.Count > Kept) t.RemoveAt(0);
        }
    }

    private List<ChatMessage> Of(Guid person)
    {
        if (_threads.TryGetValue(person, out var t)) return t;
        if (_threads.Count >= People) _threads.Clear();
        return _threads[person] = [];
    }

    private void Store(Guid person, ChatMessage answer)
    {
        lock (_gate) Of(person).Add(answer);
    }

    /// <summary>The engine: plays the scenario into the run, apart from any request, and keeps the answer when it ends.</summary>
    public async Task PlayAsync(Guid person, ChatRun run, string scenario, bool slow)
    {
        var body = new List<IComponent>();
        var text = new System.Text.StringBuilder();
        void Flush()
        {
            if (text.Length > 0) { body.Add(new ChatText(text.ToString())); text.Clear(); }
        }
        var stop = run.Stopped;
        try
        {
            if (slow) await Task.Delay(scenario == "slow" ? 9000 : 700, stop);
            if (scenario == "blocks")
            {
                run.Step("t1", "Looks up the made-up bookings");
                if (slow) await Task.Delay(900, stop);
                run.Step("t1", "Looked up the made-up bookings", ChatStepState.Done);
                body.Add(new ChatStep("Looked up the made-up bookings"));
                await Words("This month you paid more for **groceries** than last month.\n\n");
                Block(new ChatFigure(Ic.Coin, "412,80 €", "groceries in December, 38 € more than in November") { Href = "/base/catalog" });
                Block(new ChatRows(Row("Markt Sonnenhof", "3 December", "54,20 €"), Row("Bakery Anne", "5 December", "12,60 €"), Row("Markt Sonnenhof", "9 December", "61,05 €"), Row("Farm shop", "12 December", "23,00 €"), Row("Markt Sonnenhof", "19 December", "88,40 €")));
                Block(new ChatChart("chat-demo-" + run.Question, [new ChartSeries("Groceries")], [new ChartPoint("Sep", [310]), new ChartPoint("Oct", [355]), new ChartPoint("Nov", [374]), new ChartPoint("Dec", [413])]));
                await Words("Most of it went to one market. Shall I set a limit for January?");
                Block(new ChatSource("Bookings of December", "/base/catalog"));
            }
            else await Words(scenario switch { "long" => Long, "fail" => "Let me think this through.\n\nFirst I take the made-up figures and ", "lost" => Lost, _ => Short });
            Flush();
            if (scenario == "fail" && run.State == ChatState.Running) run.Fail("The made-up model stopped answering.");
            else run.Done();
        }
        catch (OperationCanceledException) { Flush(); }
        Store(person, new ChatMessage(ChatWho.Answer, clock.GetUtcNow()) { Body = body, Question = run.Question, State = run.State, Words = run.State == ChatState.Failed ? "The made-up model stopped answering." : null, CanAgain = true });

        async Task Words(string words)
        {
            var at = 0;
            var step = 0;
            while (at < words.Length)
            {
                var take = Math.Min(words.Length - at, 3 + step++ % 9);
                if (at + take < words.Length && char.IsHighSurrogate(words[at + take - 1])) take++;
                var piece = words.Substring(at, take);
                stop.ThrowIfCancellationRequested();
                run.Write(piece); text.Append(piece);
                at += take;
                if (slow) await Task.Delay(35, stop);
            }
        }

        void Block(IComponent block)
        {
            Flush();
            run.Add(block);
            body.Add(block);
        }
    }

    private static ListRow Row(string name, string day, string amount) => new(new Lead(Ic.Coin), new Text(name), new Text(day), new Text(amount));

    private const string Short = "Sure. A **short** made-up answer: the figures look fine, and [the manual](https://example.com/manual) says why.";

    private const string Lost = "This answer goes on while the connection is cut once. Every word arrives exactly once: one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty.\n\n- the first point\n- the second point\n- the third point\n\nThat is the end of the answer.";

    private const string Long = """
## What the made-up figures say

The **spending** went up, mostly for three reasons:

1. Heating
   - more cold days
   - a new tariff (`A-17`)
2. Groceries
3. One repair

| Month | Heating | Groceries | Repairs | What happened in that month, in a few words |
|---|---:|---:|---:|---|
| October | 61,00 | 355,10 | 0,00 | nothing unusual |
| November | 98,40 | 374,80 | 0,00 | the first cold weeks |
| December | 143,90 | 412,80 | 212,00 | the washing machine needed a new pump |

If you want to check it yourself:

```bash
curl -s https://example.com/api/bookings?month=2026-12 | jq '.rows[] | select(.category == "heating") | .amount' | paste -sd+ | bc
```

> A made-up note: Donaudampfschifffahrtsgesellschaftskapitänsmütze is one word and may not leave the screen.

See https://example.com/help/heating for the tariff.

""" + "And one more paragraph, so that the answer is longer than a screen and there is something to scroll: the heating in December was higher than in any month before, and the groceries followed. " +
        "The repair was once.\n\n" + "Another paragraph with the same intent. Another sentence follows it, and one more, so that reading takes a while.\n\nAnother paragraph with the same intent. Another sentence follows it, and one more.\n\nAnother paragraph with the same intent. Another sentence follows it, and one more.\n\nThat is all.";
}

/// <summary>What the chat page of the catalogue sends: the words, the question's id and the choices of the composer.</summary>
public sealed record ChatDemoAsk(string? Text, string? Id, string? Lang = null, string? Scenario = null, string? Effort = null, string? Tools = null, bool Again = false);

public sealed record ChatDemoFrom(int After = 0, string? Question = null);

public sealed record ChatDemoEnd(string? Question);

/// <summary>A question of the catalogue's made-up chat: the answer streams (SEC-04 as for every change). What an app's own service does, in the small.</summary>
[NoTool("the catalogue's made-up chat")]
[ServiceEndpoint("POST", "/api/base/chat-demo/turn", Stream = true)]
internal sealed class ChatDemoTurn(ChatRuns runs, ChatDemo demo) : Service<ChatDemoAsk, EventStream<SseEvent>>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override ValueTask<Result<EventStream<SseEvent>>> Run(Call<ChatDemoAsk> c)
    {
        var i = c.In;
        var text = i.Text?.Trim() ?? "";
        if (!ChatAsk.IsId(i.Id) || (text.Length == 0 && !i.Again) || text.Length > 8000) return new(Error.Invalid("invalid", "Nothing to ask."));
        if (runs.Find(c.Caller, ChatDemo.Chat) is { State: ChatState.Running }) return new(Error.Conflict("chatpart.running", "An answer is still running."));
        demo.Ask(c.Caller.UserId, i.Id!, text);
        var run = runs.Start(c.Caller, ChatDemo.Chat, i.Id!, i.Lang, canAgain: true);
        if (run is null) return new(Error.Conflict("chatpart.running", "An answer is still running."));
        _ = demo.PlayAsync(c.Caller.UserId, run, i.Scenario ?? "plain", slow: true);
        var stream = run.Follow();
        if (i.Scenario == "lost") stream = Cut(stream, 8);
        return new(new EventStream<SseEvent>(stream) { SendDone = false });
    }

    // the connection is "lost" after a few events: the stream just ends, the run goes on
    private static async IAsyncEnumerable<SseEvent> Cut(IAsyncEnumerable<SseEvent> events, int after)
    {
        var n = 0;
        await foreach (var e in events)
        {
            yield return e;
            if (++n >= after) yield break;
        }
    }
}

[NoTool("the catalogue's made-up chat")]
[ServiceEndpoint("GET", "/api/base/chat-demo/resume", Stream = true)]
internal sealed class ChatDemoResume(ChatRuns runs) : Service<ChatDemoFrom, EventStream<SseEvent>>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override ValueTask<Result<EventStream<SseEvent>>> Run(Call<ChatDemoFrom> c)
    {
        var run = runs.Find(c.Caller, ChatDemo.Chat, c.In.Question);
        return new(run is null ? Error.NotFound() : run.Stream(c.In.After));
    }
}

[NoTool("the catalogue's made-up chat")]
[ServiceEndpoint("POST", "/api/base/chat-demo/stop")]
internal sealed class ChatDemoStop(ChatRuns runs) : Service<ChatDemoEnd, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override ValueTask<Result<None>> Run(Call<ChatDemoEnd> c)
    {
        runs.Find(c.Caller, ChatDemo.Chat, c.In.Question)?.Stop();
        return new(default(None));
    }
}

/// <summary>The catalogue's chat page: the chat part with a made-up stream, to try by hand. Without script the form posts here and the whole turn comes back.</summary>
[Page(ChatDemoPage.Path, Permissions.Session, MaxBody = 96 * 1024)]
[Budget(Kb = 150)]
internal sealed class ChatDemoPage(ChatDemo demo, ChatRuns runs, TimeProvider clock) : Page
{
    public const string Path = "/base/catalog/chat";

    private Guid _person;
    private IReadOnlyList<ChatMessage> _thread = [];
    private ChatRun? _run;
    private bool _list;
    private string _query = "";

    public override ValueTask Load(PageContext c)
    {
        _person = c.Caller!.UserId;
        if (c.Query("new") == "1") { demo.Clear(_person); c.Redirect(Path); return ValueTask.CompletedTask; }
        _list = c.Query("list") == "1";
        _query = c.Query("q") is { Length: <= 60 } q ? q.Trim() : "";
        _thread = demo.Thread(_person);
        _run = runs.Find(c.Caller, ChatDemo.Chat) is { State: ChatState.Running } run ? run : null;
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (ChatAsk.From(form) is { } ask)
        {
            demo.Ask(c.Caller!.UserId, ask.Question, ask.Text);
            if (runs.Start(c.Caller, ChatDemo.Chat, ask.Question, canAgain: true) is { } run)
                await demo.PlayAsync(c.Caller.UserId, run, form.Get("scenario"), slow: false);
        }
        return PageResult.Redirect(Path);
    }

    private ChatList Chats(bool here)
    {
        var all = new (string Title, int Days)[] { ("Heating costs in December", 0), ("A made-up letter to the landlord about the broken window in the kitchen", 1), ("Recipe for a winter soup", 3), ("Gift ideas", 9) };
        var now = clock.GetUtcNow();
        var found = all.Where(x => x.Title.Contains(_query, StringComparison.OrdinalIgnoreCase)).Select((x, i) => new ChatListItem(x.Title, Path, now.AddDays(-x.Days).AddHours(-1), here && i == 0 && _query.Length == 0)).ToArray();
        return new ChatList(found) { Search = Path, Query = _query };
    }

    public override void Define(PageBody page)
    {
        if (_list)
        {
            page.Title("chatpart.chats").Back(Path).Add(new ActionBar(null, null, new LinkButton(Path + "?new=1", "chatpart.new", ButtonKind.Primary) { IconName = Ic.Plus })).Add(Chats(here: false));
            return;
        }
        page.ChatHeader("Made-up chat", "/base/catalog", Path + "?new=1", MenuItem.Link("chatpart.chats", Path + "?list=1", Ic.Menu), MenuItem.Separator(), MenuItem.Link("chatpart.rename", Path, Ic.Edit), MenuItem.Link("chatpart.delete", Path + "?new=1", Ic.Trash, danger: true));
        page.Add(new ChatView(_thread)
        {
            Action = Path,
            Turn = "/api/base/chat-demo/turn",
            Resume = "/api/base/chat-demo/resume",
            Stop = "/api/base/chat-demo/stop",
            Run = _run,
            Chats = Chats(here: true),
            Choices = new ChatChoices(
                [
                    new ChatChoice("scenario", "catalog.chat.scenario", [new("plain", "Short", "answers at once"), new("slow", "Slow", "thinks nine seconds"), new("long", "Long", "table and code"), new("fail", "Failure", "breaks in the middle"), new("lost", "Lost line", "the connection is cut once"), new("blocks", "Blocks", "figure, rows, chart, source")]),
                    new ChatChoice("effort", "catalog.chat.effort", [new("", "Normal"), new("high", "Thorough")]),
                ],
                [new ChatSwitch("tools", "catalog.chat.tools", true)]),
        });
    }
}
