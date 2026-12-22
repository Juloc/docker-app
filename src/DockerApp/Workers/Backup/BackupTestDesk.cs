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
/// where the tables are counted. Each helper gets a folder of its own that holds ONLY its input file (mounted read-only), an empty output folder when it writes a result, and no more than 1 GiB of memory and 512 processes; the postgres helper restores into a throw-away named
/// volume (labelled <c>docker-app.test-restore=1</c>, removed again). The stored stacks file (it holds secrets) is never written for a test: its fingerprint is checked on the stream. Every helper carries the label <c>docker-app.test-restore=1</c> and is removed again whatever happens (the helper path of decision 69). The result is stored; a failure queues a hub message. A set that does not exist yet is
/// no failure (<c>none</c>).
/// </summary>
public sealed class BackupTestDesk(DockerAccess docker, VolumeCopies copies, BackupKeys keys, BackupStore store, BackupTemp temps, HubMessages messages, EventMessages texts, NpgsqlDataSource db, TimeProvider time, ILogger<BackupTestDesk> log)
{
    public const string Label = "docker-app.test-restore", StackKey = "rr_last";

    /// <summary>How many PostgreSQL dumps of the chosen stack are restored at most (a server with many databases is not restored whole at each test).</summary>
    public const int MostRestores = 3;

    /// <summary>The limits of a postgres helper and of a volume listing; the tmpfs of the postgres helper has a size too.</summary>
    public const long PostgresMemory = 1L << 30, ListMemory = 256L << 20, TmpSize = 64L << 20;
    public const int PostgresPids = 512, ListPids = 128;

    private static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string> { [Label] = "1" };
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>A check that did not hold: the detail is a fixed word and the name of the file or part, never content. The restore from a machine backup (decision 203) uses the same checks.</summary>
    internal sealed class Failure(string detail) : Exception(detail);

