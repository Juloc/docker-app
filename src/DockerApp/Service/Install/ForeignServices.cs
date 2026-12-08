using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using DockerApp.Stacks;
using Npgsql;
using DockerApp.Deploy;

namespace DockerApp.Install;

// Slice 5, a foreign program (decision 73): a person pastes a Compose file (and its settings), the app checks it, an AI may review it (only through the base's HubAi, AI-01, and only what ForeignRules lets out), then it is saved as version 1 and rolled
// out like any stack. The person only: no tool.

/// <summary>
/// Looks at a foreign program's file before anything is made: the name (a plain stack name that nothing uses), the check of the file as Compose renders it, and the review of an AI. The AI gets the file with every value of its environment hidden and the NAMES of the settings
/// (<see cref="ForeignRules"/>); without an AI connected the answer says so (<c>ai_off</c>) and the rest is as good. Changes nothing.
/// </summary>
[NoTool("the review of a person's file; it asks the AI of the hub on the person's own switch")]
public sealed class ReviewForeign(DeployDesk deploy, HubAi ai, NpgsqlDataSource db, StackStore stacks) : Service<ForeignInput, ForeignReview>
{
    public const int MaxAnswer = 2000;
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(ForeignInput input) => ForeignChecks.Input(input);

    protected override async ValueTask<Result<ForeignReview>> Run(Call<ForeignInput> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("person_only", "Only a person adds a foreign program.");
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
        return new ForeignReview(c.In.Name, c.In.Compose, check.Refusals, check.Warnings, [.. images.Values.Order(StringComparer.Ordinal)], [.. images.Keys.Order(StringComparer.Ordinal)], text, code, c.In.WithAi);
    }
}

/// <summary>Saves a foreign program as version 1 of a new stack and rolls it out: the same job as an install of the catalog, without a database or an address. Checked again here; a refusal of the check saves nothing.</summary>
[NoTool("a foreign program is added by a person who has looked at its file")]
public sealed class StartForeign(InstallDesk desk) : Service<ForeignInput, InstallStarted>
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
