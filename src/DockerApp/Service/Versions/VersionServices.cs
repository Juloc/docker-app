using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Versions;

// Slice 4, editing a stack and its versions (decision 72). The text of a version is a file, never its settings (the .env text stays sealed: no service here reads or writes it except to carry it over to the next version). Writes are `docker.write`
// and Execute (they check with Compose and roll out); a person's click may change a core stack under its guard, an AI never (the deploy rules decide, DeployDesk.Refuse).

internal static class VersionBuild
{
    /// <summary>What runs of a live stack that the app does not keep, for the read-only page and the first edit (F32). Null when the stack is kept, not live, or the caller is no person in the browser (a tool never edits a stack that is not kept).</summary>
    public static async Task<Unkept?> UnkeptAsync<T>(AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, Call<T> c, string name, bool personOnly)
    {
        if (personOnly && c.Caller.Via != Via.Browser) return null;
        if (await stacks.FindAsync(c.Sql, name, c.Ct) is not null) return null;
        return Of(await adopt.OneAsync(name, await exceptions.GrantsAsync(c.Sql, name, c.Ct), c.Ct));
    }

    /// <summary>The same for an execute service, which has no c.Sql: it reads on its own connection.</summary>
    public static async Task<Unkept?> UnkeptAsync<T>(AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db, Call<T> c, string name, bool personOnly)
    {
        if (personOnly && c.Caller.Via != Via.Browser) return null;
        await using var sql = await SqlTx.BeginAsync(db, c.Ct);
        if (await stacks.FindAsync(sql, name, c.Ct) is not null) return null;
        return Of(await adopt.OneAsync(name, await exceptions.GrantsAsync(sql, name, c.Ct), c.Ct));
    }

    /// <summary>The first save of a live stack that is not kept takes it over as it runs (decision 103), then saves the next version; only a person in the browser. The version the save starts from, or why not.</summary>
    public static async Task<(int? Basis, Error? Refused)> KeptForSaveAsync<T>(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db, Call<T> c, string stack, string compose, string? note, int? basis)
    {
        if (c.Caller.Via != Via.Browser || stack == ComposeContext.SelfStack) return (basis, null);
        await using (var look = await SqlTx.BeginAsync(db, c.Ct))
            if (await stacks.FindAsync(look, stack, c.Ct) is not null) return (basis, null);
        // what the save would refuse is refused before the take-over, which commits and writes the files
        var unkept = await UnkeptAsync(adopt, stacks, exceptions, db, c, stack, personOnly: true);
        if (desk.RefuseSave(Actor.Of(c.Caller), stack, compose, null, (note ?? "").Trim(), true, true, unkept?.Kind) is { } refused) return (null, refused);
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        var taken = await adopt.TakeOverForEditAsync(tx, Actor.Of(c.Caller), true, stack, c.Ct);
        if (!taken.Ok) return (null, taken.Error!);
        await tx.CommitAsync(c.Ct);
        return (null, null);
    }

    private static Unkept? Of((DockerApp.Adopt.Analysis? Item, string? Error) r) => r.Error is null && r.Item is not null ? new Unkept(r.Item.Compose, r.Item.Env, r.Item.Kind, r.Item.Source.Rebuilt) : null;

    public static VersionRow Row(StackVersion v, int? current) =>
        new(v.Version, v.CreatedAt, v.AuthorKind, v.AuthorId, v.Note, v.Version == current, v.Digests.Values.OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault());
}

/// <summary>The versions of one stack, newest first. The file of a version is not in the list.</summary>
[Tool(Main = true)]
public sealed class ReadStackVersions(StackStore stacks, DeployDesk desk, DockerApp.Copies.PointStore points) : Service<StackName, VersionList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };
    protected override Error? Validate(StackName input) => Checks.Stack(input.Name);

    protected override async ValueTask<Result<VersionList>> Run(Call<StackName> c)
    {
        var (found, all) = await stacks.WithVersionsAsync(c.Sql, c.In.Name, c.Ct);
        if ((found ?? await stacks.FindAsync(c.Sql, c.In.Name, c.Ct)) is not { } row) return Error.NotFound();
        // the versions that a backup point from before an update leads back to (decision 187): the row menu offers the data with them
        var back = row.CurrentVersion is { } cur && !desk.IsCore(row.Name, row.Kind) ? await points.BeforeAsync(c.Sql, row.Name, cur, c.Ct) : [];
        return new VersionList(row.Name, row.CurrentVersion, row.Kind, [.. all.Select(v => VersionBuild.Row(v, row.CurrentVersion) with { Point = back.Contains(v.Version) })], desk.HasHealthRow(row.Name), row.Address, row.Reach);
    }
}

