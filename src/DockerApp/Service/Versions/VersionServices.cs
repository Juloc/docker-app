using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Versions;

// Slice 4, editing a stack and its versions (decision 72). The text of a version is a file, never its settings (the .env text stays sealed: no service here reads or writes it except to carry it over to the next version). Writes are `docker.write`
// and Execute (they check with Compose and roll out); a person's click may change a core stack under its guard, an AI never (the deploy rules decide, DeployDesk.Refuse).

internal static class VersionBuild
{
    public static VersionRow Row(StackVersion v, int? current) =>
        new(v.Version, v.CreatedAt, v.AuthorKind, v.AuthorId, v.Note, v.Version == current, v.Digests.Values.OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault());
}

/// <summary>The versions of one stack, newest first. The file of a version is not in the list.</summary>
[Tool]
public sealed class ReadStackVersions(StackStore stacks, DeployDesk desk) : Service<StackName, VersionList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(StackName input) => Checks.Stack(input.Name);

    protected override async ValueTask<Result<VersionList>> Run(Call<StackName> c)
    {
        var (found, all) = await stacks.WithVersionsAsync(c.Sql, c.In.Name, c.Ct);
        if ((found ?? await stacks.FindAsync(c.Sql, c.In.Name, c.Ct)) is not { } row) return Error.NotFound();
        return new VersionList(row.Name, row.CurrentVersion, row.Kind, [.. all.Select(v => VersionBuild.Row(v, row.CurrentVersion))], desk.HasHealthRow(row.Name));
    }
}

/// <summary>One version's file, with the difference to the one that runs. A file can hold a secret that somebody wrote into it, so it is for the page, not a tool.</summary>
[NoTool("the file of a version can hold a secret that was written into it; a model reads a stack through list_stacks, read_stack_versions and preview_stack_text")]
public sealed class ReadStackVersion(StackStore stacks, DeployDesk desk) : Service<StackVersionIn, VersionView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(StackVersionIn input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);

    protected override async ValueTask<Result<VersionView>> Run(Call<StackVersionIn> c)
    {
        if (c.In.Version is not { } n) return Error.NotFound();
        var (row, both) = await stacks.WithVersionsAsync(c.Sql, c.In.Stack, c.Ct, n);              // that version and the one that runs, in one trip
        if (row is null || both.FirstOrDefault(v => v.Version == n) is not { } version) return Error.NotFound();
        var running = both.FirstOrDefault(v => v.Version == row.CurrentVersion);
        var all = LineDiff.Compute(running?.Compose ?? "", version.Compose);
        var (added, removed) = LineDiff.Counts(all);
        return new VersionView(row.Name, VersionBuild.Row(version, row.CurrentVersion), version.Compose, row.CurrentVersion, LineDiff.Hunks(all), added, removed, desk.HasHealthRow(row.Name));
    }
}

/// <summary>The file a stack is edited from (the version that runs) and the form of it. For the page: a file is shown whole.</summary>
[NoTool("the file of a version can hold a secret that was written into it; a model reads a stack through list_stacks, read_stack_versions and preview_stack_text")]
public sealed class ReadStackFile(StackStore stacks, DeployDesk desk) : Service<StackName, StackFile>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");
    protected override Error? Validate(StackName input) => Checks.Stack(input.Name);

    protected override async ValueTask<Result<StackFile>> Run(Call<StackName> c)
    {
        if (await stacks.FindAsync(c.Sql, c.In.Name, c.Ct) is not { } row) return Error.NotFound();
        if (row.CurrentVersion is not { } cv || await stacks.VersionAsync(c.Sql, row.Id, cv, c.Ct) is not { } version) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        var parsed = ComposeModel.Parse(version.Compose);
        return new StackFile(row.Name, row.Kind, VersionBuild.Row(version, cv), version.Compose, parsed.Why, parsed.Model?.Services ?? [], desk.HasHealthRow(row.Name));
    }
}

/// <summary>Looks at a new text of a stack's file: the check, the images that would change, the difference to the version that runs. Changes nothing.</summary>
[Tool(Main = true)]
public sealed class PreviewStackText(DeployDesk desk) : Service<StackTextInput, EditPreview>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackTextInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);
    protected override async ValueTask<Result<EditPreview>> Run(Call<StackTextInput> c) => await desk.PreviewAsync(c.In.Stack, c.In.Compose, c.In.BaseVersion, c.Caller.Via == Via.Browser, c.Ct);
}

/// <summary>The same for the form: what its fields come to as text, then the look at that text. A wrong field answers with the field's name (every wrong one at once).</summary>
[NoTool("the form is the page's: a model sends the whole file to PreviewStackText")]
public sealed class PreviewStackForm(DeployDesk desk) : Service<StackFormInput, EditPreview>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackFormInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);

    protected override async ValueTask<Result<EditPreview>> Run(Call<StackFormInput> c)
    {
        var text = await desk.FormToTextAsync(c.In.Stack, c.In.BaseVersion, c.In.Edits, c.Ct);
        return text.Ok ? await desk.PreviewAsync(c.In.Stack, text.Value!, c.In.BaseVersion, c.Caller.Via == Via.Browser, c.Ct) : text.Error!;
    }
}

/// <summary>Saves a new text as the next version and rolls it out (under the guard when the stack has a health check). The settings of the running version stay as they are. The version stays saved even when the roll-out does not go.</summary>
[Tool(Main = true)]
public sealed class SaveStackVersion(DeployDesk desk) : Service<StackSaveInput, SaveResult>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackSaveInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);
    protected override async ValueTask<Result<SaveResult>> Run(Call<StackSaveInput> c) =>
        await desk.SaveAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Compose, null, (c.In.Note ?? "").Trim(), c.In.BaseVersion, c.In.DumpTaken, c.Caller.Via == Via.Browser, "stack.edit", c.Ct);
}

/// <summary>Puts an old version back as a new version and rolls it out. History is never deleted.</summary>
[Tool]
public sealed class RestoreStackVersion(DeployDesk desk) : Service<RestoreInput, SaveResult>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(RestoreInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<SaveResult>> Run(Call<RestoreInput> c) =>
        await desk.RestoreAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, c.In.DumpTaken, c.Caller.Via == Via.Browser, c.Ct);
}
