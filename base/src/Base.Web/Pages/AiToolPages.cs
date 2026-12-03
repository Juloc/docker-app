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
internal sealed class AiToolsPage(ReadFreedTools read) : Page
{
    public const string Address = "/settings/ai-tools";

    private AiToolList _tools = new([]);

    private static string StateKind(string state) => state switch { AiToolState.Free => "ok", AiToolState.DoAndTell => "accent", _ => "" };

    /// <summary>The title of a tool: its text of the app, or its name when the app wrote none (the start stops for that, so only a test sees it).</summary>
    internal static void Title(ref Html h, string name)
    {
        h.Open(Tag.Strong);
        if (!h.TryT("aitool." + name + ".title")) h.Text(name);
        h.Close(Tag.Strong);
    }

    /// <summary>The short text of a tool (nothing when the app wrote none).</summary>
    internal static void Text(ref Html h, string name) => h.TryT("aitool." + name + ".text");

    private static readonly Column<AiToolRow>[] Columns =
    [
        new("aitools.col.tool", static (ref Html h, AiToolRow t) => Title(ref h, t.Name)) { Wrap = true },
        new("aitools.col.text", static (ref Html h, AiToolRow t) => Text(ref h, t.Name)) { PhoneHide = true },
        new("aitools.col.state", static (ref Html h, AiToolRow t) =>
        {
            if (!t.CanBeFreed) Badge.Write(ref h, "aitools.state.always", "danger");
            else Badge.Write(ref h, "aitools.state." + t.State, StateKind(t.State));
        }),
        new("aitools.col.action", static (ref Html h, AiToolRow t) =>
        {
            if (!t.CanBeFreed) return;
            h.Open(Tag.A); h.Set(Attr.Href, AiToolsPage.Address + "/" + Uri.EscapeDataString(t.Name)); h.T("aitools.change"); h.Close(Tag.A);          // a tool name has underscores, which the key of a row does not take
        }),
    ];

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _tools = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("aitools.title").Sub("aitools.intro");
        page.Add(new Table<AiToolRow>(_tools.Tools, Columns, "aitools.empty") { LabelKey = "aitools.title", Empty = new EmptyState(Ic.Key, "aitools.empty") });
        page.Action(new LinkButton(AiActivityPage.Address, "aitools.activity_link", ButtonKind.Quiet));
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
            new Words(t?.Name ?? ""),
            new Form(AiToolsPage.Address + "/" + Uri.EscapeDataString(t?.Name ?? ""), new FormSegmented("mode", "aitools.mode", Form, [.. choices], t?.State ?? AiToolState.Ask)) { Id = id },
            new Muted("aitools.mode_hint"),
        };
        if (t is { HasUndo: true }) body.Add(new Muted("aitools.undo_hint"));
        page.Title("aitools.title").AddDialog(new DialogCard("aitools.change_title", AiToolsPage.Address, [.. body], [],
            [new LinkButton(AiToolsPage.Address, "common.cancel", ButtonKind.Quiet), new Button("aitools.save") { FormId = id, IconName = Ic.Key }]));
    }

    /// <summary>The name and the words of a tool, in a dialog.</summary>
    private sealed class Words(string name) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Div); h.Class("stack"u8);
            h.Open(Tag.P); AiToolsPage.Title(ref h, name); h.Close(Tag.P);
            h.Open(Tag.P); h.Class("muted"u8); AiToolsPage.Text(ref h, name); h.Close(Tag.P);
            h.Close(Tag.Div);
        }
    }
}

/// <summary>
/// "What my AI did" (1.3, TOOL-05, TOOL-03), for every signed-in person: their own calls through the tool door, newest first, with the tool, the time, the client and the result. A call that ran in the mode "do it, tell me, let me undo" has an Undo button that runs the
/// undo of the tool AS THE PERSON in the browser: a normal post with their own session, never the token. It is offered once per call (the first step marks the line, so a second press does nothing), and a failure of the undo takes the mark back. The history holds an id and
/// never a value (TOOL-05), so the page says which kind of thing was done, not its content.
/// </summary>
[Page(AiActivityPage.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class AiActivityPage(ReadToolActivity read, ClaimToolUndo claim, ReleaseToolUndo release, IServiceProvider services) : Page
{
    public const string Address = "/settings/ai-activity";

    private ToolActivity _activity = new([]);

    private static string ResultKind(string result) => result == "ok" ? "ok" : result is "approval_needed" or "approval_mismatch" ? "accent" : "danger";

    private static readonly Column<ToolActivityRow>[] Columns =
    [
        new("aiact.col.tool", static (ref Html h, ToolActivityRow r) => { if (!r.Tool.StartsWith("unknown", StringComparison.Ordinal)) AiToolsPage.Title(ref h, r.Tool); else h.T("aiact.result.unknown_tool"); }) { Wrap = true },
        new("aiact.col.when", static (ref Html h, ToolActivityRow r) => h.Moment(r.At)) { PhoneHide = true },
        new("aiact.col.client", static (ref Html h, ToolActivityRow r) => h.Text(r.Client)) { PhoneHide = true },
        new("aiact.col.result", static (ref Html h, ToolActivityRow r) =>
        {
            if (r.Undone) { Badge.Write(ref h, "aiact.undone", "accent"); return; }
            h.Open(Tag.Span); h.Class("badge"u8); h.Class(Badge.ClassOf(ResultKind(r.Result)));
            if (!h.TryT("aiact.result." + r.Result)) h.Text(r.Result);
            h.Close(Tag.Span);
            if (r.Mode == AiToolState.DoAndTell) { h.Open(Tag.Div); h.Class("muted"u8); h.T("aiact.did_and_told"); h.Close(Tag.Div); }
        }),
        new("aiact.col.action", static (ref Html h, ToolActivityRow r) =>
        {
            if (r.CanUndo) PostButton.Write(ref h, AiActivityPage.Address, "aiact.undo", ButtonKind.Outline, null, false, ("line", r.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }),
    ];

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
        page.Add(new Table<ToolActivityRow>(_activity.Rows, Columns, "aiact.empty") { LabelKey = "aiact.title", Empty = new EmptyState(Ic.Key, "aiact.empty") });
        page.Action(new LinkButton(AiToolsPage.Address, "aiact.tools_link", ButtonKind.Quiet));
    }
}
