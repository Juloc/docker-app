using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Versions;

// The settings page of a stack (decisions 89 and 264): what runs, service by service, and one change at a time. They hold secrets, so neither is a tool (a model never reads or writes a value), the read is marked secret and hands a secret's value only
// to the page that asked for exactly that variable.

/// <summary>The settings of the version that runs, or of what runs for a stack the app does not keep yet.</summary>
[NoTool("the settings of a stack hold secrets; a model never reads them (decision 89)")]
public sealed class ReadStackSettings(StackStore stacks, DeployDesk desk, AdoptDesk adopt, ExceptionStore exceptions) : Service<StackSettingsIn, StackSettingsView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write") { Secret = true };
    protected override Error? Validate(StackSettingsIn input) => Checks.Stack(input.Stack) ?? (input.Show is { Length: > 300 } ? Error.NotFound() : null);

    protected override async ValueTask<Result<StackSettingsView>> Run(Call<StackSettingsIn> c)
    {
        string compose, env;
        int? version = null;
        if (await stacks.FindAsync(c.Sql, c.In.Stack, c.Ct) is { } row)
        {
            if (row.CurrentVersion is not { } cv || await stacks.VersionAsync(c.Sql, row.Id, cv, c.Ct) is not { } found) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
            (compose, env, version) = (found.Compose, found.Env, cv);
        }
        else
        {
            if (await VersionBuild.UnkeptAsync(adopt, stacks, exceptions, c, c.In.Stack, personOnly: false) is not { } look) return Error.NotFound();
            (compose, env) = (look.Compose, look.Env);
        }
        var parsed = ComposeModel.Parse(compose);
        var view = new StackSettingsView(c.In.Stack, version, parsed.Why, EnvFile.Parse(env).Why,
            parsed.Model is { } model ? StackSettingsReader.Read(model, compose, env, c.In.Show) : new([], [], []), desk.HasHealthRow(c.In.Stack));
        if (c.In.Name is not { Length: > 0 and <= 128 } name) return view;
        var after = StackChanger.Apply(compose, env, new("var.remove", c.In.Service, name)).Compose ?? compose;
        return view with { Places = ComposeModel.Naming(after, name) };
    }
}

/// <summary>One change from a window: the next version of the stack, saved and rolled out at once. It asks first only when something would be lost or an older image would start (<see cref="SettingSaveInput.Sure"/> answers).</summary>
[NoTool("the settings of a stack hold secrets; a model never writes them (decision 89)")]
public sealed class SaveStackSetting(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db) : Service<SettingSaveInput, SettingSaved>
{
    /// <summary>How long a save waits for a roll-out, its own or the one before.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(25);

    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(SettingSaveInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);

    protected override async ValueTask<Result<SettingSaved>> Run(Call<SettingSaveInput> c)
    {
        var (stack, change, byClick) = (c.In.Stack, c.In.Change, c.Caller.Via == Via.Browser);
        // a change right after another one waits for the end of that roll-out instead of being refused
        for (var until = System.Diagnostics.Stopwatch.StartNew(); desk.Deploying(stack) && until.Elapsed < Patience;) await Task.Delay(250, c.Ct);
        var unkept = await VersionBuild.UnkeptAsync(adopt, stacks, exceptions, db, c, stack, personOnly: true);
        var basis = await desk.BasisAsync(stack, c.In.BaseVersion, byClick, c.Ct, unkept);
        if (!basis.Ok) return basis.Error!;
        var (number, compose, env) = basis.Value;
        var made = StackChanger.Apply(compose, env, change);
        if (made.Problem is { } problem)
        {
            if (problem is not ("invalid" or "required")) return Error.Conflict(problem, "That cannot be changed here.");
            var fields = new Validator();
            fields.Fail(made.Field ?? "value", problem == "required" ? Validator.Required : Validator.NotValid);
            return fields.Error!;
        }
        var preview = await desk.PreviewAsync(stack, made.Compose!, number > 0 ? number : null, byClick, c.Ct, unkept, made.Env);
        if (!preview.Ok) return preview.Error!;
        if (preview.Value!.Refusals.Count > 0) return new SettingSaved(null, preview.Value.Refusals, [], false);
        // (decision 233) what the change itself is about is not asked about: only what goes away beside it
        var intended = change.What.Split('.')[0] switch { "port" => "ports", "storage" => "volumes", _ => null };
        var loses = preview.Value.Warnings.Where(w => w.Rule == "takes_away" && w.Where != change.Service + " " + intended).Select(w => w.Where).ToList();
        var older = change.What == "program" && preview.Value.Changes.Any(i => StackChanger.Older(i.Old, i.New));
        if ((loses.Count > 0 || older) && !c.In.Sure) return new SettingSaved(null, [], loses, older);
        var (kept, refused) = await VersionBuild.KeptForSaveAsync(desk, adopt, stacks, exceptions, db, c, stack, made.Compose!, "", number > 0 ? number : null);
        if (refused is not null) return refused;
        var note = change.What switch { "var.add" => DeployDesk.EnvNote("add", change.Name!), "var.set" => DeployDesk.EnvNote("set", change.Name!), "var.remove" => DeployDesk.EnvNote("remove", change.Name!), _ => "" };
        var saved = await desk.SaveAsync(Actor.Of(c.Caller), c.Client.Address, stack, made.Compose!, made.Env, note, kept, byClick, change.What.StartsWith("var.", StringComparison.Ordinal) ? "stack.env" : "stack.setting", c.Ct);
        if (!saved.Ok) return saved.Error!;
        // the page that follows shows what runs, so it waits for it: seconds for a new setting; an image that is still loading goes on by itself
        string? end = null;
        if (saved.Value!.Deploy is { } deploy)
            for (var until = System.Diagnostics.Stopwatch.StartNew(); until.Elapsed < Patience; await Task.Delay(250, c.Ct))
            {
                var now = desk.Status(deploy.Job);
                if (now is { Ok: true, Value.State: "running" }) continue;
                end = now.Ok ? now.Value!.State : null;
                break;
            }
        return new SettingSaved(saved.Value, [], [], false) { End = end };
    }
}
