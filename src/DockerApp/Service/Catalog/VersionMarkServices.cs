using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Install;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp;

public sealed record VersionMarkInput(string App, IReadOnlyList<string> Versions);

/// <summary>What was marked: the app, the versions, and the mark (<c>held</c> or <c>released</c>).</summary>
public sealed record VersionMarkDone(string App, IReadOnlyList<string> Versions, string Mark);

public sealed record VersionMarkRow(string App, string Version, string Mark);

public sealed record VersionMarkList(IReadOnlyList<VersionMarkRow> Marks);

/// <summary>Holds or releases versions of one app of the catalog (decision 253): one line of the history with who, the app and the versions. Nothing that runs is touched and no job that goes on is stopped.</summary>
internal static class VersionMarking
{
    public static Error? Validate(VersionMarkInput input) =>
        input.App is { Length: > 0 and <= 40 } && input.Versions is { Count: > 0 and <= 20 } v && v.All(x => x is { Length: > 0 and <= 40 } && CatalogFile.IsVersion(x)) ? null : Error.Invalid("invalid", "An app and 1 to 20 versions are needed.");

    public static async ValueTask<Result<VersionMarkDone>> RunAsync(Call<VersionMarkInput> c, CatalogFile catalog, VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine, string mark)
    {
        var data = catalog.Read();
        var versions = c.In.Versions.Distinct(StringComparer.Ordinal).ToList();
        // the app and every version must be the catalog's own
        if (versions.Any(x => !data.Versions.Any(v => v.AppId == c.In.App && v.Version == x))) return Error.NotFound();
        var actor = Actor.Of(c.Caller);
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
        {
            await marks.SetAsync(tx, c.In.App, versions, mark, actor, c.Ct);
            await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, mark == "held" ? "version.hold" : "version.release", c.In.App, string.Join(" ", versions), "ok"), c.Ct);
            await tx.CommitAsync(c.Ct);
        }
        marks.Reload();
        await machine.RefreshAsync(c.Ct);                       // what the containers are said to have newer follows at once
        return new VersionMarkDone(c.In.App, versions, mark);
    }
}

/// <summary>Holds versions of an app: they are offered nowhere and started by nobody (decision 253). It only takes away, so nobody is asked; it has no Undo, because the way back is a release, which asks.</summary>
[Tool]
public sealed class HoldAppVersion(CatalogFile catalog, VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine) : Service<VersionMarkInput, VersionMarkDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(VersionMarkInput input) => VersionMarking.Validate(input);

    protected override ValueTask<Result<VersionMarkDone>> Run(Call<VersionMarkInput> c) => VersionMarking.RunAsync(c, catalog, marks, history, db, machine, "held");
}

/// <summary>Releases versions of an app, a held one too (decision 253). It adds, so the person is asked (decision 254). Its way back is <see cref="HoldAppVersion"/>.</summary>
[Tool]
public sealed class ReleaseAppVersion(CatalogFile catalog, VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine) : Service<VersionMarkInput, VersionMarkDone>
{
    public static ServiceInfo Marks(bool asks) => new(Op.Execute, "docker.write") { GoesOut = asks };

    public override ServiceInfo Info => Marks(CatalogData.ReleaseAsks);

    protected override Error? Validate(VersionMarkInput input) => VersionMarking.Validate(input);

    protected override ValueTask<Result<VersionMarkDone>> Run(Call<VersionMarkInput> c) => VersionMarking.RunAsync(c, catalog, marks, history, db, machine, "released");
}

/// <summary>The marks of the versions: which are held and which released.</summary>
[Tool]
public sealed class ReadVersionMarks(VersionMarks marks) : Service<None, VersionMarkList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false };

    protected override ValueTask<Result<VersionMarkList>> Run(Call<None> c) => ValueTask.FromResult<Result<VersionMarkList>>(new VersionMarkList(
        [.. marks.Current.OrderBy(m => m.Key, StringComparer.Ordinal).Select(Row)]));

    private static VersionMarkRow Row(KeyValuePair<string, string> mark)
    {
        var at = mark.Key.IndexOf('@', StringComparison.Ordinal);
        return new VersionMarkRow(mark.Key[..at], mark.Key[(at + 1)..], mark.Value);
    }
}
