using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Install;

// The sources of apps over the store's door (decision 237, docs/INSTALL-CONTRACT.md): the same key and scope as the rest of /api/install/v1, and in addition the person JulOS acts for, named by the header X-JulOS-Person. That person needs exactly the
// right the page /install/sources asks for, checked here in the service. The address rules are the page's: the same SourceDesk does the work.

/// <summary>Who JulOS names in <c>X-JulOS-Person</c>: the person of that <c>sub</c> who signs in here through the hub, if they may. No name, an unknown one, a blocked one and one without the right get a fixed code and nothing.</summary>
public sealed class DoorPerson(IHttpContextAccessor http, NpgsqlDataSource db, Permissions permissions)
{
    public const string Header = "X-JulOS-Person", Client = "julos-store";

    public async Task<(Actor? Actor, Error? Error)> RequireAsync(string permission, CancellationToken ct)
    {
        var named = http.HttpContext?.Request.Headers[Header].ToString();
        if (string.IsNullOrWhiteSpace(named) || named.Length > 255) return (null, Error.Forbidden("person_required", "Name the person this is for."));
        await using var sql = new SqlScope(db);
        if (await HubCallerReader.ReadAsync(sql, named, Guid.Empty, Client, false, ct) is not { } person) return (null, Error.Forbidden("unknown_person", "No such person here."));
        return permissions.Has(person.Role, permission) ? (new Actor("person", person.Name, Client), null) : (null, Error.Forbidden("forbidden", "Not allowed."));
    }
}

/// <summary>An entry of a source as the door lists it: no description and no address.</summary>
public sealed record DoorSourceEntry(Guid SourceId, string Path, string? AppId, string? Name, string State, string? Error);

public sealed record DoorSources(IReadOnlyList<SourceRow> Sources, IReadOnlyList<DoorSourceEntry> Entries);

[NoTool("the store's door")]
[ServiceEndpoint("GET", "/api/install/v1/sources")]
public sealed class DoorListSources(DoorPerson people, SourceStore store, NpgsqlDataSource db) : Service<None, DoorSources>
{
    public const int MaxEntries = 500, MaxError = 300;

    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<DoorSources>> Run(Call<None> c)
    {
        if ((await people.RequireAsync(BasePermissions.Settings, c.Ct)).Error is { } no) return no;
        await using var sql = new SqlScope(db);
        var list = await store.ListAsync(sql, c.Ct);
        return new DoorSources(list.Sources, [.. list.Entries.Take(MaxEntries).Select(e => new DoorSourceEntry(e.SourceId, e.Path, e.AppId, e.Name, e.State, e.Error is { Length: > MaxError } long_ ? long_[..MaxError] : e.Error))]);
    }
}

[NoTool("the store's door")]
[ServiceEndpoint("POST", "/api/install/v1/sources")]
public sealed class DoorAddSource(DoorPerson people, SourceDesk desk) : Service<SourceInput, SourceRow>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<SourceRow>> Run(Call<SourceInput> c)
    {
        var (actor, no) = await people.RequireAsync(BasePermissions.Settings, c.Ct);
        return actor is null ? no! : await desk.AddAsync(actor, c.In, c.Ct);
    }
}

[NoTool("the store's door")]
[ServiceEndpoint("POST", "/api/install/v1/sources/{id}/fetch")]
public sealed class DoorFetchSource(DoorPerson people, SourceDesk desk) : Service<SourceKey, SourceFetched>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<SourceFetched>> Run(Call<SourceKey> c)
    {
        if ((await people.RequireAsync(BasePermissions.Settings, c.Ct)).Error is { } no) return no;
        return await desk.FetchAsync(c.In.Id, c.Ct);
    }
}

/// <summary>Removes a source. When apps were installed from it the answer is <c>confirm_needed</c> until the body says <c>{"confirm": true}</c>, as the page asks once more.</summary>
[NoTool("the store's door")]
[ServiceEndpoint("DELETE", "/api/install/v1/sources/{id}")]
public sealed class DoorRemoveSource(DoorPerson people, SourceDesk desk) : Service<SourceRemoval, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<None>> Run(Call<SourceRemoval> c)
    {
        var (actor, no) = await people.RequireAsync(BasePermissions.Settings, c.Ct);
        return actor is null ? no! : await desk.RemoveAsync(actor, c.In.Id, c.In.Confirm == true, c.Ct);
    }
}