/// <summary>One version's file, with the difference to the one that runs. A file can hold a secret that somebody wrote into it, so it is for the page, not a tool.</summary>
[NoTool("the file of a version can hold a secret that was written into it; a model reads a stack through list_stacks, read_stack_versions and preview_stack_text")]
public sealed class ReadStackVersion(StackStore stacks, DeployDesk desk) : Service<StackVersionIn, VersionView>
{
    // the file is shown as it is written, secrets in it included (the form of the edit page masks them): only a person who may write sees it
    public override ServiceInfo Info => new(Op.Read, "docker.write");
    protected override Error? Validate(StackVersionIn input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);

    protected override async ValueTask<Result<VersionView>> Run(Call<StackVersionIn> c)
    {
        if (c.In.Version is not { } n) return Error.NotFound();
        var (row, both) = await stacks.WithVersionsAsync(c.Sql, c.In.Stack, c.Ct, n);              // that version and the one that runs, in one trip
        if (row is null || both.FirstOrDefault(v => v.Version == n) is not { } version) return Error.NotFound();
        var running = both.FirstOrDefault(v => v.Version == row.CurrentVersion);
        var all = LineDiff.Compute(running?.Compose ?? "", version.Compose);
        var (added, removed) = LineDiff.Counts(all);
        // a point made when this very step was done forward: the way back may take the data with it (decision 187)
        var point = row.CurrentVersion is { } cur && cur != n && !desk.IsCore(row.Name, row.Kind) ? await desk.PointForAsync(row.Name, n, c.Ct) : null;
        return new VersionView(row.Name, VersionBuild.Row(version, row.CurrentVersion), version.Compose, row.CurrentVersion, LineDiff.Hunks(all), added, removed, desk.HasHealthRow(row.Name), point?.CreatedAt);
    }
}

/// <summary>The file a stack is edited from (the version that runs) and the form of it. For the page: a file is shown whole.</summary>
[NoTool("the file of a version can hold a secret that was written into it; a model reads a stack through list_stacks, read_stack_versions and preview_stack_text")]
public sealed class ReadStackFile(StackStore stacks, DeployDesk desk, AdoptDesk adopt, ExceptionStore exceptions) : Service<StackName, StackFile>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");
    protected override Error? Validate(StackName input) => Checks.Stack(input.Name);

    protected override async ValueTask<Result<StackFile>> Run(Call<StackName> c)
    {
        if (await stacks.FindAsync(c.Sql, c.In.Name, c.Ct) is not { } row)
        {
            // a live stack that is not kept (F32): what runs now, read from its file or rebuilt from the containers; the first edit takes it over
            if (await VersionBuild.UnkeptAsync(adopt, stacks, exceptions, c, c.In.Name, personOnly: false) is not { } look) return Error.NotFound();
            var model = ComposeModel.Parse(look.Compose);
            return new StackFile(c.In.Name, look.Kind, new VersionRow(0, default, "adopt", "", "", true, null), look.Compose, model.Why, model.Model?.Services ?? [], false, Kept: false, Rebuilt: look.Rebuilt);
        }
        if (row.CurrentVersion is not { } cv || await stacks.VersionAsync(c.Sql, row.Id, cv, c.Ct) is not { } version) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        var parsed = ComposeModel.Parse(version.Compose);
        return new StackFile(row.Name, row.Kind, VersionBuild.Row(version, cv), version.Compose, parsed.Why, parsed.Model?.Services ?? [], desk.HasHealthRow(row.Name));
    }
}

/// <summary>The services that run another image than the stored version, when the running state cannot be read (decision 214), and the exceptions that alone keep it from being taken over (decision 257).</summary>
public sealed record RunningImages(IReadOnlyList<ImageGap> Gaps, IReadOnlyList<StackException> Needs);

/// <summary>The edit pages' own step before they read a stack's file or settings (decision 213): what runs becomes the stored version, so an edit never starts from an image that no longer runs.</summary>
[NoTool("the pages' own step before they read a file for an edit; a tool's save is refused stale_base when the stack changed outside")]
public sealed class TakeRunningForEdit(DeployDesk desk) : Service<StackName, RunningImages>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(StackName input) => Checks.Stack(input.Name);

    protected override async ValueTask<Result<RunningImages>> Run(Call<StackName> c)
    {
        var found = await desk.TakeRunningAsync(Actor.Of(c.Caller), c.In.Name, c.Ct);
        return new RunningImages(found.Gaps ?? [], found.Needs);
    }
}

