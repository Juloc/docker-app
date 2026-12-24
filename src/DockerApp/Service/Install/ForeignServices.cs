using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using DockerApp.Stacks;
using Npgsql;
using DockerApp.Deploy;

namespace DockerApp.Install;

// Slice 5, a foreign program (decision 73): a person pastes a Compose file (and its settings), the app checks it, an AI may review it (only through the base's HubAi, AI-01, and only what ForeignRules lets out), then it is saved as version 1 and rolled
// out like any stack. A model does the same with the same file (slice 4b): it reads the review, and the start is Dangerous (the program was looked at by nobody), so the door asks the owner once, with the file's images in the question.

/// <summary>
/// Looks at a foreign program's file before anything is made: the name (a plain stack name that nothing uses), the check of the file as Compose renders it, and the review of an AI. The AI gets the file with every value of its environment hidden and the NAMES of the settings
/// (<see cref="ForeignRules"/>); without an AI connected the answer says so (<c>ai_off</c>) and the rest is as good. Changes nothing here, but it is an execute step: it spends a call of the owner's AI at the hub (<c>withAi</c> false asks none). A model gets the
/// check and the review without the file echoed back.
/// </summary>
[Tool]
public sealed class ReviewForeign(DeployDesk deploy, HubAi ai, NpgsqlDataSource db, StackStore stacks) : Service<ForeignInput, ForeignReview>
{
    public const int MaxAnswer = 2000;
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, ForeignText = true };

    protected override Error? Validate(ForeignInput input) => ForeignChecks.Input(input);

    protected override async ValueTask<Result<ForeignReview>> Run(Call<ForeignInput> c)
    {
        if (deploy.Refuse(c.In.Name) is { } refused) return refused;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
            if (await stacks.FindAsync(tx, c.In.Name, c.Ct) is not null) return Error.Conflict("exists", "A stack of this name exists already.");
        var checkedFile = await deploy.CheckTextAsync(c.In.Name, c.In.Compose, c.In.Env, c.Ct);
        if (!checkedFile.Ok) return checkedFile.Error!;
        var (check, images) = checkedFile.Value;
        string? text = null, code = null;
        if (c.In.WithAi)
        {
            var asked = await ai.AskAsync(c.UserId, "docker.foreign_review", ForeignRules.System(c.Caller.Language == "en" ? "English" : "German"), ForeignRules.Prompt(c.In.Name, c.In.Compose, ForeignRules.EnvNames(c.In.Env)), c.Ct, 600);
            if (asked.Ok) text = asked.Value.Trim() is { Length: > MaxAnswer } cut ? cut[..MaxAnswer] : asked.Value.Trim();
            else code = asked.Error!.Code;
        }
        return new ForeignReview(c.In.Name, c.Caller.Via == Via.Browser ? c.In.Compose : "", check.Refusals, check.Warnings, [.. images.Values.Order(StringComparer.Ordinal)], [.. images.Keys.Order(StringComparer.Ordinal)], text, code, c.In.WithAi);
    }
}

/// <summary>What starting a foreign program would do, from the check of its file alone (no AI): the refusals and warnings of the check, the images it would pull and the services it would run. The preview of <see cref="StartForeign"/>: the door shows it with the owner's question.</summary>
public sealed record ForeignPreview(string Name, IReadOnlyList<Finding> Refusals, IReadOnlyList<Finding> Warnings, IReadOnlyList<string> Images, IReadOnlyList<string> Services);

/// <summary>Reads what starting a foreign program would do: the check of its file, the images and the services, with no AI. Changes nothing; it is what the owner reads in the question of start_foreign.</summary>
[Tool]
public sealed class PreviewStartForeign(DeployDesk deploy, NpgsqlDataSource db, StackStore stacks) : Service<ForeignInput, ForeignPreview>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(ForeignInput input) => ForeignChecks.Input(input);

    protected override async ValueTask<Result<ForeignPreview>> Run(Call<ForeignInput> c)
    {
        if (deploy.Refuse(c.In.Name) is { } refused) return refused;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
            if (await stacks.FindAsync(tx, c.In.Name, c.Ct) is not null) return Error.Conflict("exists", "A stack of this name exists already.");
        var checkedFile = await deploy.CheckTextAsync(c.In.Name, c.In.Compose, c.In.Env, c.Ct);
        if (!checkedFile.Ok) return checkedFile.Error!;
        var (check, images) = checkedFile.Value;
        return new ForeignPreview(c.In.Name, check.Refusals, check.Warnings, [.. images.Values.Order(StringComparer.Ordinal)], [.. images.Keys.Order(StringComparer.Ordinal)]);
    }
}

/// <summary>
/// A person saves a foreign program as version 1 of a new stack and rolls it out: the same job as an install of the catalog, without a database or an address. Checked again here; a refusal of the check saves nothing. The person looked at the file on the page.
/// </summary>
[NoTool("a person's start on the page after the review; a model has start_foreign, which the owner confirms at the door")]
public sealed class StartForeignByPerson(InstallDesk desk) : Service<ForeignInput, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(ForeignInput input) => ForeignChecks.Input(input);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<ForeignInput> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("person_only", "Only a person adds a foreign program.");
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.Name, null, null, null, false, new ForeignSpec(c.In.Compose, c.In.Env)), true, c.Ct);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

/// <summary>
/// A tool saves a foreign program, a Compose file nobody reviewed, as version 1 of a new stack and starts it: its images are pulled and its containers run, with no database and no address. DANGEROUS (slice 4b, decision 204): the program is the file's, so the door
/// asks the owner once per call, and the question names the images of the file (<see cref="PreviewStartForeign"/>). The check refuses what a program may not do (privileged, host mounts and the like); no exception is granted. Answers the job id; ask install_status.
/// </summary>
[Tool]
public sealed class StartForeign(InstallDesk desk) : Service<ForeignInput, InstallStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous, Preview = typeof(PreviewStartForeign) };

    protected override Error? Validate(ForeignInput input) => ForeignChecks.Input(input);

    protected override async ValueTask<Result<InstallStarted>> Run(Call<ForeignInput> c)
    {
        var (id, error) = await desk.StartAsync(Actor.Of(c.Caller), c.Client.Address, new InstallRequest(c.In.Name, null, null, null, false, new ForeignSpec(c.In.Compose, c.In.Env)), fromBrowser: false, c.Ct);
        return id is not null ? new InstallStarted(id) : error!;
    }
}

internal static class ForeignChecks
{
    public static Error? Input(ForeignInput input)
    {
        var v = new Validator();
        if (!StackNames.IsValid(input.Name)) v.Fail("name", Validator.NotValid);
        if (string.IsNullOrWhiteSpace(input.Compose)) v.Fail("compose", Validator.Required);
        else if (input.Compose.Length > NewVersion.MaxCompose) v.Fail("compose", Validator.TooLong);
        if ((input.Env ?? "").Length > NewVersion.MaxEnv) v.Fail("env", Validator.TooLong);
        return v.Error;
    }
}
