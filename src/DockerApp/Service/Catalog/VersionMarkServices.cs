using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp;

public sealed record VersionMarkInput(string App, IReadOnlyList<string> Versions, string? Reason = null);

/// <summary>What was marked: the app, the versions, and the mark (<c>held</c> or <c>released</c>).</summary>
public sealed record VersionMarkDone(string App, IReadOnlyList<string> Versions, string Mark);

/// <summary>One catalog app: what runs here, what is offered, the newer versions that wait for a release, and every mark with why and who (decision 256). The reason and the name of the access are data a chat or a person wrote.</summary>
public sealed record VersionAppMarks(string App, string? Running, string? Offered, IReadOnlyList<string> Waiting, IReadOnlyList<VersionMark> Marks);

public sealed record VersionMarkList(bool NeedRelease, IReadOnlyList<VersionAppMarks> Apps);

/// <summary>Holds or releases versions of one app of the catalog (decision 253): one line of the history with the versions, why and who. Nothing that runs is touched, nothing is installed or fetched, and no job that goes on is stopped.</summary>
public static class VersionMarking
{
    private const int MaxLine = 200;

    public static Error? Validate(VersionMarkInput input)
    {
        if (input.App is not { Length: > 0 and <= 40 } || input.Versions is not { Count: > 0 and <= 20 } v || !v.All(x => x is { Length: > 0 and <= 40 } && CatalogFile.IsVersion(x))) return Error.Invalid("invalid", "An app and 1 to 20 versions are needed.");
        return input.Reason?.Trim() is { Length: >= 3 and <= MaxLine } why && !why.Any(char.IsControl) ? null : Error.Invalid("invalid", "A reason is needed: one line of 3 to 200 characters.");
    }

    public static async ValueTask<Result<VersionMarkDone>> RunAsync(Call<VersionMarkInput> c, CatalogFile catalog, VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine, string mark)
    {
        var data = catalog.Read();
        var versions = c.In.Versions.Distinct(StringComparer.Ordinal).ToList();
        // the app and every version must be the catalog's own
        if (versions.Any(x => !data.Versions.Any(v => v.AppId == c.In.App && v.Version == x))) return Error.NotFound();
        var actor = Actor.Of(c.Caller);
        var reason = c.In.Reason!.Trim();
        // who: the person, and for a key or token its name (the chat's name when the hub says one)
        var who = c.Caller.Name + (c.Caller.Client is { Length: > 0 } access ? " (" + access + ")" : "");
        var line = string.Join(" ", versions) + " · " + reason;
        line = line.Length + who.Length + 3 <= MaxLine ? line + " · " + who : line[..Math.Max(0, Math.Min(line.Length, MaxLine - who.Length - 3))] + " · " + who;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
        {
            await marks.SetAsync(tx, c.In.App, versions, mark, reason, actor, c.Ct);
            await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, mark == "held" ? "version.hold" : "version.release", c.In.App, line.Length > MaxLine ? line[..MaxLine] : line, "ok"), c.Ct);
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

/// <summary>Releases versions of an app, a held one too (decision 253): they only appear in the list. It adds, so the person is asked every time (decision 254). Its way back is <see cref="HoldAppVersion"/>.</summary>
[Tool]
public sealed class ReleaseAppVersion(CatalogFile catalog, VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine) : Service<VersionMarkInput, VersionMarkDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(VersionMarkInput input) => VersionMarking.Validate(input);

    protected override ValueTask<Result<VersionMarkDone>> Run(Call<VersionMarkInput> c) => VersionMarking.RunAsync(c, catalog, marks, history, db, machine, "released");
}

/// <summary>The same release without a question, only while the owner's switch is on (decision 254); the switch is asked at every call.</summary>
[Tool]
public sealed class ReleaseAppVersionByRight(CatalogFile catalog, VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine) : Service<VersionMarkInput, VersionMarkDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override Error? Validate(VersionMarkInput input) => VersionMarking.Validate(input);

    protected override async ValueTask<Result<VersionMarkDone>> Run(Call<VersionMarkInput> c)
    {
        if (!(await marks.SwitchesAsync(c.Ct)).AiRelease) return Error.Forbidden("not_allowed", "The owner has not allowed AI chats to release versions. Use release_app_version, which asks.");
        return await VersionMarking.RunAsync(c, catalog, marks, history, db, machine, "released");
    }
}