/// <summary>Looks at a new text of a stack's file: the check, the images that would change, the difference to the version that runs. Changes nothing.</summary>
[Tool(Main = true)]
public sealed class PreviewStackText(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db) : Service<StackTextInput, EditPreview>
{
    // it changes nothing that stays (a scratch copy for the Compose check, then gone): a read; the right stays docker.write because the text can show a file's settings (masked for an AI)
    public override ServiceInfo Info => new(Op.Read, "docker.write") { GoesOut = false, ForeignText = true };
    protected override Error? Validate(StackTextInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);
    protected override async ValueTask<Result<EditPreview>> Run(Call<StackTextInput> c)
    {
        var preview = await desk.PreviewAsync(c.In.Stack, c.In.Compose, c.In.BaseVersion, c.Caller.Via == Via.Browser, c.Ct, await VersionBuild.UnkeptAsync(adopt, stacks, exceptions, db, c, c.In.Stack, personOnly: true));
        if (!preview.Ok || c.Caller.Via == Via.Browser) return preview;
        // an AI sees the text and the difference with the stack's secrets hidden (decision 179); the person's page shows them as they are
        var mask = await MaskSources.ForStackAsync(stacks, db, c.In.Stack, c.In.Compose, c.Ct);
        var text = mask.Apply(preview.Value!.Compose);
        var lines = preview.Value.Diff.Select(d => mask.Apply(d.Text)).ToList();
        return preview.Value with { Compose = text.Text, Diff = [.. preview.Value.Diff.Select((d, i) => d with { Text = lines[i].Text })], Masked = text.Count + lines.Sum(l => l.Count) };
    }
}

/// <summary>The same for the form: what its fields come to as text, then the look at that text. A wrong field answers with the field's name (every wrong one at once).</summary>
[NoTool("the form is the page's: a model sends the whole file to PreviewStackText")]
public sealed class PreviewStackForm(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db, SecretBox secrets) : Service<StackFormInput, EditPreview>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackFormInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);

    protected override async ValueTask<Result<EditPreview>> Run(Call<StackFormInput> c)
    {
        var unkept = await VersionBuild.UnkeptAsync(adopt, stacks, exceptions, db, c, c.In.Stack, personOnly: true);
        var text = await desk.FormToTextAsync(c.In.Stack, c.In.BaseVersion, c.In.Edits, c.Ct, unkept);
        if (!text.Ok) return text.Error!;
        var (compose, settings) = text.Value;
        var preview = await desk.PreviewAsync(c.In.Stack, compose, c.In.BaseVersion, c.Caller.Via == Via.Browser, c.Ct, unkept, settings);
        return preview.Ok && settings.Count > 0 ? preview.Value! with { Sealed = SealedSettings.Seal(secrets, c.In.Stack, settings) } : preview;
    }
}

/// <summary>
/// The form's new values between "Check" and "Save" (decision 258): sealed with the base's <see cref="SecretBox"/> and bound to the stack, so a secret the person typed is not written back into the page and nobody else can make one.
/// </summary>
internal static class SealedSettings
{
    private static readonly Guid Purpose = new("7c1d0f0a-6a0e-4d0b-9a55-5f3f2b0a2e58");

    private sealed record Held(string Stack, IReadOnlyList<EnvSetting> Settings);

    public static string Seal(SecretBox secrets, string stack, IReadOnlyList<EnvSetting> settings) => secrets.SealText(JsonSerializer.Serialize(new Held(stack, settings)), Purpose);

    public static IReadOnlyList<EnvSetting>? Open(SecretBox secrets, string stack, string value) =>
        secrets.OpenText(value, Purpose) is { } text && JsonSerializer.Deserialize<Held>(text) is { } held && held.Stack == stack ? held.Settings : null;
}

/// <summary>A look at a text the form made that still carries its new values (back to the text, then check again).</summary>
[NoTool("the settings of a stack hold secrets; a model never writes them (decision 89)")]
public sealed class PreviewStackSealed(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db, SecretBox secrets) : Service<StackSealedInput, EditPreview>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackSealedInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion);

    protected override async ValueTask<Result<EditPreview>> Run(Call<StackSealedInput> c)
    {
        if (SealedSettings.Open(secrets, c.In.Stack, c.In.Sealed) is not { } settings) return Error.Invalid("invalid", "That is not a step of the edit.");
        var preview = await desk.PreviewAsync(c.In.Stack, c.In.Compose, c.In.BaseVersion, c.Caller.Via == Via.Browser, c.Ct, await VersionBuild.UnkeptAsync(adopt, stacks, exceptions, db, c, c.In.Stack, personOnly: true), settings);
        return preview.Ok ? preview.Value! with { Sealed = c.In.Sealed } : preview;
    }
}

