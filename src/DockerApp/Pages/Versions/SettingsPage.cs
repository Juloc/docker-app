using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Deploy;
using DockerApp.Drift;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Versions;

/// <summary>Where the pages of a stack's settings lie.</summary>
internal static class SettingsAddress
{
    public static string Stack(string stack) => "/stacks/" + Uri.EscapeDataString(stack);
    public static string Of(string stack) => Stack(stack) + "/settings";
    public static string Text(string stack) => Stack(stack) + "/text";

    public static string Change(string stack, string what, string? service = null, string? name = null, int? index = null, bool remove = false, bool reach = false)
    {
        var query = new List<string>(4);
        if (service is not null) query.Add("svc=" + Uri.EscapeDataString(service));
        if (name is not null) query.Add("var=" + Uri.EscapeDataString(name));
        if (index is { } i) query.Add("i=" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (remove) query.Add("remove=1");
        if (reach) query.Add("reach=1");
        return Stack(stack) + "/change/" + what + (query.Count > 0 ? "?" + string.Join('&', query) : "");
    }
}

/// <summary>The notes after a save and where it leads.</summary>
internal static class Saved
{
    public static string Hint(SaveResult s) => s.Outcome == "nothing_changed" ? "edit.nothing_changed" : s.Deploy is { Guarded: true } ? "edit.saved_guarded" : "edit.saved";

    /// <summary>After a change that waited for its roll-out: it runs, it did not start (then the versions, with the way back), or it is still on its way.</summary>
    public static PageResult Lead(SettingSaved s, string stack) => s.End switch
    {
        "ok" => PageResult.Redirect(SettingsAddress.Of(stack), "set.runs"),
        null => Lead(s.Saved!, stack),
        _ => PageResult.Redirect(SettingsAddress.Stack(stack) + "?tab=versions", "env.saved_not_rolled"),
    };

    public static PageResult Lead(SaveResult s, string stack) =>
        s.DeployError is null ? PageResult.Redirect(SettingsAddress.Of(stack), Hint(s)) : PageResult.Redirect(SettingsAddress.Stack(stack) + "?tab=versions", "env.saved_not_rolled");
}

/// <summary>What the check says, in plain words and base's notices: a refusal with the key that allows it where one could (decision 257), and what a roll-out would take away.</summary>
internal static class Findings
{
    public static IEnumerable<IComponent> Refused(string stack, IEnumerable<Finding> refusals, IComponent? line = null) => refusals.Select(f =>
    {
        IComponent words = new Sequence().Add(new Text(f.Where.Replace(':', ' ') + ": ")).Add(new T("compose." + f.Family));
        IComponent? detail = f.Needs is { } n ? DockerApp.Exceptions.ExceptionBodies.Sentence(n) : null;
        if (line is not null) detail = detail is null ? line : new Sequence().Add(line).Add(new Text(" ")).Add(detail);
        IComponent? allow = f.Needs is { } need ? new LinkButton(DockerApp.Exceptions.ExceptionBodies.AskAddress(stack, need, "edit"), "exceptions.allow", ButtonKind.Tonal) { IconName = "check" } : null;
        return (IComponent)Notice.State(NoticeKind.Danger, words, detail, allow);
    });

    /// <summary>What the stack is not allowed yet, as the question the key "Allow and save" answers (decision 265): said once each, without the words of the check.</summary>
    public static IComponent Asked(IReadOnlyList<DockerApp.Stacks.StackException> needs) => Notice.State(NoticeKind.Warn, new T("set.allow.head"),
        new El(Tag.Div, [.. needs.Select(n => (IComponent)new El(Tag.P, DockerApp.Exceptions.ExceptionBodies.Sentence(n)))]));

    public static IComponent Taken(IReadOnlyList<string> words) => Notice.State(NoticeKind.Warn, new T("set.loses"), new Text(string.Join(", ", words)));
}

/// <summary>
/// What a page says when the app cannot take over what runs because an exception is missing (decision 257): one notice for each, what the stack uses and the key that leads to the question of the exception. The app never allows anything by itself.
/// </summary>
internal static class MissingExceptions
{
    public static IEnumerable<IComponent> Notices(string stack, IReadOnlyList<StackException> needs) => needs.Select(need =>
    {
        var key = "edit.needs." + need.Kind + (need.Kind == "bind_mount" ? need.ReadOnly ? "_ro" : "_rw" : "");
        IComponent detail = new T("edit.needs.why");
        // two services with two images need one each: the image tells them apart
        if (needs.Count(n => (n.Kind, n.Value, n.Target) == (need.Kind, need.Value, need.Target)) > 1) detail = new Sequence().Add(detail).Add(new Text(" ")).Add(DockerApp.Exceptions.ExceptionBodies.ImageLine(need));
        return (IComponent)Notice.State(NoticeKind.Warn, new Say(key, ("value", need.Value), ("target", need.Target ?? "")), detail,
            new LinkButton(DockerApp.Exceptions.ExceptionBodies.AskAddress(stack, need, "edit"), "exceptions.allow", ButtonKind.Tonal) { IconName = "check" });
    });