/// <summary>What waits and what is marked, app by app, so that the one who releases sees it.</summary>
[Tool]
public sealed class ReadVersionMarks(CatalogFile catalog, VersionMarks marks, MachineSnapshot machine, TimeProvider time) : Service<None, VersionMarkList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override async ValueTask<Result<VersionMarkList>> Run(Call<None> c)
    {
        var data = catalog.Read();
        var now = time.GetUtcNow();
        var rows = await marks.RowsAsync(c.Ct);
        var apps = new List<VersionAppMarks>();
        foreach (var entry in data.Installs.OrderBy(i => i.AppId, StringComparer.Ordinal))
        {
            var images = (machine.Current.Stacks.FirstOrDefault(s => s.Name == entry.AppId)?.Containers ?? []).Where(x => x.Running).Select(x => new RunningImage(x.Service, x.Image, x.Fingerprints)).ToList();
            var running = images.Count > 0 ? RunningApp.Of(data, entry.AppId, entry, images, null).Version : null;
            var offered = running is null ? images.Count == 0 ? data.FirstInstall(entry.AppId, now)?.Version : null : data.Offered(entry.AppId, running, now)?.Version;
            var waiting = data.Dev == DevVersions.Offered ? [] : data.Versions
                .Where(v => v.AppId == entry.AppId && !v.Vetoed && CatalogFile.IsPreRelease(v.Version) && !data.Marks.ContainsKey(VersionMarks.Key(v.AppId, v.Version)) && (running is null || CatalogFile.Order(v.Version) > CatalogFile.Order(running)))
                .OrderByDescending(v => CatalogFile.Order(v.Version)).Select(v => v.Version).Take(40).ToList();
            apps.Add(new VersionAppMarks(entry.AppId, running, offered, waiting, [.. rows.Where(r => r.App == entry.AppId)]));
        }
        return new VersionMarkList(data.Dev == DevVersions.NeedRelease, apps);
    }
}

public sealed record VersionSwitchesInput(bool NeedRelease = false, bool AiRelease = false);

/// <summary>The two switches for their page.</summary>
[NoTool("it only feeds the settings page")]
public sealed class ReadVersionSwitches : Service<None, VersionSwitches>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings);

    protected override async ValueTask<Result<VersionSwitches>> Run(Call<None> c) =>
        VersionSwitches.Read((await c.Sql.QueryAsync("select key, value::text from instance_settings where key like 'versions.%'", r => (Key: r.GetString(0), Value: r.GetString(1)), c.Ct)).ToDictionary(x => x.Key, x => x.Value));
}

/// <summary>
/// Turns the release rule on or off (decision 255), and whether an AI chat may release without a question: only a signed-in person with the right to the installation's settings, never a key, a token or an AI; each change is a line of the history. It works
/// at once; nothing that runs is touched and nothing starts.
/// </summary>
[NoTool("only a person changes what an AI may do")]
public sealed class SaveVersionSwitches(VersionMarks marks, HistoryLog history, NpgsqlDataSource db, MachineSnapshot machine) : Service<VersionSwitchesInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    protected override async ValueTask<Result<None>> Run(Call<VersionSwitchesInput> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("not_allowed", "Only a signed-in person changes this.");
        var now = await marks.SwitchesAsync(c.Ct);
        var next = new VersionSwitches(c.In.NeedRelease, c.In.NeedRelease && c.In.AiRelease);
        var actor = Actor.Of(c.Caller);
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
        {
            foreach (var (key, was, is_, words) in new[] { (VersionSwitches.NeedReleaseKey, now.NeedRelease, next.NeedRelease, "new versions only after a release"), (VersionSwitches.AiReleaseKey, now.AiRelease, next.AiRelease, "AI chats may release") })
            {
                if (was == is_) continue;
                await tx.ExecAsync("insert into instance_settings (key, value) values ($1, $2::text::jsonb) on conflict (key) do update set value = excluded.value, updated_at = now()", c.Ct, key, is_ ? "true" : "false");
                await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "version.switch", null, words + ": " + (is_ ? "on" : "off"), "ok"), c.Ct);
            }
            await tx.CommitAsync(c.Ct);
        }
        marks.Reload();
        await machine.RefreshAsync(c.Ct);
        return default(None);
    }
}
