using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;

namespace DockerApp.Machine;

/// <summary>
/// One stack: its containers with their state and load, what it takes together, its images, and the three actions for the whole stack (restart, start, stop), each confirmed with a fresh proof (the step-up of the service). The chips and the
/// numbers follow the machine live. A post starts the action as a background job and leads to its page.
/// </summary>
[Page("/stacks/{name}", "docker.read", MaxBody = 4096, KeepOnStepUp = ["do"])]
public sealed class StackPage(ReadMachine read, ReadLoad readLoad, StartAction start) : Page
{
    private MachineView _view = MachineView.NotRead;
    private LoadView _load = LoadView.NotRead;
    private StackView? _stack;
    private Show _show;
    private bool _canWrite;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _show = StackMath.ParseShow(c.Query("f"));
        _canWrite = c.Allows("docker.write");
        var machine = await c.Run(read, default);
        if (!machine.Ok) { c.Fail(machine.Error!); return; }
        _view = machine.Value;
        _stack = StackMath.Find(_view, _name);
        if (_stack is null) { c.Fail(Error.NotFound()); return; }
        var load = await c.Run(readLoad, default);
        if (load.Ok) _load = load.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(start, new StartActionInput("project", form.Get("do"), c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var apps = _name == StackMath.Apps;
        if (apps) page.Title("stack.apps"); else page.TitleOf(_name);
        page.Sub(apps ? "stack.sub_apps" : "stack.sub").Back("/");
        page.Add(new ProblemNotice(Form.Problem));
        if (_canWrite && !apps) page.Add(ActionButtons.Write("/stacks/" + _name, "stack.actions_note"));
        page.Add(new LiveRegion(LiveNames.RegionStack, StackPart.Address(_name, _show), LiveNames.StreamMachine, MachineBodies.Stack(_stack!, _load, _view, _show)));
    }
}

/// <summary>The three actions of a stack or a container as one row of buttons, and the line that says what they do and that each is confirmed. Every button posts to the page it stands on.</summary>
public static class ActionButtons
{
    public static IComponent Write(string action, string noteKey) =>
        new El(Tag.Div,
            new El(Tag.Div,
                new PostButton(action, "act.restart") { Kind = ButtonKind.Primary, Mini = false, IconName = "refresh", Fields = [("do", "restart")] },
                new PostButton(action, "act.start") { Kind = ButtonKind.Tonal, Mini = false, IconName = "bolt", Fields = [("do", "start")] },
                new PostButton(action, "act.stop") { Kind = ButtonKind.Danger, Mini = false, IconName = "power", Fields = [("do", "stop")] }).Class("chips"),
            KitParts.Quiet(Ic.Lock, new T(noteKey))).Class("stack");
}

/// <summary>The body of a stack's page on its own address.</summary>
[Part("/parts/stacks/{name}", "docker.read")]
public sealed class StackPart(ReadMachine read, ReadLoad readLoad) : Part
{
    private MachineView _view = MachineView.NotRead;
    private LoadView _load = LoadView.NotRead;
    private StackView? _stack;
    private Show _show;

    public static string Address(string name, Show show) => "/parts/stacks/" + name + (show == Show.All ? "" : "?f=" + StackMath.Word(show));

    public override async ValueTask Load(PageContext c)
    {
        _show = StackMath.ParseShow(c.Query("f"));
        var machine = await c.Run(read, default);
        if (!machine.Ok) { c.Fail(machine.Error!); return; }
        _view = machine.Value;
        _stack = StackMath.Find(_view, c.Route("name") ?? "");
        if (_stack is null) { c.Fail(Error.NotFound()); return; }
        var load = await c.Run(readLoad, default);
        if (load.Ok) _load = load.Value;
    }

    public override IComponent Define() => MachineBodies.Stack(_stack!, _load, _view, _show);
}
