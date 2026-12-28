using Base.Core;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Stacks;

namespace DockerApp.Versions;

// Decision 89: the settings (.env) of a stack. They hold secrets, so neither service is a tool (a model never reads or writes a value), the read is marked secret and hands a secret's value only to the page that asked for exactly that variable.

/// <summary>The variables of the version that runs. A name that looks like a secret has no value unless the input names it in <c>Show</c>; the other values are given.</summary>
[NoTool("the settings of a stack hold secrets; a model never reads them (decision 89)")]
public sealed class ReadStackEnv(StackStore stacks, DeployDesk desk) : Service<StackEnvIn, EnvView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write") { Secret = true };

    protected override Error? Validate(StackEnvIn input) =>
        Checks.Stack(input.Stack) ?? (input.Show is not null && !ShapeOk(input.Show) || input.Name is not null && !ShapeOk(input.Name) ? Error.NotFound() : null);

    private static bool ShapeOk(string name) => name.Length is > 0 and <= 128 && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '-');

    protected override async ValueTask<Result<EnvView>> Run(Call<StackEnvIn> c)
    {
        if (await stacks.FindAsync(c.Sql, c.In.Stack, c.Ct) is not { } row) return Error.NotFound();
        if (row.CurrentVersion is not { } cv || await stacks.VersionAsync(c.Sql, row.Id, cv, c.Ct) is not { } version) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        var parsed = EnvFile.Parse(version.Env);
        // the last line of a name is the one Compose takes
        var vars = parsed.Vars.GroupBy(v => v.Name).Select(g => g.Last()).Where(v => c.In.Name is null || v.Name == c.In.Name);
        var rows = vars.Select(v => { var secret = ComposeModel.IsSecret(v.Name, v.Value); var shown = !secret || v.Name == c.In.Show; return new EnvRow(v.Name, shown ? v.Value : null, secret, secret && shown); }).ToList();
        if (c.In.Name is not null && rows.Count == 0) return Error.NotFound();
        var view = new EnvView(row.Name, cv, !EnvFile.IsBlank(version.Env), parsed.Why, rows, desk.HasHealthRow(row.Name)) { Services = ComposeModel.Parse(version.Compose).Model?.Services.Select(s => s.Name).ToList() ?? [] };
        if (c.In.Name is not { } name) return view;
        var without = ComposeModel.Unrefer(version.Compose, name);
        return view with { Listed = without != version.Compose, Places = ComposeModel.Naming(without, name) };
    }
}

/// <summary>Changes one variable of the settings (a new one also gets its line in the Compose file, decision 258) as the next version and rolls it out like an edit of the file (under the guard when the stack has a health check). The value goes into the sealed version and nowhere else; the note and the history name the variable only.</summary>
[NoTool("the settings of a stack hold secrets; a model never writes them (decision 89)")]
public sealed class SaveStackEnv(DeployDesk desk) : Service<EnvSaveInput, SaveResult>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(EnvSaveInput input)
    {
        var v = new Validator();
        if (Checks.Stack(input.Stack) is { } bad) return bad;
        v.OneOf("op", input.Op, EnvSaveInput.Ops);
        // a new variable has the strict name; the others only have to be one the file can hold
        if (input.Op == "add" ? !EnvFile.ValidName(input.Name) : input.Name is not { Length: > 0 and <= 128 } || !input.Name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '-')) v.Fail("name", Validator.NotValid);
        if (input.Op is "add" or "set" && !EnvFile.ValidValue(input.Value ?? "")) v.Fail("value", Validator.NotValid);
        return v.Error ?? Checks.Version(input.BaseVersion);
    }

    protected override async ValueTask<Result<SaveResult>> Run(Call<EnvSaveInput> c) =>
        await desk.SaveEnvAsync(Actor.Of(c.Caller), c.Client.Address, c.In, c.Caller.Via == Via.Browser, c.Ct);
}
