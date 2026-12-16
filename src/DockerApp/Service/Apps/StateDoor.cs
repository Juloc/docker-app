using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Apps;

// "One truth" (decision 185, docs/INSTALL-CONTRACT.md section 4): the docker app keeps the one list of apps, versions and addresses; JulOS's store and Caddy only read it, here, with a connect key that holds the scope "apps.read" (SEC-07, CONTRACT-03).
// The answer holds no setting, no secret and no compose text: names, a version number, an image reference, the host.

internal static class StateDoor
{
    public const string Prefix = "/api/apps/v1", Scope = "apps.read";
    public const int MaxLimit = 200, DefaultLimit = 100;
}

/// <summary>What the page of the list asks: the cursor (the last app of the page before) and how many (1 to 200).</summary>
public sealed record StateIn(string? Cursor = null, int Limit = StateDoor.DefaultLimit);

/// <summary>One app of the list: <c>kind</c> is family, core or foreign (then <c>source</c> names the source it came from); <c>version</c> the stored version that runs, <c>tag</c> and <c>image</c> those of its main service, <c>address</c> the host (null when it has none), <c>updatedAt</c> when that version was stored.</summary>
public sealed record StateApp(string App, string Kind, int? Version, string? Tag, string? Image, string? Address, DateTimeOffset? UpdatedAt, string? Source = null);

public sealed record StateList(IReadOnlyList<StateApp> Apps, string? Next);

[NoTool("the read door of the hub and Caddy")]
[ServiceEndpoint("GET", "/api/apps/v1/state")]
public sealed class DoorReadState(NpgsqlDataSource db) : Service<StateIn, StateList>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Read);

    protected override Error? Validate(StateIn input) =>
        input.Limit is < 1 or > StateDoor.MaxLimit || input.Cursor is { } c && !StackNames.IsValid(c) ? Error.Invalid("invalid", "That is not a page.") : null;

    protected override async ValueTask<Result<StateList>> Run(Call<StateIn> c)
    {
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        var rows = await tx.QueryAsync(
            "select s.name, s.kind, s.current_version, s.address, v.compose, v.created_at, s.source_name from stacks s left join stack_versions v on v.stack_id = s.id and v.version = s.current_version where ($1::text is null or s.name > $1) order by s.name limit $2",
            r => (Name: r.GetString(0), Kind: r.GetString(1), Version: r.IsDBNull(2) ? (int?)null : r.GetInt32(2), Address: r.IsDBNull(3) ? null : r.GetString(3), Compose: r.IsDBNull(4) ? null : r.GetString(4), At: r.IsDBNull(5) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(5), Source: r.IsDBNull(6) ? null : r.GetString(6)),
            c.Ct, c.In.Cursor!, c.In.Limit + 1);
        var page = rows.Take(c.In.Limit).Select(r =>
        {
            var (image, tag) = MainImage(r.Name, r.Compose);
            return new StateApp(r.Name, r.Kind, r.Version, tag, image, r.Address is { Length: > 0 } ? r.Address : null, r.At, r.Source);
        }).ToList();
        return new StateList(page, rows.Count > c.In.Limit ? page[^1].App : null);
    }

    /// <summary>The image of the app's main service (the one named like the app, else the first that is no database) and its tag.</summary>
    internal static (string? Image, string? Tag) MainImage(string app, string? compose)
    {
        if (compose is null || ComposeModel.Parse(compose).Model is not { } model || model.Services.Count == 0) return (null, null);
        var main = model.Services.FirstOrDefault(s => s.Name == app) ?? model.Services.FirstOrDefault(s => !ComposeCheck.HasDatabase([s.Image.Value])) ?? model.Services[0];
        var image = main.Image.Value;
        if (string.IsNullOrEmpty(image)) return (null, null);
        var bare = image.Contains('@') ? image[..image.IndexOf('@')] : image;
        var last = bare[(bare.LastIndexOf('/') + 1)..];
        return (image, last.Contains(':') ? last[(last.IndexOf(':') + 1)..] : null);
    }
}
