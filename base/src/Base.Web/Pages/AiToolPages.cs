using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Web.Pages;

/// <summary>
/// "AI tools" (1.3, TOOL-03), for every signed-in person: the write tools of this app that the person's role may use, each with what it does in a few words and its state. By default every one ASKS FIRST: an AI that calls it through the tool door is told
/// "approval needed". The person may free a routine tool (it runs when an AI calls it) or, for one that names its undo, let it "do it, tell me, let me undo". A dangerous tool shows as "always asks" and has no choice. The names and the texts of the tools are normal
/// texts of the app, <c>aitool.&lt;tool&gt;.title</c> and <c>.text</c>, in German and English (the start checks that they are there).
/// </summary>
[Page(AiToolsPage.Address, Permissions.Session)]
internal sealed class AiToolsPage(ReadFreedTools read, BaseAppOptions options) : Page
{
    public const string Address = "/settings/ai-tools";

    private AiToolList _tools = new([]);

    private static string StateKind(string state) => state switch { AiToolState.Free => "ok", AiToolState.DoAndTell => "accent", _ => "" };

    /// <summary>
    /// The title of a tool: its text of the app (<c>aitool.&lt;tool&gt;.title</c>), or, when the app wrote none (a tool that only reads, or the undo of another: the start asks for texts only of the tools that change data), the name with its
    /// underscores read as spaces, so a person never sees <c>read_items</c>.
    /// </summary>
    internal static void Title(ref Html h, string name)
    {
        if (h.TryT("aitool." + name + ".title")) return;
        var words = name.Replace('_', ' ');
        h.Text(words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..]);
    }

    /// <summary>The short text of a tool (nothing when the app wrote none).</summary>
    internal static void Text(ref Html h, string name) { h.TryT("aitool." + name + ".text"); }

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _tools = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("aitools.title").Sub("aitools.intro");
        page.Add(AiTabs.Bar(options, AiToolsPage.Address));
        if (_tools.Tools.Count == 0) { page.Add(new Card(null, new EmptyState(Ic.Bolt, "aitools.empty")) { Flush = true }); return; }
        page.Add(new Card(null, new RowList([.. _tools.Tools.Select(t => (IComponent)new ToolRow(t))])) { Flush = true });
    }

    /// <summary>One tool of the list: a round tile, the title and the words of the tool, its state as a tag and, for a tool that has a choice, the way to change it. A dangerous tool has a lock and no choice.</summary>
    private sealed class ToolRow(AiToolRow t) : IComponent
    {
        public void Write(ref Html h)
        {
            if (!t.CanBeFreed) { new FlatRow(null, new Lead(Ic.Lock, "d"), new Inline<string>(Title, t.Name), new Inline<string>(Text, t.Name), new Badge("aitools.state.always", "danger")).Write(ref h); return; }
            // the whole row is the link to the choice (a tool name has underscores, which the key of a row does not take); the tag stays at the right, then the chevron
            new FlatRow(AiToolsPage.Address + "/" + Uri.EscapeDataString(t.Name), new Lead(Ic.Bolt), new Inline<string>(Title, t.Name), new Inline<string>(Text, t.Name), new Badge("aitools.state." + t.State, StateKind(t.State))).Write(ref h);
        }
    }
}

/// <summary>
/// One tool's choice: asks first, free, or "do it, tell me, let me undo" (only for a tool that names its undo). To free a tool asks the person to confirm who they are first (AUTH-15; the proof is used up, and the post is run again after it, so one press is enough);
/// to go back to "asks first" asks for nothing. A tool that does not exist, is not for this role or is dangerous is a 404: it has no choice to make.
/// </summary>
[Page(AiToolsPage.Address + "/{tool}", Permissions.Session, MaxBody = 4096, KeepOnStepUp = ["mode"])]
internal sealed class AiToolPage(ReadFreedTools read, FreeTool free, UnfreeTool unfree) : Page
{
    private AiToolRow? _tool;