    /// <summary>The script of the postgres helper. As root it copies the dump (mounted read-only at /in) to the throw-away volume at /pgdata, then every program runs as the postgres user (<c>gosu</c>, which the image has). The database's name is read from the dump itself (the <c>; dbname: X</c> line of <c>pg_restore --list</c>): <c>postgres</c> is restored into the existing one, any other name with <c>--create</c>. Arguments: $0 the dump's file name, $1 the part (only for the notes, never the database). The results go to /out.</summary>
    public const string PostgresScript = """
        set -e
        cp "/in/$0" /pgdata/dump
        chown postgres /pgdata /pgdata/dump
        PATH="$(ls -d /usr/lib/postgresql/*/bin | head -n 1):$PATH"
        export PATH
        gosu postgres pg_restore --list /pgdata/dump > /out/list.txt
        DB="$(sed -n 's/^; *dbname: //p' /out/list.txt | head -n 1)"
        [ -n "$DB" ] || exit 3
        gosu postgres initdb -D /pgdata/data -U postgres --auth=trust > /dev/null
        gosu postgres pg_ctl -D /pgdata/data -o "-c listen_addresses= -c unix_socket_directories=/tmp" -w -s start
        if [ "$DB" = postgres ]; then gosu postgres pg_restore --no-owner --no-privileges -h /tmp -U postgres -d postgres /pgdata/dump
        else gosu postgres pg_restore --create --no-owner --no-privileges -h /tmp -U postgres -d postgres /pgdata/dump; fi
        gosu postgres psql -h /tmp -U postgres --dbname="$DB" -Atc "select count(*) from information_schema.tables where table_schema not in ('pg_catalog', 'information_schema')" > /out/count.txt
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
        var tempName = "test-" + id.ToString("N");
        using var lease = temps.Begin(tempName);                         // this folder is work in progress: the sweep leaves it alone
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
            temps.Sweep();                                               // what a kill or a crash left (plain files) goes first
            temp = Path.Combine(dir, BackupDesk.TempFolder, tempName);
            BackupRules.PrivateDirectory(temp);
            var notes = new List<string>();
            var restores = 0;
            var number = 0;
            foreach (var f in manifest.Files.Where(f => f.Stack == stack || f.Kind == BackupRules.Stacks))
            {
                if (!FolderTarget.IsSafeName(f.File) || f.File.Length < 5) throw new Failure("name " + f.File);
                await using var stream = await files!.OpenReadAsync(f.File, ct) ?? throw new Failure("missing " + f.File);
                if (f.Kind == BackupRules.Stacks)
                {
                    // the stacks file holds secrets: it is checked on the stream (size and SHA-256) and never written to a file, never given to a helper
                    await CheckStreamAsync(f, stream, key, ct);
                    continue;
                }
                var work = Path.Combine(temp, "h" + (++number).ToString(CultureInfo.InvariantCulture));        // this file's own folder: its input, and (when a result is written) an empty output folder
                var plain = await DecryptCheckedAsync(f, stream, key, work, ct);
                await CheckAsync(f, plain, work, restores < MostRestores, notes, ct);
                if (f.Engine == "postgres" && f.Kind is BackupRules.DbOwn or BackupRules.DbShared) restores++;
                try { Directory.Delete(work, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }       // the plain file does not wait for the end of the test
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

    /// <summary>
    /// Decrypts one file of a set into <c>&lt;work&gt;/in/&lt;name&gt;.plain</c> (a private folder, the file 0600) and compares its size and SHA-256 with the manifest; the plain file is returned. A damaged file is <see cref="Failure"/>
    /// (<c>corrupt</c> or <c>sha_mismatch</c>) and leaves no file under the plain name.
    /// </summary>
    internal static async Task<string> DecryptCheckedAsync(ManifestFile f, Stream encrypted, byte[] key, string work, CancellationToken ct)
    {
        var input = Path.Combine(work, "in");
        BackupRules.PrivateDirectory(input);
        var plain = Path.Combine(input, f.File[..^4] + ".plain");
        try { await EncryptedStream.DecryptToFileAsync(encrypted, plain, key, ct); }
        catch (BackupException e) { throw new Failure("corrupt " + f.File + " " + e.Code); }
        await using var read = File.OpenRead(plain);
        if (read.Length != f.Size || Convert.ToHexStringLower(await SHA256.HashDataAsync(read, ct)) != f.Sha256) { read.Dispose(); try { File.Delete(plain); } catch (IOException) { } throw new Failure("sha_mismatch " + f.File); }
        return plain;
    }

    /// <summary>Decrypts a file into a hash and a count only (nothing is written) and compares both with the manifest.</summary>
    private static async Task CheckStreamAsync(ManifestFile f, Stream encrypted, byte[] key, CancellationToken ct)
    {
        await using var sink = new HashSink();
        try { await EncryptedStream.DecryptAsync(encrypted, sink, key, ct); }
        catch (BackupException e) { throw new Failure("corrupt " + f.File + " " + e.Code); }
        if (sink.Length != f.Size || sink.Hex() != f.Sha256) throw new Failure("sha_mismatch " + f.File);
    }

    /// <summary>A write-only stream that keeps nothing but the SHA-256 and the length of what is written to it.</summary>
    private sealed class HashSink : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _length;
        public string Hex() => Convert.ToHexStringLower(_hash.GetHashAndReset());
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { _hash.AppendData(buffer, offset, count); _length += count; }
        public override void Write(ReadOnlySpan<byte> buffer) { _hash.AppendData(buffer); _length += buffer.Length; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { Write(buffer.Span); return ValueTask.CompletedTask; }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) { Write(buffer, offset, count); return Task.CompletedTask; }
        protected override void Dispose(bool disposing) { if (disposing) _hash.Dispose(); base.Dispose(disposing); }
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
            var candidate = MachineTargets.Open(row, await keys.TargetPasswordAsync(row, ct));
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

    internal async Task CheckAsync(ManifestFile f, string plain, string work, bool mayRestore, List<string> notes, CancellationToken ct)
    {
        switch (f.Kind)
        {
            case BackupRules.DbGlobals:
                if (!Head(plain, 4096).Contains("ROLE ", StringComparison.Ordinal)) throw new Failure("globals_format");
                break;
            case BackupRules.Volume:
            {
                var input = await copies.HostPathAsync(Path.Combine(work, "in"), ct) ?? throw new Failure("no_host_path");
                if (await HelperAsync(VolumeCopies.ImageName, VolumeCopies.ImageTag, ["sh", "-c", "set -e; tar tzf \"/t/$0\" > /dev/null", Path.GetFileName(plain)], [new HelperMount("bind", input, "/t", true)], ListMemory, ListPids, ct) is not "ok") throw new Failure("tar_failed " + f.Part);
                notes.Add("volume " + f.Part + " listed");
                break;
            }
            case BackupRules.DbOwn or BackupRules.DbShared when f.Engine == "postgres":
            {
                if (!mayRestore) break;
                var output = Path.Combine(work, "out");
                BackupRules.PrivateDirectory(output);
                var input = await copies.HostPathAsync(Path.Combine(work, "in"), ct) ?? throw new Failure("no_host_path");
                var outHost = await copies.HostPathAsync(output, ct) ?? throw new Failure("no_host_path");
                var header = new byte[1024];
                await using (var h = File.OpenRead(plain)) header = header[..await h.ReadAsync(header, ct)];
                var tag = BackupRules.PostgresTag(BackupRules.DumpMajor(header));
                // the server's files live in a throw-away named volume (labelled, removed again); the helper has a memory and a process limit and a tmpfs of fixed size
                var volume = "dockerapp-restoretest-" + Guid.NewGuid().ToString("N")[..12];
                var made = await docker.CreateVolumeAsync(volume, ct, Labels);
                if (!made.Ok) throw new Failure("restore_failed " + f.Part + " volume " + made.Code);
                string run;
                try
                {
                    run = await HelperAsync("postgres", tag, ["sh", "-c", PostgresScript, Path.GetFileName(plain), f.Part],
                        [new HelperMount("bind", input, "/in", true), new HelperMount("bind", outHost, "/out", false), new HelperMount("volume", volume, "/pgdata", false), new HelperMount("tmpfs", "", "/tmp", false, TmpSize)], PostgresMemory, PostgresPids, ct);
                }
                finally
                {
                    var gone = await docker.RemoveVolumeAsync(volume, CancellationToken.None);
                    if (!gone.Ok && gone.Code != "not_found") log.LogWarning("A throw-away volume of a test restore could not be removed ({Code})", gone.Code);
                }
                if (run != "ok") throw new Failure("restore_failed " + f.Part + " " + run);
                var count = File.Exists(Path.Combine(output, "count.txt")) && int.TryParse((await File.ReadAllTextAsync(Path.Combine(output, "count.txt"), ct)).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
                if (count < 0 || !File.Exists(Path.Combine(output, "list.txt"))) throw new Failure("restore_no_result " + f.Part);
                notes.Add(f.Part + ": " + count.ToString(CultureInfo.InvariantCulture) + " tables restored (postgres " + tag + ")");
                break;
            }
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

    private async Task<string> HelperAsync(string imageName, string imageTag, IReadOnlyList<string> cmd, IReadOnlyList<HelperMount> mounts, long memory, int pids, CancellationToken ct)
    {
        var spec = new HelperSpec(imageName + (imageTag.StartsWith("sha256:", StringComparison.Ordinal) ? "@" : ":") + imageTag, cmd, mounts, Labels, memory, pids);
        var reply = await docker.RunHelperAsync("dockerapp-restoretest-" + Guid.NewGuid().ToString("N")[..12], imageName, imageTag, spec, ct);
        // "ok", the program's exit code, or the fixed code of the step that did not get it to run; never anything the program said
        return reply.Ok ? (reply.Value == 0 ? "ok" : "exit " + reply.Value.ToString(CultureInfo.InvariantCulture)) : "helper " + reply.Code;
    }
}
