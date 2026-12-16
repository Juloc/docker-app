using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Web;
using Base.Web.Backup;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Events;
using DockerApp.Machine;
using Npgsql;

namespace DockerApp.Backup;

/// <summary>
/// The test restore of the machine backup (decision 188): it takes the newest complete set, picks ONE stack (round robin, the last one is stored), decrypts that stack's files with <see cref="EncryptedStream.DecryptToFileAsync"/> into a private temp folder,
/// checks every SHA-256 against the manifest, lists each volume archive with a throw-away helper container (<c>tar</c>), lists each PostgreSQL dump with <c>pg_restore --list</c> and restores it into a throw-away postgres container of the dump's own major version,
/// where the tables are counted. Every helper carries the label <c>docker-app.test-restore=1</c> and is removed again whatever happens (the helper path of decision 69). The result is stored; a failure queues a hub message. A set that does not exist yet is
/// no failure (<c>none</c>).
/// </summary>
public sealed class BackupTestDesk(DockerAccess docker, VolumeCopies copies, BackupKeys keys, BackupStore store, HubMessages messages, EventMessages texts, NpgsqlDataSource db, TimeProvider time, ILogger<BackupTestDesk> log)
{
    public const string Label = "docker-app.test-restore", StackKey = "rr_last";

    /// <summary>How many PostgreSQL dumps of the chosen stack are restored at most (a server with many databases is not restored whole at each test).</summary>
    public const int MostRestores = 3;

    private static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string> { [Label] = "1" };
    private readonly SemaphoreSlim _one = new(1, 1);

    private sealed class Failure(string detail) : Exception(detail);

    /// <summary>The script of the postgres helper. As root it copies the dump to a tmpfs, then every program runs as the postgres user (<c>gosu</c>, which the image has). Arguments: $0 the dump's file name, $1 the database's name. The results go to /t.</summary>
    public const string PostgresScript = """
        set -e
        cp "/t/$0" /pgdata/dump
        chown postgres /pgdata /pgdata/dump
        PATH="$(ls -d /usr/lib/postgresql/*/bin | head -n 1):$PATH"
        export PATH
        gosu postgres pg_restore --list /pgdata/dump > /t/list.txt
        gosu postgres initdb -D /pgdata/data -U postgres --auth=trust > /dev/null
        gosu postgres pg_ctl -D /pgdata/data -o "-c listen_addresses= -c unix_socket_directories=/tmp" -w -s start
        if [ "$1" = postgres ]; then gosu postgres pg_restore --no-owner --no-privileges -h /tmp -U postgres -d postgres /pgdata/dump
        else gosu postgres pg_restore --create --no-owner --no-privileges -h /tmp -U postgres -d postgres /pgdata/dump; fi
        gosu postgres psql -h /tmp -U postgres -d "$1" -Atc "select count(*) from information_schema.tables where table_schema not in ('pg_catalog', 'information_schema')" > /t/count.txt
        """;

    public bool Busy => _one.CurrentCount == 0;

