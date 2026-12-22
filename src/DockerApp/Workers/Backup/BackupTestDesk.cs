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

/// <summary>What a try of the test restore gave: the stored row, or the fixed code of why none was made (<c>test_busy</c>, <c>backup_busy</c>, <c>restore_busy</c>, or a <c>nas_</c> code: the NAS could not be woken or held). Nothing is stored and no notice is queued then.</summary>
public sealed record TestOutcome(TestRow? Row, string? Refused = null);

/// <summary>
/// The test restore of the machine backup (decision 188): it takes the newest complete set, picks ONE stack (round robin, the last one is stored), decrypts that stack's files with <see cref="EncryptedStream.DecryptToFileAsync"/> into a private temp folder,
/// checks every SHA-256 against the manifest, lists each volume archive with a throw-away helper container (<c>tar</c>), lists each PostgreSQL dump with <c>pg_restore --list</c> and restores it into a throw-away postgres container of the dump's own major version,
/// where the tables are counted. Each helper gets a folder of its own that holds ONLY its input file (mounted read-only), an empty output folder when it writes a result, and no more than 1 GiB of memory and 512 processes; the postgres helper restores into a throw-away named
/// volume (labelled <c>docker-app.test-restore=1</c>, removed again). The NAS is opened only when no target of the machine's own holds the newest set, under a lease that is released whatever happens (decision 206); a NAS that cannot be woken or held is no failed test. The stored stacks file (it holds secrets) is never written for a test: its fingerprint is checked on the stream. Every helper carries the label <c>docker-app.test-restore=1</c> and is removed again whatever happens (the helper path of decision 69). The result is stored; a failure queues a hub message. A set that does not exist yet is
/// no failure (<c>none</c>).
/// </summary>
public sealed class BackupTestDesk(DockerAccess docker, VolumeCopies copies, BackupKeys keys, BackupStore store, BackupTemp temps, NasTargets nas, MachineJobLock exclusive, HubMessages messages, EventMessages texts, NpgsqlDataSource db, TimeProvider time, ILogger<BackupTestDesk> log)
{
    public const string Label = "docker-app.test-restore", StackKey = "rr_last";

    /// <summary>
    /// The listing of an archive made without a database's folders (decision 207): $0 the archive, $1 the time the set was made (seconds since 1970), the rest those folders. It must read to its end, and when it holds no file the live volume must hold none OLDER than
    /// the set beside those folders (exit 5): a file the app wrote since is no fault of the set.
    /// </summary>
    public const string RestScript = """
        set -e
        tar tzf "/t/$0" > /dev/null
        if tar tzf "/t/$0" | grep -qv '/$'; then exit 0; fi
        since=$1; shift
        n=$#
        while [ "$n" -gt 0 ]; do k=$1; shift; set -- "$@" -path "./$k" -prune -o; n=$((n-1)); done
        cd /live
        [ -z "$(find . "$@" ! -type d -exec stat -c %Y {} + | awk -v t="$since" '$1 < t' | head -n 1)" ] || exit 5
        """;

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

    /// <summary>How the NAS may be reached: woken (with the name of the person whose click this is, or as the nightly wake), or only under a lease that is held already.</summary>
    private sealed record Reach(bool MayWake, string? Person, NasSession? Held);

    /// <summary>The NAS could not be woken or held, so there is no test (not a failed one).</summary>
    private sealed class NasAway(string code) : Exception(code)
    {
        public string Code { get; } = code;
    }

    /// <summary>Makes one test and stores its result; null when none was made (see <see cref="TryRunAsync"/>).</summary>
    public async Task<TestRow?> RunAsync(CancellationToken ct) => (await TryRunAsync(null, ct)).Row;