    private string Name(PageContext c) => c.Route("tool") ?? "";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _tool = result.Value.Tools.FirstOrDefault(t => t.Name == Name(c) && t.CanBeFreed);
        if (_tool is null) c.Fail(Error.NotFound("tool.unknown", "No such tool."));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var mode = form.Get("mode");
        var done = mode == AiToolState.Ask ? await c.Run(unfree, Name(c)) : await c.Run(free, new FreeToolInput(Name(c), mode));
        return done.Ok ? PageResult.Redirect(AiToolsPage.Address, "aitools.saved") : done.Error!.Kind == ErrorKind.NotFound ? PageResult.Redirect(AiToolsPage.Address) : PageResult.Again(done.Error);
    }

    public override void Define(PageBody page)
    {
        var t = _tool;
        const string id = "ai-tool-form";
        var choices = new List<Choice> { new(AiToolState.Ask, "aitools.mode.ask"), new(AiToolState.Free, "aitools.mode.free") };
        if (t is { HasUndo: true }) choices.Add(new Choice(AiToolState.DoAndTell, "aitools.mode.do_and_tell"));
        var body = new List<IComponent>
        {
            new ProblemNotice(Form.Problem),
            new Words(t),
            new Form(AiToolsPage.Address + "/" + Uri.EscapeDataString(t?.Name ?? ""), new FormSegmented("mode", "aitools.mode", Form, [.. choices], t?.State ?? AiToolState.Ask)) { Id = id },
            new Muted("aitools.mode_hint"),
        };
        if (t is { HasUndo: true }) body.Add(new Muted("aitools.undo_hint"));
        IComponent[] stacked = [new El(Tag.Div, [.. body]).Class("stack")];
        page.Title("aitools.title").AddDialog(new DialogCard("aitools.change_title", AiToolsPage.Address, stacked, [],
            [new LinkButton(AiToolsPage.Address, "common.cancel", ButtonKind.Quiet), new Button("aitools.save") { FormId = id, IconName = Ic.Check }]));
    }

    /// <summary>What the person is about to change, as the reference shows what an AI asks for: the words of the tool, and the facts to check in a values box (the tool, how it is now, whether it can be undone).</summary>
    private sealed class Words(AiToolRow? t) : IComponent
    {
        public void Write(ref Html h)
        {
            var name = t?.Name ?? "";
            h.Open(Tag.P); h.Class("say"u8); AiToolsPage.Text(ref h, name); h.Close(Tag.P);
            var facts = new List<(string, IComponent)> { ("aitools.fact.tool", new Inline<string>(AiToolsPage.Title, name)), ("aitools.fact.now", new T("aitools.state." + (t?.State ?? AiToolState.Ask))) };
            if (t is not null) facts.Add(("aitools.fact.undo", new T(t.HasUndo ? "aitools.fact.undo_yes" : "aitools.fact.undo_no")));
            new Values([.. facts]).Write(ref h);
        }
    }
}