    /// <summary>Makes one test and stores its result; null when a test is going already.</summary>
    public async Task<TestRow?> RunAsync(CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, ct)) return null;
        try
        {
            var row = await DoAsync(ct);
            await store.InsertTestAsync(row, CancellationToken.None);
            if (row.State == "failed")
            {
                await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
                await messages.QueueAsync(tx, texts.BackupTestFailed(row.Stack ?? row.SetName), CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
            }
            return row;
        }
        finally { _one.Release(); }
    }

    private async Task<TestRow> DoAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var id = Ids.New();
        string setName = "";
        string? stack = null, temp = null;
        IMachineTarget? target = null;
        byte[]? key = null;
        try
        {
            key = await keys.BackupKeyAsync(ct) ?? throw new Failure("key");
            var (found, files, manifest) = await NewestSetAsync(key, ct);
            target = found;
            if (manifest is null) return new TestRow(id, now, "", null, "none", "no_set");
            setName = manifest.Set;
            stack = BackupRules.NextStack(manifest.Files.Select(f => f.Stack).OfType<string>(), await store.StateAsync(StackKey, ct));
            if (stack is not null) await store.SetStateAsync(StackKey, stack, ct);
            var dir = copies.Dir ?? throw new Failure("no_backup_dir");
            temp = Path.Combine(dir, BackupDesk.TempFolder, "test-" + id.ToString("N"));
            BackupRules.PrivateDirectory(temp);
            var host = await copies.HostPathAsync(temp, ct);
            var notes = new List<string>();
            var restores = 0;
            foreach (var f in manifest.Files.Where(f => f.Stack == stack || f.Kind == BackupRules.Stacks))
            {
                if (!FolderTarget.IsSafeName(f.File) || f.File.Length < 5) throw new Failure("name " + f.File);
                await using var stream = await files!.OpenReadAsync(f.File, ct) ?? throw new Failure("missing " + f.File);
                var plain = Path.Combine(temp, f.File[..^4] + ".plain");
                try { await EncryptedStream.DecryptToFileAsync(stream, plain, key, ct); }
                catch (BackupException e) { throw new Failure("corrupt " + f.File + " " + e.Code); }
                await using (var read = File.OpenRead(plain))
                {
                    var size = read.Length;
                    if (size != f.Size || Convert.ToHexStringLower(await SHA256.HashDataAsync(read, ct)) != f.Sha256) throw new Failure("sha_mismatch " + f.File);
                }
                await CheckAsync(f, plain, host, temp, restores < MostRestores, notes, ct);
                if (f.Engine == "postgres" && f.Kind is BackupRules.DbOwn or BackupRules.DbShared) restores++;
            }
            return new TestRow(id, now, setName, stack, "ok", Cut($"{manifest.Files.Count(f => f.Stack == stack || f.Kind == BackupRules.Stacks)} files match" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : "")));
        }
        catch (Failure f) { return new TestRow(id, now, setName, stack, "failed", Cut(f.Message)); }
        catch (BackupException e) { return new TestRow(id, now, setName, stack, "failed", "manifest " + e.Code); }
        catch (BackupTargetException e) { return new TestRow(id, now, setName, stack, "failed", "target " + e.Code); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NpgsqlException or InvalidOperationException or JsonException)
        {
            log.LogWarning("A test restore failed: {Kind}", e.GetType().Name);
            return new TestRow(id, now, setName, stack, "failed", "error");
        }
        finally
        {
            if (temp is not null) { try { Directory.Delete(temp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The folder of a test restore could not be removed"); } }
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (target is not null) await target.DisposeAsync();
        }
    }

    private static string Cut(string text) => text.Length > 400 ? text[..400] : text;

    /// <summary>The newest complete set (one with a manifest) over all targets, with its manifest. An unreadable manifest of the newest set is a failure: a backup that cannot be read is no backup.</summary>
    private async Task<(IMachineTarget? Target, IBackupTarget? Files, Manifest? Manifest)> NewestSetAsync(byte[] key, CancellationToken ct)
    {
        IMachineTarget? best = null;
        string? bestName = null;
        DateTimeOffset bestTime = default;
        foreach (var row in await store.TargetsAsync(true, ct))
        {
            var candidate = MachineTargets.Open(row);
            var keep = false;
            try
            {
                await candidate.OpenAsync(ct);
                foreach (var name in (await candidate.ListSetsAsync(ct)).OrderByDescending(n => n, StringComparer.Ordinal))
                {
                    if ((await (await candidate.SetAsync(name, false, ct)).ReadAsync(BackupRules.ManifestFileName, ct)) is null) continue;
                    if (best is null || BackupRules.ParseSet(name)!.Value.Time > bestTime) { if (best is not null) await best.DisposeAsync(); best = candidate; bestName = name; bestTime = BackupRules.ParseSet(name)!.Value.Time; keep = true; }
                    break;
                }
            }
            catch (BackupTargetException e) { log.LogWarning("A target could not be looked at for the test: {Code}", e.Code); }
            if (!keep) await candidate.DisposeAsync();
        }
        if (best is null || bestName is null) return (null, null, null);
        var files = await best.SetAsync(bestName, false, ct);
        var encrypted = await files.ReadAsync(BackupRules.ManifestFileName, ct) ?? throw new Failure("manifest_missing");
        using var plain = new MemoryStream();
        await EncryptedStream.DecryptAsync(new MemoryStream(encrypted), plain, key, ct);
        var manifest = BackupRules.ReadManifest(plain.ToArray()) ?? throw new Failure("manifest_format");
        if (manifest.Set != bestName) throw new Failure("manifest_set");
        return (best, files, manifest);
    }

    // ---- what each kind of file is checked with

    private async Task CheckAsync(ManifestFile f, string plain, string? host, string temp, bool mayRestore, List<string> notes, CancellationToken ct)
    {
        switch (f.Kind)
        {
            case BackupRules.Stacks:
                using (var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(plain, ct))) if (!doc.RootElement.TryGetProperty("stacks", out _)) throw new Failure("stacks_format");
                break;
            case BackupRules.DbGlobals:
                if (!Head(plain, 4096).Contains("ROLE ", StringComparison.Ordinal)) throw new Failure("globals_format");
                break;
            case BackupRules.Volume:
                if (host is null) throw new Failure("no_host_path");
                if (await HelperAsync(VolumeCopies.ImageName, VolumeCopies.ImageTag, ["sh", "-c", "set -e; tar tzf \"/t/$0\" > /dev/null", Path.GetFileName(plain)], [new HelperMount("bind", host, "/t", true)], ct) != "ok") throw new Failure("tar_failed " + f.Part);
                notes.Add("volume " + f.Part + " listed");
                break;
            case BackupRules.DbOwn or BackupRules.DbShared when f.Engine == "postgres":
                if (!mayRestore) break;
                if (host is null) throw new Failure("no_host_path");
                var header = new byte[1024];
                await using (var h = File.OpenRead(plain)) header = header[..await h.ReadAsync(header, ct)];
                var tag = BackupRules.PostgresTag(BackupRules.DumpMajor(header));
                foreach (var stale in new[] { "list.txt", "count.txt" }) File.Delete(Path.Combine(temp, stale));
                var run = await HelperAsync("postgres", tag, ["sh", "-c", PostgresScript, Path.GetFileName(plain), f.Part], [new HelperMount("bind", host, "/t", false), new HelperMount("tmpfs", "", "/pgdata", false), new HelperMount("tmpfs", "", "/tmp", false)], ct);
                if (run != "ok") throw new Failure("restore_failed " + f.Part);
                var count = File.Exists(Path.Combine(temp, "count.txt")) && int.TryParse((await File.ReadAllTextAsync(Path.Combine(temp, "count.txt"), ct)).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
                if (count < 0 || !File.Exists(Path.Combine(temp, "list.txt"))) throw new Failure("restore_no_result " + f.Part);
                notes.Add(f.Part + ": " + count.ToString(CultureInfo.InvariantCulture) + " tables restored (postgres " + tag + ")");
                break;
            case BackupRules.DbOwn:
                if (!Head(plain, 512).Contains(" dump", StringComparison.Ordinal)) throw new Failure("dump_format " + f.Part);
                break;
        }
    }

    private static string Head(string path, int bytes)
    {
        using var f = File.OpenRead(path);
        var buffer = new byte[bytes];
        return System.Text.Encoding.Latin1.GetString(buffer, 0, f.Read(buffer, 0, bytes));
    }

    private async Task<string> HelperAsync(string imageName, string imageTag, IReadOnlyList<string> cmd, IReadOnlyList<HelperMount> mounts, CancellationToken ct)
    {
        var spec = new HelperSpec(imageName + (imageTag.StartsWith("sha256:", StringComparison.Ordinal) ? "@" : ":") + imageTag, cmd, mounts, Labels);
        var reply = await docker.RunHelperAsync("dockerapp-restoretest-" + Guid.NewGuid().ToString("N")[..12], imageName, imageTag, spec, ct);
        return reply.Ok ? (reply.Value == 0 ? "ok" : "failed") : reply.Code;
    }
}