    /// <summary>Makes one test on its own: it holds the machine's job lock, so never beside a backup or a restore. <paramref name="confirmedBy"/> names the person whose click or approval this is (the NAS app then wakes the NAS by day too); null is the automatic wake of its own hours.</summary>
    public async Task<TestOutcome> TryRunAsync(string? confirmedBy, CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, ct)) return new TestOutcome(null, "test_busy");
        try
        {
            if (!exclusive.TryTake(MachineJobLock.Test)) return new TestOutcome(null, exclusive.Holder == MachineJobLock.Restore ? "restore_busy" : "backup_busy");
            try { return await StoreAsync(await DoAsync(new Reach(true, confirmedBy, null), ct)); }
            finally { exclusive.Release(MachineJobLock.Test); }
        }
        finally { _one.Release(); }
    }

    /// <summary>The weekly test inside a daily run that holds the job lock: it reaches the NAS only under the run's own lease (<paramref name="held"/>; the automatic wake is allowed once a night, so it never wakes it), else it tests what the machine's own targets hold.</summary>
    public async Task<TestOutcome> RunInBackupAsync(NasSession? held, CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, ct)) return new TestOutcome(null, "test_busy");
        try { return await StoreAsync(await DoAsync(new Reach(false, null, held), ct)); }
        finally { _one.Release(); }
    }

    private async Task<TestOutcome> StoreAsync(TestOutcome outcome)
    {
        if (outcome.Row is not { } row) return outcome;
        if (row is { State: "ok", Stack: { } tested }) await store.SetStateAsync(StackKey, tested, CancellationToken.None);       // the round robin moves only with a good test: a failed stack is the next one tried again
        await store.InsertTestAsync(row, CancellationToken.None);
        if (row.State == "failed")
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            await messages.QueueAsync(tx, texts.BackupTestFailed(row.Stack ?? row.SetName), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        return outcome;
    }

    private async Task<TestOutcome> DoAsync(Reach reach, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var id = Ids.New();
        string setName = "";
        string? stack = null, temp = null;
        var tempName = "test-" + id.ToString("N");
        using var lease = temps.Begin(tempName);                         // this folder is work in progress: the sweep leaves it alone
        ReadTarget? open = null;
        NasSession? nasLease = null;
        CancellationTokenSource? held = null;
        byte[]? key = null;
        try
        {
            key = await keys.BackupKeyAsync(ct) ?? throw new Failure("key");
            var (found, files, manifest, opener) = await NewestSetAsync(key, reach, ct);
            open = found;
            if (opener is not null && !ReferenceEquals(opener, key)) { CryptographicOperations.ZeroMemory(key); key = opener; }
            nasLease = open?.Lease;
            held = CancellationTokenSource.CreateLinkedTokenSource(ct, nasLease?.Lost ?? CancellationToken.None);       // a lease that ends under the test stops it
            ct = held.Token;
            if (manifest is null) return new TestOutcome(new TestRow(id, now, "", null, "none", "no_set"));
            setName = manifest.Set;
            stack = BackupRules.NextStack(manifest.Files.Select(f => f.Stack).OfType<string>(), await store.StateAsync(StackKey, ct));
            var dir = copies.Dir ?? throw new Failure("no_backup_dir");
            temps.Sweep();                                               // what a kill or a crash left (plain files) goes first
            temp = Path.Combine(dir, BackupDesk.TempFolder, tempName);
            BackupRules.PrivateDirectory(temp);
            var notes = new List<string>();
            var restores = 0;
            var number = 0;
            var checks = manifest.Files.Where(f => f.Stack == stack || f.Kind is BackupRules.Stacks or BackupRules.Folders).ToList();
            foreach (var f in checks)
            {
                if (!FolderTarget.IsSafeName(f.File) || f.File.Length < 5) throw new Failure("name " + f.File);
                await using var stream = await files!.OpenReadAsync(f.File, ct) ?? throw new Failure("missing " + f.File);
                if (f.Kind is BackupRules.Stacks or BackupRules.Folders)
                {
                    // the stacks file and the folder archives hold secrets: it is checked on the stream (size and SHA-256) and never written to a file, never given to a helper
                    await CheckStreamAsync(f, stream, key, ct);
                    continue;
                }
                var work = Path.Combine(temp, "h" + (++number).ToString(CultureInfo.InvariantCulture));        // this file's own folder: its input, and (when a result is written) an empty output folder
                var plain = await DecryptCheckedAsync(f, stream, key, work, ct);
                await CheckAsync(f, plain, work, restores < MostRestores, notes, ct, liveSince: manifest.Time);
                if (f.Engine == "postgres" && f.Kind is BackupRules.DbOwn or BackupRules.DbShared) restores++;
                try { Directory.Delete(work, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }       // the plain file does not wait for the end of the test
            }
            return Done("ok", Cut($"{checks.Count} files match" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : "")));
        }
        catch (NasAway a)
        {
            log.LogWarning("No test restore: the NAS could not be woken ({Code})", a.Code);
            return new TestOutcome(null, a.Code);
        }
        catch (Exception) when ((nasLease ?? reach.Held)?.LostCode is not null)  // whatever broke after the lease ended is the lease's doing
        {
            var code = (nasLease ?? reach.Held)!.LostCode;
            log.LogWarning("No test restore: the NAS could not be held ({Code})", code);
            return new TestOutcome(null, code);
        }
        catch (Failure f) { return Done("failed", Cut(f.Message)); }
        catch (BackupException e) { return Done("failed", "manifest " + e.Code); }
        catch (BackupTargetException e) { return Done("failed", "target " + e.Code); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NpgsqlException or InvalidOperationException or JsonException)
        {
            log.LogWarning("A test restore failed: {Kind}", e.GetType().Name);
            return Done("failed", "error");
        }
        finally
        {
            if (temp is not null) { try { Directory.Delete(temp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The folder of a test restore could not be removed"); } }
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            held?.Dispose();
            if (open is not null) await open.DisposeAsync();             // the NAS's lease goes with it, unless the backup run holds it
        }

        TestOutcome Done(string state, string detail) => new(new TestRow(id, now, setName, stack, state, detail));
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

    /// <summary>
    /// The newest complete set (one with a manifest) and its manifest, on the open target that holds it. The machine's own targets are looked at first; the NAS is asked (and so woken) only when none of them holds the newest good run's set, or when no run tells
    /// which that is and they hold none. An unreadable manifest of the newest set is a failure: a backup that cannot be read is no backup.
    /// </summary>
    private async Task<(ReadTarget? Open, IBackupTarget? Files, Manifest? Manifest, byte[]? Key)> NewestSetAsync(byte[] key, Reach reach, CancellationToken ct)
    {
        ReadTarget? best = null;
        string? bestName = null;
        var keep = false;

        async Task LookAsync(TargetRow row, string? person, NasSession? held)
        {
            var open = await nas.OpenReadAsync(row, ct, person, held, NasUse.Test);
            try
            {
                if (await NewestCompleteAsync(open.Target, ct) is not { } name || bestName is not null && SetTime(name) <= SetTime(bestName)) return;
                if (best is not null) await best.DisposeAsync();
                (best, bestName, open) = (open, name, null!);
            }
            finally { if (open is not null) await open.DisposeAsync(); }
        }

        try
        {
            var rows = await store.TargetsAsync(true, ct);
            foreach (var row in rows.Where(r => !r.IsNas))
            {
                try { await LookAsync(row, null, null); }
                catch (BackupTargetException e) { log.LogWarning("A target could not be looked at for the test: {Code}", e.Code); }
            }
            if (rows.FirstOrDefault(r => r.IsNas) is { } nasRow && !(bestName is not null && (await store.LastGoodAsync(ct) is not { } good || SetTime(bestName) >= SetTime(good.SetName))))
            {
                if (!reach.MayWake && reach.Held is null) throw new NasAway("nas_not_held");
                try { await LookAsync(nasRow, reach.Person, reach.Held); }
                catch (BackupTargetException e) when (e.Code.StartsWith("nas_", StringComparison.Ordinal)) { throw new NasAway(e.Code); }      // the NAS app's refusal or a NAS that did not wake; a fault of the open target is a failed test
            }
            if (best is null || bestName is null) return (null, null, null, null);
            var files = await best.Target.SetAsync(bestName, false, ct);
            var encrypted = await files.ReadAsync(BackupRules.ManifestFileName, ct) ?? throw new Failure("manifest_missing");
            var (plain, opener) = await KeyBeside.OpenManifestAsync(best.Target, encrypted, key, ct);
            var manifest = BackupRules.ReadManifest(plain) ?? throw new Failure("manifest_format");
            if (manifest.Set != bestName) throw new Failure("manifest_set");
            keep = true;
            return (best, files, manifest, opener);
        }
        finally { if (!keep && best is not null) await best.DisposeAsync(); }
    }

    private static DateTimeOffset SetTime(string name) => BackupRules.ParseSet(name)?.Time ?? DateTimeOffset.MinValue;

    private static async Task<string?> NewestCompleteAsync(IMachineTarget target, CancellationToken ct)
    {
        foreach (var name in (await target.ListSetsAsync(ct)).OrderByDescending(n => n, StringComparer.Ordinal))
            if (await (await target.SetAsync(name, false, ct)).ReadAsync(BackupRules.ManifestFileName, ct) is not null) return name;
        return null;
    }

    // ---- what each kind of file is checked with

    internal async Task CheckAsync(ManifestFile f, string plain, string work, bool mayRestore, List<string> notes, CancellationToken ct, DateTimeOffset? liveSince = null)
    {
        switch (f.Kind)
        {
            case BackupRules.DbGlobals:
                if (!Head(plain, 4096).Contains("ROLE ", StringComparison.Ordinal)) throw new Failure("globals_format");
                break;
            case BackupRules.Volume:
            {
                var input = await copies.HostPathAsync(Path.Combine(work, "in"), ct) ?? throw new Failure("no_host_path");
                List<HelperMount> mounts = [new HelperMount("bind", input, "/t", true)];
                string[] command = ["sh", "-c", "set -e; tar tzf \"/t/$0\" > /dev/null", Path.GetFileName(plain)];
                // the test (not the restore: files made since the backup are no fault there) compares an archive without database folders with the live volume, when there is one (a mount would make a missing one)
                if (liveSince is { } since && f.Without is { Count: > 0 } without && without.All(w => VolumeRules.Folder(w) == w) && (await docker.VolumeExistsAsync(f.Part, ct)) is { Ok: true, Value: true })
                {
                    mounts.Add(new HelperMount("volume", f.Part, "/live", true));
                    command = ["sh", "-c", RestScript, Path.GetFileName(plain), since.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), .. without, .. (f.Skip ?? []).Where(s => VolumeRules.Folder(s) == s)];
                }
                var listed = await HelperAsync(VolumeCopies.ImageName, VolumeCopies.ImageTag, command, mounts, ListMemory, ListPids, ct);
                if (listed != "ok") throw new Failure((listed == "exit 5" ? "volume_empty " : "tar_failed ") + f.Part);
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
