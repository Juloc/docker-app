using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Web.Pages;

/// <summary>
/// "AI tools" (1.3, TOOL-03), for every signed-in person: the write tools of this app that the person's role may use, each with what it does in a few words and its state. By default every one ASKS FIRST: an AI that calls it through the tool door is told
/// "approval needed". The person may free a routine tool (it runs when an AI calls it) or, for one that names its undo, let it "do it, tell me, let me undo". A dangerous tool shows as "always asks" and has no choice. The names and the texts of the tools are normal
/// texts of the app, <c>aitool.&lt;tool&gt;.title</c> and <c>.text</c>, in German and English (the start checks that they are there).
/// </summary>
[Page(AiToolsPage.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class AiToolsPage(ReadFreedTools read, SaveSettings save, BaseAppOptions options) : Page
{
    public const string Address = "/settings/ai-tools";

    private AiToolList _tools = new([]);
    private bool _on = true;
    private string _app = "";

    private static BadgeKind StateKind(string state) => state switch { AiToolState.Free => BadgeKind.Ok, AiToolState.DoAndTell => BadgeKind.Wait, _ => BadgeKind.Neutral };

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
        _app = options.NameOnPage(c);
        _on = AiToolsSwitch.IsOn(c.Caller!.AiTools, options.AiToolsOffByDefault);          // came with the person's session: no trip of its own
    }

    /// <summary>The person's switch "The AI may use my tools in {app}" (decision 557): saved through the settings service like every setting of the person.</summary>
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(save, new SaveSettingsInput([SettingChange.Text(AiToolsSwitch.Key, form.Get("ai_tools") == "1" ? AiToolsSwitch.On : AiToolsSwitch.Off)]));
        return result.Ok ? PageResult.Redirect(Address, "settings.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("aitools.title").Sub("aitools.intro").Layout("narrow stack");
        page.Add(AiTabs.Bar(options, AiToolsPage.Address));
        page.Add(new Card(null, new Form(Address,
            new FormSwitch("ai_tools", "aitools.switch", Form, _on, "aitools.switch_hint") { Words = [("app", _app)] },
            new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("form-actions"))));
        if (_tools.Tools.Count == 0) { page.Add(new Card(null, new EmptyState(Ic.Bolt, "aitools.empty")) { Flush = true }); return; }
        page.Add(new Card(null, new RowList([.. _tools.Tools.Select(t => (IComponent)new ToolRow(t))])) { Flush = true });
    }

    /// <summary>One tool of the list: a round tile, the title and the words of the tool, its state as a tag and, for a tool that has a choice, the way to change it. A dangerous tool, or one that goes out, has a lock and no choice.</summary>
    private sealed class ToolRow(AiToolRow t) : IComponent
    {
        public void Write(ref Html h)
        {
            if (!t.CanBeFreed) { new FlatRow(null, new Lead(Ic.Lock, "d"), new Inline<string>(Title, t.Name), new Inline<string>(Text, t.Name), Badge.Danger("aitools.state.always")).Write(ref h); return; }
            // the whole row is the link to the choice (a tool name has underscores, which the key of a row does not take); the tag stays at the right, then the chevron
            new FlatRow(AiToolsPage.Address + "/" + Uri.EscapeDataString(t.Name), new Lead(Ic.Bolt), new Inline<string>(Title, t.Name), new Inline<string>(Text, t.Name), new Badge("aitools.state." + t.State, StateKind(t.State))).Write(ref h);
        }
    }
}

/// <summary>
/// One tool's choice: asks first, free, or "do it, tell me, let me undo" (only for a tool that names its undo). To free a tool is a critical step (AUTH-15): the button of the form is the press that confirms it (decision 465), nobody is asked to sign in again (decision 762);
/// to go back to "asks first" asks for nothing. A tool that does not exist, is not for this role or always asks is a 404: it has no choice to make.
/// </summary>
[Page(AiToolsPage.Address + "/{tool}", Permissions.Session, MaxBody = 4096)]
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
            new Form(AiToolsPage.Address + "/" + Uri.EscapeDataString(t?.Name ?? ""), new FormSegmented("mode", "aitools.mode", Form, [.. choices], t?.State ?? AiToolState.Ask)) { Id = id, Confirms = FreeTool.Purpose },
            new Muted("aitools.mode_hint"),
        };
        if (t is { HasUndo: true }) body.Add(new Muted("aitools.undo_hint"));
        IComponent[] stacked = [new El(Tag.Div, [.. body]).Class("stack")];
        page.Title("aitools.title").AddDialog(new DialogCard("aitools.change_title", AiToolsPage.Address, stacked, [],
            [new LinkButton(AiToolsPage.Address, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("aitools.save", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]));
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
/// undo of the tool AS THE PERSON in the browser: a normal post with their own session, never the token. It is offered once per call (the undo marks the call's changes inside its own transaction, so a second press does nothing, and a failure of the undo leaves no mark), and only while the changes of the call are kept (decision 383). The history holds an id and
/// never a value (TOOL-05), so the page says which kind of thing was done, not its content.
/// </summary>
[Page(AiActivityPage.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class AiActivityPage(ReadToolActivity read, ReadToolUndo readUndo, IServiceProvider services, BaseAppOptions options) : Page
{
    public const string Address = "/settings/ai-activity";

    private ToolActivity _activity = new([], []);

    /// <summary>The kind of tag a result gets: done is green, a wait for the person is the colour, a refusal is quiet, a failure is red.</summary>
    private static string ResultKind(string result) => result switch
    {
        "ok" => "ok",
        "approval_needed" or "approval_mismatch" or "step_up_needed" => "wait",
        "read_only" or "forbidden" or "critical_tool" or "tools_off" => "no",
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
            h.Stamp(r.At); h.Text(" · "); h.Text(r.Client);
            if (r.Mode == AiToolState.DoAndTell && !r.Undone) { h.Text(" · "); h.T("aiact.did_and_told"); }
        }
    }

    /// <summary>The result as a tag. A code the page has no words for (a refusal of the service itself) reads "Did not work", never the code.</summary>
    private static void Result(ref Html h, ToolActivityRow r)
    {
        if (r.Undone) { Badge.Write(ref h, "aiact.undone", BadgeKind.Wait); return; }
        if (r.NoUndo) { Badge.Write(ref h, "aiact.no_undo", BadgeKind.No); return; }          // sent, not to be taken back: a note instead of the Undo button (decision 556)
        h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class(Badge.ClassOf(ResultKind(r.Result)));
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
                if (row.CanUndo) PostButton.Write(ref w, AiActivityPage.Address, "aiact.undo", ButtonKind.Tonal, null, false, ("line", row.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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
        return await Undo(c, services, readUndo, line);
    }

    /// <summary>
    /// Undoes one call from the page, the person's own act: looks at the line (<see cref="ReadToolUndo"/>), then runs the undo service as them, with their session and their permission, as from any page (the tool door's token is not here). The mark "undone" is made INSIDE the
    /// transaction of the undo (after the AUTH-12 check, before the service), together with the history line, so an undo that fails or throws rolls the mark back with everything else and the person may press again, while a second press, or two at once, finds the call marked and
    /// does nothing (decision 383). Shared with the page of one change.
    /// </summary>
    internal static async ValueTask<PageResult> Undo(PageContext c, IServiceProvider services, ReadToolUndo readUndo, long line)
    {
        var found = await c.Run(readUndo, line);
        if (!found.Ok) return PageResult.From(found.Error!);
        var undo = found.Value;
        var clock = services.GetRequiredService<TimeProvider>();
        var audit = services.GetRequiredService<AuditStore>();
        var claim = new WriteHooks(Before: async (tx, caller, ct) =>
        {
            if (!await AiChangeStore.ClaimUndoAsync(tx, caller.UserId, line, undo.Tool, undo.Id, clock.GetUtcNow(), ct)) return Error.NotFound("tool.undo_unavailable", "This call cannot be undone (anymore).");
            await audit.AddAsync(tx, caller.Name, AuditStore.ToolUndoEvent, undo.Ip, $"of={line} tool={undo.Tool}", ct);          // for the history only: the state is on the changes
            return null;
        });
        var run = await services.GetRequiredService<ToolCatalog>().ByName[undo.UndoTool].Binder.RunForPageAsync(c, undo.Id, claim);
        return run.Ok ? PageResult.Redirect(Address, "aiact.undone_saved") : PageResult.From(run.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("aiact.title").Sub("aiact.intro");
        page.Add(AiTabs.Bar(options, Address));
        if (_activity.Rows.Count == 0 && _activity.Changes.Count == 0) { page.Add(new Card(null, new EmptyState(Ic.Activity, "aiact.empty")) { Flush = true }); return; }
        if (_activity.Changes.Count > 0)
        {
            page.Add(new BlockTitle(new T("aiact.changes")));
            page.Add(new Card(null, new RowList([.. _activity.Changes.Select(r => (IComponent)new ChangeLine(r))])) { Flush = true });
        }
        if (_activity.Rows.Count > 0)
        {
            page.Add(new BlockTitle(new T("aiact.calls")));
            page.Add(new Card(null, new RowList([.. _activity.Rows.Select(r => (IComponent)new Line(r))])) { Flush = true });
        }
    }

    /// <summary>The word of a kind of change (<c>aiact.kind.&lt;kind&gt;</c>); a kind the app made up is shown as it is.</summary>
    internal static void KindWord(ref Html h, string kind) { if (!h.TryT("aiact.kind." + kind)) h.Text(kind); }

    /// <summary>The word of a thing an app changes (<c>aiact.entity.&lt;entity&gt;</c>, a text of the app); without one, the name as the app gave it.</summary>
    internal static void EntityWord(ref Html h, string entity) { if (!h.TryT("aiact.entity." + entity)) h.Text(entity); }

    internal static string IconOf(string kind) => kind switch { "create" => Ic.Plus, "update" => Ic.Edit, "delete" => Ic.Trash, _ => Ic.Bolt };

    /// <summary>One change as a row that leads to its page: the kind and the thing, when and by which tool, and for a deleted row whether it can still be restored.</summary>
    private sealed class ChangeLine(AiChangeRow r) : IComponent
    {
        public void Write(ref Html h)
        {
            var title = new Inline<AiChangeRow>(static (ref Html w, AiChangeRow row) => { KindWord(ref w, row.Kind); w.Text(" · "); EntityWord(ref w, row.Entity); }, r);
            var sub = new Inline<AiChangeRow>(static (ref Html w, AiChangeRow row) => { w.Stamp(row.At); w.Text(" · "); AiToolsPage.Title(ref w, row.Tool); }, r);
            var state = new Inline<AiChangeRow>(static (ref Html w, AiChangeRow row) =>
            {
                if (row.ArchiveId is null) return;
                if (!row.ArchiveKept) Badge.Write(ref w, "aiact.gone", BadgeKind.Wait);
                else if (row.RestoredAt is not null) Badge.Write(ref w, "aiact.restored", BadgeKind.Wait);
                else Badge.Write(ref w, "aiact.restorable", BadgeKind.Wait);
            }, r);
            new FlatRow(AiChangePage.AddressOf(r.Id), new Lead(IconOf(r.Kind), r.Kind == "delete" ? "d" : null), title, sub, state).Write(ref h);
        }
    }
}

/// <summary>
/// One change of the person's own AI (TOOL-06): what it was before and what it is now, as the base recorded it inside the write (secrets taken out). For a change of a call that was done and told, Undo; for a deleted row, Restore: each a normal post with the
/// person's own session, never the token, once (the first step claims the line or the archived row, so a second press does nothing). Another person's change is a 404.
/// </summary>
[Page(AiActivityPage.Address + "/changes/{id}", Permissions.Session, MaxBody = 4096)]
internal sealed class AiChangePage(ReadAiChange read, ReadToolUndo readUndo, ReadAiRestore readRestore, IServiceProvider services) : Page
{
    private AiChangeDetail? _detail;

    internal static string AddressOf(long id) => AiActivityPage.Address + "/changes/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static long IdOf(PageContext c) => long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, IdOf(c));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var found = await c.Run(read, IdOf(c));
        if (!found.Ok) return PageResult.From(found.Error!);
        var change = found.Value.Change;
        var what = form.Get("do");
        if (what == "undo" && found.Value.CanUndo) return await AiActivityPage.Undo(c, services, readUndo, change.CallLine);
        if (what != "restore" || change.ArchiveId is not { } archive) return PageResult.Redirect(AiActivityPage.Address);
        // the archive id comes from the person's own change, never from the form: nobody restores a row by naming it
        var waiting = await c.Run(readRestore, archive);
        if (!waiting.Ok) return PageResult.From(waiting.Error!);
        // the restore is the person's own act: the service runs as them, with their session and permission, as from any page. The claim of the archived row is made INSIDE the transaction of the restore (after the AUTH-12 check, before the service), so a restore that
        // fails or throws rolls the claim back with everything else, and a second press or two at once finds the row claimed (decision 379)
        var tool = services.GetRequiredService<ToolCatalog>().ByName[waiting.Value.Tool];
        var clock = services.GetRequiredService<TimeProvider>();
        var row = waiting.Value.Row;
        var claim = new WriteHooks(Before: async (tx, caller, ct) =>
        {
            var claimed = await AiChangeStore.ClaimRestoreAsync(tx, caller.UserId, archive, clock.GetUtcNow(), ct);
            return claimed is null || claimed.Content != row.Json ? Error.NotFound("ai.restore_unavailable", "This item cannot be restored (anymore).") : null;
        });
        var done = await c.Run(tool.Restore!, row, claim);
        return done.Ok ? PageResult.Redirect(AiActivityPage.Address, "aiact.restored_saved") : PageResult.From(done.Error!);
    }

    /// <summary>The lines of one side: a JSON object as its members, any other value as one line. Null: nothing (a create has no before, a delete no after).</summary>
    private sealed class Side(string titleKey, string? json) : IComponent
    {
        public void Write(ref Html h)
        {
            var lines = new List<ValueLine>();
            if (json is null) lines.Add(new ValueLine(new Text(""), new T("aiact.nothing")));
            else
            {
                System.Text.Json.Nodes.JsonNode? node = null;
                try { node = System.Text.Json.Nodes.JsonNode.Parse(json); } catch (System.Text.Json.JsonException) { /* shown as text */ }
                if (node is System.Text.Json.Nodes.JsonObject cut && cut["_cut"] is not null) lines.Add(new ValueLine(new Text(""), new T("aiact.cut")));
                else if (node is System.Text.Json.Nodes.JsonObject members) foreach (var (name, value) in members) lines.Add(new ValueLine(new Text(name), new Text(Show(value))));
                else lines.Add(new ValueLine(new Text(""), new Text(json)));
            }
            new ValuesBox([.. lines]) { Title = new T(titleKey) }.Write(ref h);
        }

        private static string Show(System.Text.Json.Nodes.JsonNode? value) => value switch
        {
            null => "",
            System.Text.Json.Nodes.JsonValue v when v.TryGetValue<string>(out var s) => s,
            _ => value.ToJsonString(),
        };
    }

    public override void Define(PageBody page)
    {
        var d = _detail;
        var body = new List<IComponent>();
        var end = new List<IComponent> { new LinkButton(AiActivityPage.Address, "common.close", ButtonKind.Quiet) { IconName = Ic.X } };
        if (d is not null)
        {
            var change = d.Change;
            body.Add(new ValuesBox(
                new ValueLine(new T("aiact.fact.tool"), new Inline<string>(AiToolsPage.Title, change.Tool)),
                new ValueLine(new T("aiact.fact.when"), new Inline<DateTimeOffset>(static (ref Html h, DateTimeOffset at) => h.Stamp(at), change.At)),
                new ValueLine(new T("aiact.fact.kind"), new Inline<string>(AiActivityPage.KindWord, change.Kind)),
                new ValueLine(new T("aiact.fact.thing"), new Inline<string>(AiActivityPage.EntityWord, change.Entity))));
            body.Add(new Side("aiact.before", change.Before));
            body.Add(new Side("aiact.after", change.After));
            if (change.ArchiveId is not null) body.Add(new Muted(!change.ArchiveKept ? "aiact.gone_hint" : change.RestoredAt is null ? "aiact.restore_hint" : "aiact.restored_hint"));
            if (d.CanUndo) end.Add(new PostButton(AddressOf(change.Id), "aiact.undo") { IconName = Ic.Refresh, Fields = [("do", "undo")] });
            if (change.ArchiveId is not null && change.ArchiveKept && change.RestoredAt is null) end.Add(new PostButton(AddressOf(change.Id), "aiact.restore") { Kind = ButtonKind.Primary, IconName = Ic.Refresh, Fields = [("do", "restore")] });
        }
        IComponent[] stacked = [new El(Tag.Div, [.. body]).Class("stack")];
        page.Title("aiact.title").AddDialog(new DialogCard("aiact.change_title", AiActivityPage.Address, stacked, [], [.. end]));
    }
}

/// <summary>A part written by a function over one value, for a cell of a row whose text a key cannot name (the title of a tool, a time).</summary>
internal sealed class Inline<T>(Inline<T>.Writer write, T value) : IComponent
{
    public delegate void Writer(ref Html h, T value);

    public void Write(ref Html h) => write(ref h, value);
}

/// <summary>
/// The pages of a person about their AI, one bar of tabs over them (the person menu has one entry, "AI", and the pages are its tabs). The tokens tab is there only where the app shows the settings pages, which map that page.
/// An app's own tab (<see cref="BaseAppOptions.AiTab"/>) stands first; its page writes this bar too, with its own address as <paramref name="current"/> (decision 439).
/// </summary>
public static class AiTabs
{
    /// <summary>The bar of tabs of the AI area, <paramref name="current"/> marked.</summary>
    public static IComponent Bar(BaseAppOptions options, string current)
    {
        var items = new List<NavLink>();
        if (options.AiTab is { } tab) items.Add(new NavLink(tab.Path, tab.TextKey, current == tab.Path, tab.Icon));
        items.AddRange(new List<NavLink>
        {
            new(AiToolsPage.Address, "aimenu.tools", current == AiToolsPage.Address, Ic.Bolt),
            new(AiActivityPage.Address, "aimenu.activity", current == AiActivityPage.Address, Ic.Activity),
        });
        if (options.BaseApp.HasFlag(BasePageSet.Settings)) items.Add(new NavLink(AccessTokensPage.Address, "aimenu.tokens", current == AccessTokensPage.Address, Ic.Key));
        // the person's own switch for the AI and its calls a day (AiCard) is a tab of the area, not a block an app writes on its settings page (decision 859: the list page holds only entries)
        if (options.BaseApp.HasFlag(BasePageSet.Ai)) items.Add(new NavLink(AiCard.Address, "aimenu.use", current == AiCard.Address, Ic.Spark));
        return new Tabs("aimenu.title", [.. items]);
    }
}

/// <summary>The small button of a row of a list, as the reference draws it (<c>chip</c>): a link with a short word.</summary>
internal sealed class ChipLink(string href, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Gap(); h.Open(Tag.A); h.Class("chip"u8); h.Set(Attr.Href, href); h.T(labelKey); h.Close(Tag.A);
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
        if (href is not null) { Icon.WriteSmall(ref h, Ic.Right, "chev"); h.Close(Tag.A); } else h.Close(Tag.Div);
        h.Close(Tag.Li);
    }
}