    /// <summary>The error of a refused save says the same thing with less: the notices stand for it.</summary>
    public static bool Says(IReadOnlyList<StackException> needs, Error? problem) => needs.Count > 0 && problem?.Code == "running_newer";
}

/// <summary>
/// The settings of a stack (decision 264): per service what it gets (variables, storage, ports, program), each in a set-in tray of raised rows with its own keys; every change is a window over this page. The page's own actions add a variable, a storage
/// place or a port, or open the file as text.
/// </summary>
[Page("/stacks/{name}/settings", "docker.write"), Budget(Kb = 200, Trips = 4)]
public sealed class StackSettingsPage(ReadStackSettings read, StackHeads heads, DockerApp.Exceptions.ReadExceptions readExceptions, TakeRunningForEdit take, DockerApp.Updates.UpdateScanner updates) : Page
{
    private string _name = "";
    private StackSettingsView? _view;
    private StackLine? _head;
    private DockerApp.Stacks.ExceptionList? _exceptions;
    private IReadOnlyList<ImageGap> _gaps = [];
    private IReadOnlyList<StackException> _needs = [];

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var taken = await c.Run(take, new StackName(_name));            // what runs becomes the stored version first (decision 213)
        _gaps = taken.Ok ? taken.Value!.Gaps : [];
        _needs = taken.Ok ? taken.Value!.Needs : [];
        var result = await c.Run(read, new StackSettingsIn(_name, c.Query("show")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        _head = heads.Of(_name, null, _view.Version);
        var held = await c.Run(readExceptions, new StackName(_name));
        if (held.Ok) _exceptions = held.Value;
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        StackHead.Apply(page, _name, _head, true, "settings");
        page.Add(new ProblemNotice(Form.Problem));
        foreach (var notice in MissingExceptions.Notices(_name, _needs)) page.Add(notice);
        // why the updates page leads here, and what to do (decision 261)
        if (updates.Current.Blocked(_name) is { } hold) page.Add(new Notice("warn", new T(hold.State == "side_file_missing" ? "edit.why.side" : "edit.why.file")));
        foreach (var gap in _needs.Count > 0 ? [] : _gaps) page.Add(new Notice("warn", new Say("edit.running_newer", ("service", gap.Service), ("stored", gap.Stored), ("runs", gap.Runs))));
        if (v.Version is null) page.Add(new Notice("info", new T("edit.unkept_file")));

        var actions = new List<IComponent>();
        // one key for everything that can be added: its window asks what
        if (v.Why is null) actions.Add(new LinkButton(SettingsAddress.Change(_name, "var"), "set.act.add", ButtonKind.Primary) { IconName = Ic.Plus });
        actions.Add(new LinkButton(SettingsAddress.Text(_name), "set.act.text", ButtonKind.Quiet) { IconName = Ic.Code });

        if (v.Why is not null) page.Add(new Notice("info", new T("edit.text_only"), new Text(" "), new T("edit.why." + v.Why)));
        if (v.EnvWhy is not null) page.Add(new Notice("warn", new T("env.why." + v.EnvWhy)));
        var services = v.Settings.Services;
        var several = services.Count > 1;
        foreach (var s in services)
        {
            if (several) page.Add(new El(Tag.H2, new Text(s.Name)));
            page.Add(Environment(s, several ? [] : v.Settings.Loose, several));
            page.Add(Storage(s));
            page.Add(Ports(s));
            page.Add(Program(s));
        }
        if (several && v.Settings.Loose.Count > 0) page.Add(Loose(v.Settings.Loose));
        if (_exceptions is { Rows.Count: > 0 }) page.Add(new El(Tag.Div, DockerApp.Exceptions.ExceptionBodies.List(_exceptions, true)).Set(Attr.Id, "exceptions"));
        page.Add(new ActionBar(null, null, [.. actions]) { Pill = true });
    }

    // the sign and the word of a tray on one line
    private static IComponent Heading(string icon, string titleKey) => new QuietLine(icon, new El(Tag.B, new T(titleKey)));

    // a set-in tray of raised rows: one line each on a computer, two on a phone; the keys of a row at its end
    private static IComponent Tray<TRow>(string titleKey, string icon, IReadOnlyList<TRow> rows, Column<TRow>[] columns, Cell<TRow>? keys, string emptyKey, bool locked) =>
        rows.Count == 0
            ? new Card(null, Heading(icon, titleKey), new QuietLine(locked ? Ic.Lock : Ic.Info, new T(locked ? "set.locked" : emptyKey)))
            : new Table<TRow>(rows, columns, emptyKey) { Explorer = true, LabelKey = titleKey, Head = Heading(icon, titleKey), Actions = keys, ShowActionsOnPhone = true };

    // the small key of a row, the table's own: the address comes whole, the last part ("k") only fills the place where the table writes a row's key
    private static void Key(ref Html h, string href, string labelKey, string icon, bool window = true) =>
        RowAction.Link(ref h, href + (href.Contains('?') ? "&k=" : "?k="), "1", "", labelKey, icon, dialog: window);

    private sealed record VariableRow(SettingVar Var, string? Service, bool Editable);

    private IComponent Environment(SettingService s, IReadOnlyList<SettingVar> loose, bool several) =>
        Variables("set.env", [.. s.Variables.Select(x => new VariableRow(x, s.Name, s.VariablesEditable)), .. loose.Select(x => new VariableRow(x, null, true))], !s.VariablesEditable);

    private IComponent Loose(IReadOnlyList<SettingVar> loose) => Variables("set.env.loose", [.. loose.Select(x => new VariableRow(x, null, true))], false);

    private IComponent Variables(string titleKey, IReadOnlyList<VariableRow> rows, bool locked)
    {
        Column<VariableRow>[] columns =
        [
            new("env.field.name", static (ref Html h, VariableRow r) => new MonoText(r.Var.Name).Write(ref h)) { Wrap = true },
            new("env.field.value", (ref Html h, VariableRow r) =>
            {
                if (r.Var.Value is null) h.Text(TextDots.Dots);
                else if (r.Var.Value.Length == 0) h.T("set.env.empty_value");
                else new MonoText(r.Var.Value).Write(ref h);
                if (!r.Var.Arrives) { h.Text(" "); Badge.Gone("set.not_arriving").Write(ref h); h.Text(" "); Reach(ref h, r.Var.Name); }
            }) { Wrap = true },
        ];
        return Tray(titleKey, Ic.List, rows, columns, VariableKeys, "set.env.none", locked);
    }

    private void VariableKeys(ref Html h, VariableRow r)
    {
        var (v, service) = (r.Var, r.Service);
        if (!v.Secret) RowAction.Gap(ref h);
        else if (v.Shown) Key(ref h, SettingsAddress.Of(_name), "env.hide", Ic.EyeOff, false);
        else Key(ref h, SettingsAddress.Of(_name) + "?show=" + Uri.EscapeDataString((service ?? "") + "/" + v.Name), "env.show", Ic.Eye, false);
        if (!r.Editable || _view!.EnvWhy is not null) return;
        Key(ref h, SettingsAddress.Change(_name, "var", service, v.Name), "env.change", Ic.Edit);
        Key(ref h, SettingsAddress.Change(_name, "var", service, v.Name, remove: true), "env.remove", Ic.Trash);
    }

    // one service: the key adds the value at once; several: the window asks which one
    private void Reach(ref Html h, string name)
    {
        if (_view!.Settings.Services is [var only])
            new PostButton(SettingsAddress.Change(_name, "var"), "set.reach") { Fields = [("do", "reach"), ("svc", only.Name), ("var", name), ("base", Version())], IconName = Ic.Plus, Mini = true, Kind = ButtonKind.Tonal }.Write(ref h);
        else new LinkButton(SettingsAddress.Change(_name, "var", name: name, reach: true), "set.reach", ButtonKind.Tonal) { IconName = Ic.Plus, Mini = true }.Write(ref h);
    }

    private string Version() => _view!.Version?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

    private sealed record MountRow(SettingMount Mount, string Service);

    private IComponent Storage(SettingService s)
    {
        Column<MountRow>[] columns =
        [
            new("set.storage.col", static (ref Html h, MountRow r) =>
            {
                var m = r.Mount;
                if (m.Source.Length == 0) h.T("set.storage.nameless");
                else { h.T(m.Folder ? "set.storage.folder" : "set.storage.own"); h.Text(" "); new MonoText(m.Source).Write(ref h); }
            }) { Wrap = true },
            new("set.storage.target", static (ref Html h, MountRow r) =>
            {
                new MonoText(r.Mount.Target).Write(ref h);
                if (r.Mount.ReadOnly) { h.Text(" · "); h.T("set.storage.ro"); }
            }) { Wrap = true },
        ];
        return Tray("set.storage", Ic.Disk, (s.Mounts ?? []).Select(m => new MountRow(m, s.Name)).ToList(), columns, (ref Html h, MountRow r) =>
        {
            Key(ref h, SettingsAddress.Change(_name, "storage", r.Service, index: r.Mount.Index), "env.change", Ic.Edit);
            Key(ref h, SettingsAddress.Change(_name, "storage", r.Service, index: r.Mount.Index, remove: true), "env.remove", Ic.Trash);
        }, "set.storage.none", s.Mounts is null);
    }

    private sealed record PortRow(SettingPort Port, string Service);

    private IComponent Ports(SettingService s)
    {
        Column<PortRow>[] columns =
        [
            new("set.port.col", static (ref Html h, PortRow r) => new MonoText((r.Port.Host.Length > 0 ? r.Port.Host : "–") + " → " + r.Port.Container + (r.Port.Protocol.Length > 0 ? "/" + r.Port.Protocol : "")).Write(ref h)),
            new("set.port.reach", static (ref Html h, PortRow r) =>
            {
                if (r.Port.OwnOnly) h.T("set.port.own");
                else if (r.Port.Address is "" or "0.0.0.0") h.T("set.port.net");
                else new TWith("set.port.address", "address", r.Port.Address).Write(ref h);
            }) { Wrap = true },
        ];
        return Tray("set.ports", Ic.Plug, (s.Ports ?? []).Select(p => new PortRow(p, s.Name)).ToList(), columns, (ref Html h, PortRow r) =>
        {
            Key(ref h, SettingsAddress.Change(_name, "port", r.Service, index: r.Port.Index), "env.change", Ic.Edit);
            Key(ref h, SettingsAddress.Change(_name, "port", r.Service, index: r.Port.Index, remove: true), "env.remove", Ic.Trash);
        }, "set.ports.none", s.Ports is null);
    }

    private sealed record ProgramRow(string Name, string Version, string Restart, string Service, bool Editable);

    private IComponent Program(SettingService s)
    {
        var (name, version) = Parts(s.Image);
        var restart = "set.restart." + (s.Restart.Length == 0 ? "none" : s.Restart.StartsWith("on-failure", StringComparison.Ordinal) ? "on-failure" : s.Restart);
        Column<ProgramRow>[] columns =
        [
            new("set.program.col", static (ref Html h, ProgramRow r) => { if (r.Name.Length > 0) new MonoText(r.Name).Write(ref h); else h.T("set.program.no_image"); }) { Wrap = true },
            new("set.program.version", static (ref Html h, ProgramRow r) => new MonoText(r.Version.Length > 0 ? r.Version : "–").Write(ref h)),
            new("set.program.restart", static (ref Html h, ProgramRow r) => h.T(r.Restart)) { Wrap = true },
        ];
        return Tray("set.program", Ic.Package, [new ProgramRow(name, version, restart, s.Name, s.ImageEditable || s.RestartEditable)], columns, (ref Html h, ProgramRow r) =>
        {
            if (r.Editable) Key(ref h, SettingsAddress.Change(_name, "program", r.Service), "env.change", Ic.Edit);
        }, "set.program.no_image", false);
    }

    // "registry.example.com/team/app:1.2" as "app" and "1.2"; where it comes from stands in the window
    private static (string Name, string Version) Parts(string image)
    {
        var at = image.IndexOf('@');
        var plain = at >= 0 ? image[..at] : image;
        var last = plain[(plain.LastIndexOf('/') + 1)..];
        var colon = last.LastIndexOf(':');
        return colon < 0 ? (last, "") : (last[..colon], last[(colon + 1)..]);
    }
}

/// <summary>The addresses of the old editor (form, text, Env tab): they lead to the settings and to the text page.</summary>
[Page("/stacks/{name}/edit", "docker.write")]
public sealed class StackEditPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        var name = c.Route("name") ?? "";
        c.Redirect(c.Query("tab") == "text" ? SettingsAddress.Text(name) : SettingsAddress.Of(name));
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}

/// <summary>The old pages of a variable lead to the settings.</summary>
[Page("/stacks/{name}/env/{**rest}", "docker.write")]
public sealed class StackEnvOldPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect(SettingsAddress.Of(c.Route("name") ?? ""));
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
