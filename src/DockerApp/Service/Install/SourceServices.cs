using Base.Core;
using Base.Service;
using DockerApp.Stacks;

namespace DockerApp.Install;

// Decision 182: sources of apps. The list needs docker.read; adding, fetching and removing need docker.write (add and remove are Dangerous, so the person is asked each time; a fetch is Routine). The page of the sources is the administrator's (base.settings). The token that a source may carry is
// given once, sealed, and is in no answer: a source only says whether it has one (`authed`).

/// <summary>The sources of apps with the files of the last fetch of each: what each file came to (listed, listed but needing the owner's grant, or its error). Never a token.</summary>
[Tool(Main = true)]
public sealed class ListAppSources(SourceStore store) : Service<None, SourceList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override async ValueTask<Result<SourceList>> Run(Call<None> c) => await store.ListAsync(c.Sql, c.Ct);
}

/// <summary>
/// Adds a source: the https address of a repository, a branch (main), a folder in it (the root), and a token if it is private (sent only to the address's host). It is fetched at once; the answer says how that went. Its entries are listed in the store and installed from there (decisions 182, 184, 195).
/// </summary>
[Tool(Main = true)]
public sealed class AddAppSource(SourceDesk desk) : Service<SourceInput, SourceRow>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Dangerous };      // asks an address outside and lists its programs (decision 209)

    protected override async ValueTask<Result<SourceRow>> Run(Call<SourceInput> c) => await desk.AddAsync(Actor.Of(c.Caller), c.In, c.Ct);
}

/// <summary>Fetches a source now and reads its files again.</summary>
[Tool(Main = true)]
public sealed class FetchAppSource(SourceDesk desk, IHostApplicationLifetime lifetime, ILogger<FetchAppSource> log) : Service<SourceKey, SourceFetched>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    // a person's click does not wait for the forge: the row of the source says how it ended; a tool waits for the answer
    protected override async ValueTask<Result<SourceFetched>> Run(Call<SourceKey> c) => c.Caller.Via == Via.Browser
        ? await Behind.Soon(desk.FetchAsync(c.In.Id, lifetime.ApplicationStopping), new SourceFetched(c.In.Id, "behind", null, 0, 0), log)
        : await desk.FetchAsync(c.In.Id, c.Ct);
}

/// <summary>Removes a source and its entries. Apps that were installed from it are not touched. Dangerous: the door asks the person once, so there is no input of its own to confirm.</summary>
[Tool(Main = true)]
public sealed class RemoveAppSource(SourceDesk desk) : Service<SourceKey, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<SourceKey> c) => await desk.RemoveAsync(Actor.Of(c.Caller), c.In.Id, true, c.Ct);
}

/// <summary>The person's page removes a source: when apps were installed from it, the page asks once more (<c>confirm_needed</c>).</summary>
[NoTool("the page asks its own question when apps came from the source; a model has remove_app_source, which the door confirms")]
public sealed class RemoveAppSourceByPerson(SourceDesk desk) : Service<SourceRemoval, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override async ValueTask<Result<None>> Run(Call<SourceRemoval> c) => await desk.RemoveAsync(Actor.Of(c.Caller), c.In.Id, c.In.Confirm == true, c.Ct);
}
