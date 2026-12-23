using Base.Accounts;
using Base.Data;
using Base.Service;
using Base.Ui;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Base.Web;

/// <summary>
/// What the file pick of this app can use, answered from memory (decision 887): registered only for an app that sets <see cref="BaseAppOptions.FilePick"/>. The page pipeline hands it to the components as <see cref="IFilePickView"/>, so a
/// <c>FilePick.Field</c> and a <c>FilePick.SaveLine</c> know while they write whether this app is connected to the Files app with the right <c>files.pick</c> or <c>files.save</c> (the connected apps, CONTRACT-03) and where that app is.
/// The connections are read from the database every 30 seconds by a worker of its own and when the dialog page asks, never in a request of a page. Nothing here holds a key: <see cref="ConnectionAsync"/> opens it only for the server call.
/// </summary>
internal sealed class FilePickLink(NpgsqlDataSource db, AppConnections connections, AppInfo info, ILogger<FilePickLink> log, IEnumerable<IFileSaveSource> hooks) : BackgroundService, IFilePickView
{
    public const string PickScope = "files.pick", SaveScope = "files.save";

    /// <summary>The origins of the connections that carry the rights: the same Files app for both, or another.</summary>
    internal sealed record Snapshot(string? Pick, string? Save)
    {
        public static readonly Snapshot None = new(null, null);
    }

    private volatile Snapshot _snap = Snapshot.None;

    public bool Enabled => true;
    public string? PickOrigin => _snap.Pick;
    /// <summary>The Files app of the right <c>files.save</c>, only while the app has an <see cref="IFileSaveSource"/>: without the hook the line "Save in Files" has nothing to ask.</summary>
    public string? SaveOrigin => hooks.Any() ? _snap.Save : null;
    public string AppId => info.Id;

    /// <summary>
    /// The newest connection to another app of the family that carries the scope, by its origin as the browser may frame and post to it (<see cref="SecurityHeaders.FrameOrigin"/>: https, or http on this machine, no path); a row whose origin is not
    /// one is left out, so a wrong record never becomes a <c>frame-src</c>. The hub is no source of files.
    /// </summary>
    internal static string? Choose(IEnumerable<ConnectionRow> rows, string scope) =>
        rows.Where(r => r.Kind == ConnectionKind.App && r.Scopes.Contains(scope, StringComparer.Ordinal)).OrderByDescending(r => r.LinkedAt)
            .Select(r => SecurityHeaders.FrameOrigin(r.Origin)).FirstOrDefault(o => o is not null);

    public async Task RefreshAsync(CancellationToken ct)
    {
        var rows = await db.QueryAsync(AppConnectionStore.ListSql, AppConnectionStore.Read, ct);
        _snap = new Snapshot(Choose(rows, PickScope), Choose(rows, SaveScope));
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            do
            {
                // never an exception out of the worker: an unhandled one stops the host, and a database that is not there yet (or no more) is no reason for that
                try { await RefreshAsync(stop); }
                catch (Exception e) when (!stop.IsCancellationRequested) { log.LogDebug("The connections for the file pick could not be read yet ({Type}).", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* the app stops */ }
    }

    /// <summary>The connection to the Files app for this right with its key (for a server call), or null when there is none or the key cannot be opened.</summary>
    public async Task<AppConnection?> ConnectionAsync(string scope, CancellationToken ct)
    {
        var origin = scope == SaveScope ? _snap.Save : _snap.Pick;
        if (origin is null) return null;
        var found = await connections.GetAsync(origin, ct);
        return found is not null && found.Scopes.Contains(scope, StringComparer.Ordinal) ? found : null;
    }
}