/// <summary>
/// "What my AI did" (1.3, TOOL-05, TOOL-03), for every signed-in person: their own calls through the tool door, newest first, with the tool, the time, the client and the result. A call that ran in the mode "do it, tell me, let me undo" has an Undo button that runs the
/// undo of the tool AS THE PERSON in the browser: a normal post with their own session, never the token. It is offered once per call (the first step marks the line, so a second press does nothing), and a failure of the undo takes the mark back. The history holds an id and
/// never a value (TOOL-05), so the page says which kind of thing was done, not its content.
/// </summary>
[Page(AiActivityPage.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class AiActivityPage(ReadToolActivity read, ClaimToolUndo claim, ReleaseToolUndo release, IServiceProvider services, BaseAppOptions options) : Page
{
    public const string Address = "/settings/ai-activity";

    private ToolActivity _activity = new([]);

    /// <summary>The kind of tag a result gets: done is green, a wait for the person is the colour, a refusal is quiet, a failure is red.</summary>
    private static string ResultKind(string result) => result switch
    {
        "ok" => "ok",
        "approval_needed" or "approval_mismatch" or "step_up_needed" => "wait",
        "read_only" or "forbidden" or "critical_tool" => "no",
        _ => "fail",
    };

    private static Lead LeadOf(ToolActivityRow r) => r.Undone ? new Lead(Ic.Refresh)
        : r.Result == "ok" ? new Lead(Ic.Check, "c")
        : ResultKind(r.Result) == "wait" ? new Lead(Ic.Clock)
        : new Lead(Ic.X, "d");

    /// <summary>The second line of a call: the client, when, and whether it was done without asking.</summary>
    private sealed class Sub(ToolActivityRow r) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Moment(r.At); h.Text(" · "); h.Text(r.Client);
            if (r.Mode == AiToolState.DoAndTell && !r.Undone) { h.Text(" · "); h.T("aiact.did_and_told"); }
        }
    }

    /// <summary>The result as a tag. A code the page has no words for (a refusal of the service itself) reads "Did not work", never the code.</summary>
    private static void Result(ref Html h, ToolActivityRow r)
    {
        if (r.Undone) { Badge.Write(ref h, "aiact.undone", "wait"); return; }
        h.Open(Tag.Span); h.Class("badge"u8); h.Class(Badge.ClassOf(ResultKind(r.Result)));
        if (!h.TryT("aiact.result." + r.Result)) h.T("aiact.result.other");
        h.Close(Tag.Span);
    }

    private sealed class Line(ToolActivityRow r) : IComponent
    {
        public void Write(ref Html h)
        {
            IComponent title = r.Tool.StartsWith("unknown", StringComparison.Ordinal) ? new T("aiact.result.unknown_tool") : new Inline<string>(AiToolsPage.Title, r.Tool);
            var undo = new Inline<ToolActivityRow>(static (ref Html w, ToolActivityRow row) =>
            {
                if (row.CanUndo) PostButton.Write(ref w, AiActivityPage.Address, "aiact.undo", ButtonKind.Quiet, null, false, ("line", row.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }, r);
            new FlatRow(null, LeadOf(r), title, new Sub(r), r.CanUndo ? undo : new Inline<ToolActivityRow>(Result, r)).Write(ref h);
        }
    }

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _activity = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(form.Get("line"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var line)) return PageResult.Redirect(Address);
        var claimed = await c.Run(claim, line);
        if (!claimed.Ok) return PageResult.From(claimed.Error!);
        // the undo is the person's own act: the service runs as them, with their session and their permission, as from any page (the tool door's token is not here)
        var catalog = services.GetRequiredService<ToolCatalog>();
        ToolRun run;
        try { run = await catalog.ByName[claimed.Value.UndoTool].Binder.RunForPageAsync(c, claimed.Value.Id); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await c.Run(release, line);
            throw;
        }
        if (run.Ok) return PageResult.Redirect(Address, "aiact.undone_saved");
        await c.Run(release, line);
        return PageResult.From(run.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("aiact.title").Sub("aiact.intro");
        page.Add(AiTabs.Bar(options, Address));
        if (_activity.Rows.Count == 0) { page.Add(new Card(null, new EmptyState(Ic.Activity, "aiact.empty")) { Flush = true }); return; }
        page.Add(new Card(null, new RowList([.. _activity.Rows.Select(r => (IComponent)new Line(r))])) { Flush = true });
    }
}

/// <summary>A part written by a function over one value, for a cell of a row whose text a key cannot name (the title of a tool, a time).</summary>
internal sealed class Inline<T>(Inline<T>.Writer write, T value) : IComponent
{
    public delegate void Writer(ref Html h, T value);

    public void Write(ref Html h) => write(ref h, value);
}

/// <summary>The three pages of a person about their AI, one bar of tabs over them (the person menu has one entry, "AI", and the pages are its tabs). The tokens tab is there only where the app shows the settings pages, which map that page.</summary>
internal static class AiTabs
{
    public static IComponent Bar(BaseAppOptions options, string current)
    {
        var items = new List<NavLink>
        {
            new(AiToolsPage.Address, "aimenu.tools", current == AiToolsPage.Address, Ic.Bolt),
            new(AiActivityPage.Address, "aimenu.activity", current == AiActivityPage.Address, Ic.Activity),
        };
        if (options.BaseApp.HasFlag(BasePageSet.Settings)) items.Add(new NavLink(AccessTokensPage.Address, "aimenu.tokens", current == AccessTokensPage.Address, Ic.Key));
        return new Tabs("aimenu.title", [.. items]);
    }
}

/// <summary>The small button of a row of a list, as the reference draws it (<c>chip</c>): a link with a short word.</summary>
internal sealed class ChipLink(string href, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("chip"u8); h.Set(Attr.Href, href); h.T(labelKey); h.Close(Tag.A);
    }
}

/// <summary>
/// One row of a list as the kit draws it: the tile, the text (its own column, which cuts what does not fit) and what stands at the right, at every width: a tag, a chip, and for a row that is a link the chevron (as <c>.addrow</c> has one). Without <paramref name="href"/> the row is not a link.
/// </summary>
internal sealed class FlatRow(string? href, IComponent lead, IComponent title, IComponent? sub, params IComponent[] end) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Li);
        if (href is not null) { h.Open(Tag.A); h.Class("row"u8); h.Set(Attr.Href, href); }
        else { h.Open(Tag.Div); h.Class("row"u8); }
        lead.Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); title.Write(ref h); h.Close(Tag.Span);
        if (sub is not null) { h.Open(Tag.Span); h.Class("rm"u8); sub.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        foreach (var e in end) e.Write(ref h);
        if (href is not null) { Icon.Write(ref h, Ic.Right, "chev"); h.Close(Tag.A); } else h.Close(Tag.Div);
        h.Close(Tag.Li);
    }
}
