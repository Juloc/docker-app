using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Core;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>What publishing (or the dry run) found: the versions that are new ("app version"), whether the file stays as it is, the name of the copy of the old file and what the build skipped.</summary>
public sealed record PublishAnswer(IReadOnlyList<string> Added, bool Unchanged, string? Backup, IReadOnlyList<string> Warnings);

/// <summary>
/// Puts the newest released versions of the family's apps into the store (decision 171; it replaces <c>scripts/catalog-publish.sh</c>): builds the new catalog from the current file with <see cref="CatalogBuild"/>, refuses when a version would be
/// lost, keeps <c>catalog.json.bak-&lt;UTC stamp&gt;</c> next to the file and swaps the new file in (a temp file in the same folder, then a rename). The way back is the copy. One run at a time; a check at most once a minute, and a publish at most once a minute.
/// </summary>
public sealed class CatalogPublisher(CatalogBuild build, CatalogFile file, TimeProvider time)
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _one = new(1, 1);
    private DateTimeOffset _lastCheck = DateTimeOffset.MinValue, _lastPublish = DateTimeOffset.MinValue;

    /// <summary>The sources file the image carries next to the app (the Dockerfile copies <c>catalog/sources.json</c> there); a test sets its own.</summary>
    public string SourcesPath { get; init; } = Path.Combine(AppContext.BaseDirectory, "catalog", "sources.json");

    public async Task<Result<PublishAnswer>> RunAsync(bool dryRun, CancellationToken ct)
    {
        if (!_one.Wait(0)) return Error.Conflict("busy", "A catalog build is running.");
        try
        {
            var now = time.GetUtcNow();
            var last = dryRun ? _lastCheck : _lastPublish;
            if (now - last < Every) return Error.TooMany((int)Math.Ceiling((Every - (now - last)).TotalSeconds));
            if (dryRun) _lastCheck = now; else _lastPublish = now;

            JsonObject sources;
            try { sources = JsonNode.Parse(await File.ReadAllBytesAsync(SourcesPath, ct)) as JsonObject ?? throw new JsonException(); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return Error.Conflict("catalog_sources", "The list of sources of the catalog is missing or unreadable."); }

            var path = file.Path;
            JsonObject current = new() { ["apps"] = new JsonArray() };
            var exists = File.Exists(path);
            if (exists)
            {
                try
                {
                    var bytes = await File.ReadAllBytesAsync(path, ct);
                    current = JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException();
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return Error.Conflict("catalog_unreadable", "The catalog file now in use cannot be read; it is left as it is."); }
            }

            CatalogBuilt built;
            try { built = await build.RunAsync(sources, current, ct); }
            catch (CatalogRefused e) { return Error.Conflict("catalog_refused", e.Message); }

            var was = CatalogBuild.VersionsOf(current);
            var now2 = CatalogBuild.VersionsOf(built.Catalog);
            var lost = was.SelectMany(a => a.Value.Where(v => !now2.GetValueOrDefault(a.Key, []).Contains(v)).Order(StringComparer.Ordinal).Select(v => a.Key + " " + v)).ToList();
            if (lost.Count > 0) return Error.Conflict("would_lose", "The new catalog would lose: " + string.Join(", ", lost));

            var text = CatalogBuild.Text(built.Catalog);
            var bytesNew = System.Text.Encoding.UTF8.GetBytes(text);
            // what the store would read: the catalog's own parser, and the size it accepts (a catalog it refuses as a whole must never be written)
            if (bytesNew.Length > CatalogFile.MaxBytes || CatalogFile.Parse(bytesNew).State != CatalogState.Ok) return Error.Conflict("catalog_refused", "The new catalog would not be read by the store; nothing was written.");

            var unchanged = text == CatalogBuild.Text(current);
            if (dryRun || unchanged) return new PublishAnswer(built.Added, unchanged, null, built.Warnings);

            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            string? backup = null, backupPath = null;
            var tmp = Path.Combine(dir, ".catalog-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                if (exists)
                {
                    backup = Path.GetFileName(path) + ".bak-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss");
                    backupPath = Path.Combine(dir, backup);
                    File.Copy(path, backupPath, overwrite: false);
                }
                await File.WriteAllBytesAsync(tmp, bytesNew, CancellationToken.None);
                if (exists && !OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, File.GetUnixFileMode(path));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(tmp); } catch (IOException) { }
                return Error.Conflict("catalog_write_failed", "The catalog file could not be written; the old one is kept.");
            }
            // the running app reads the file at each look: read it back through the same reader
            if (file.Read().State != CatalogState.Ok)
            {
                if (backupPath is not null) File.Move(backupPath, path, overwrite: true);
                return Error.Conflict("catalog_refused", "The store could not read the new catalog; the old one was put back.");
            }
            return new PublishAnswer(built.Added, false, backup, built.Warnings);
        }
        finally { _one.Release(); }
    }
}