/// <summary>Saves the text the form made together with its new values as the next version, and rolls it out.</summary>
[NoTool("the settings of a stack hold secrets; a model never writes them (decision 89)")]
public sealed class SaveStackSealed(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db, SecretBox secrets) : Service<StackSealedInput, SaveResult>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");
    protected override Error? Validate(StackSealedInput input) =>
        Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion) ?? (DeployDesk.IsOwnNote((input.Note ?? "").Trim()) ? Error.Invalid("invalid", "A note may not start with rollback: or env:.") : null);

    protected override async ValueTask<Result<SaveResult>> Run(Call<StackSealedInput> c)
    {
        if (SealedSettings.Open(secrets, c.In.Stack, c.In.Sealed) is not { } settings) return Error.Invalid("invalid", "That is not a step of the edit.");
        var (basis, refused) = await VersionBuild.KeptForSaveAsync(desk, adopt, stacks, exceptions, db, c, c.In.Stack, c.In.Compose, c.In.Note, c.In.BaseVersion);
        if (refused is not null) return refused;
        var (row, current) = await desk.CurrentAsync(c.In.Stack, c.Ct);
        if (row is null || current is null) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        if (basis is { } from && from != current.Version) return Error.Conflict("stale_base", "The stack has changed since this edit started.");
        if (DeployDesk.WithSettings(current.Env, settings) is not { } env) return DeployDesk.EnvTextOnly;
        return await desk.SaveAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Compose, env, (c.In.Note ?? "").Trim(), current.Version, c.Caller.Via == Via.Browser, "stack.edit", c.Ct);
    }
}

/// <summary>Saves a new text as the next version and rolls it out (under the guard when the stack has a health check). The settings of the running version stay as they are. The version stays saved even when the roll-out does not go.</summary>
[Tool(Main = true)]
public sealed class SaveStackVersion(DeployDesk desk, AdoptDesk adopt, StackStore stacks, ExceptionStore exceptions, NpgsqlDataSource db) : Service<StackSaveInput, SaveResult>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, ForeignText = true, Danger = Danger.Dangerous };      // runs a text nobody reviewed (decision 209)

    // the notes the app writes itself ("rollback:N", "env:...") are shown in words: a free note may not look like one
    protected override Error? Validate(StackSaveInput input) =>
        Checks.Stack(input.Stack) ?? Checks.Version(input.BaseVersion) ?? (DeployDesk.IsOwnNote((input.Note ?? "").Trim()) ? Error.Invalid("invalid", "A note may not start with rollback: or env:.") : null);
    protected override async ValueTask<Result<SaveResult>> Run(Call<StackSaveInput> c)
    {
        var (basis, refused) = await VersionBuild.KeptForSaveAsync(desk, adopt, stacks, exceptions, db, c, c.In.Stack, c.In.Compose, c.In.Note, c.In.BaseVersion);
        if (refused is not null) return refused;
        return await desk.SaveAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Compose, null, (c.In.Note ?? "").Trim(), basis, c.Caller.Via == Via.Browser, "stack.edit", c.Ct);
    }
}

/// <summary>
/// Puts an old version back as a new version and rolls it out. History is never deleted. Routine with an undo (decision 205, the owner's rule of 22 Dec): the version that ran before stays stored and <see cref="UndoStackChange"/> puts it back from the id of the answer.
/// A tool may not ask for the data (<c>withData</c>): what was written since is lost then, so only a person's click does that.
/// </summary>
[Tool(Main = true)]
public sealed class RestoreStackVersion(DeployDesk desk, StackStore stacks, ChangeStore changes, NpgsqlDataSource db) : Service<RestoreInput, SaveResult>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, ForeignText = true, Undo = typeof(UndoStackChange) };
    protected override Error? Validate(RestoreInput input) => Checks.Stack(input.Stack) ?? Checks.Version(input.Version);
    protected override async ValueTask<Result<SaveResult>> Run(Call<RestoreInput> c)
    {
        if (c.In.WithData && c.Caller.Via != Via.Browser) return Error.Invalid("invalid", "withData is not accepted here: putting the data back loses what was written since. A person does it on the stack's page.");
        var before = await StackChanges.RunningAsync(db, stacks, c.In.Stack, c.Ct);
        var saved = await desk.RestoreAsync(Actor.Of(c.Caller), c.Client.Address, c.In.Stack, c.In.Version, c.Caller.Via == Via.Browser, c.Ct, withData: c.In.WithData, noPoint: c.In.SkipBackup && c.Caller.Via == Via.Browser);
        if (!saved.Ok || before is null || saved.Value!.Outcome == "nothing_changed" || c.In.WithData) return saved;
        return saved.Value with { Id = await StackChanges.NoteAsync(db, changes, "version", c.In.Stack, before, saved.Value.Version, null, c.Ct) };
    }
}
