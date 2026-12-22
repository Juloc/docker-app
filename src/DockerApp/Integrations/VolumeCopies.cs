using System.Text.RegularExpressions;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>What a backup of a volume gave: <c>ok</c> or a fixed code, and the file, its size and its fingerprint.</summary>
public sealed record BackupResult(string Code, string? Path = null, long Size = 0, string? Sha256 = null, string? StackProject = null, string? StackVolume = null)
{
    public bool Ok => Code == "ok";
}

/// <summary>
/// How a copy of a volume is made and put back (decision 69): a throw-away helper container from a small pinned image mounts the volume read only and the machine's backup folder, writes <c>tar.gz</c> and a <c>sha256</c> file beside it, and goes
/// away (the machine backup does not use this: it streams the archive, <see cref="StreamAsync"/>); a restore makes the volume again and unpacks the file into it after the fingerprint has been checked. The backup folder is <c>DOCKER_BACKUP_DIR</c> inside the app (the stack file mounts the machine's folder there); the helper needs the HOST's
/// path of it, which <c>DOCKER_BACKUP_HOST_DIR</c> says or, when it is not set, Docker says about the app's own mount. No name ever stands in a shell line: the file name is an argument of the command (<c>$0</c>), the volume is a mount.
/// </summary>
public sealed partial class VolumeCopies(DockerAccess docker, IConfiguration configuration, TimeProvider time, ILogger<VolumeCopies> log)
{
    /// <summary>The helper's image: busybox 1.38.0 by the fingerprint Docker Hub gave for that tag on 2026-12-07 (the fingerprint decides what runs, the tag only says what it was).</summary>
    public const string ImageName = "busybox", ImageTag = "sha256:a46257e06c82ad85242d0d38077d0a52d9896389ca60a1a59d3463db586e5fa4", ImageVersion = "1.38.0";
    public const string ImageRef = ImageName + "@" + ImageTag;

    [GeneratedRegex(@"^[0-9a-f]{64}\b")] private static partial Regex Fingerprint();

    private string? _hostDir;

    /// <summary>The backup folder inside the app, when one is set and exists.</summary>
    public string? Dir => configuration["DOCKER_BACKUP_DIR"] is { Length: > 0 } d && Path.IsPathRooted(d) && Directory.Exists(d) ? d.TrimEnd('/') : null;

    /// <summary>The disk the backup folder lives on: its size and the free room.</summary>
    public BackupSpace Space()
    {
        if (Dir is not { } dir) return BackupSpace.None;
        try
        {
            var disk = new DriveInfo(dir);
            return new BackupSpace(dir, disk.TotalSize, disk.AvailableFreeSpace);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return BackupSpace.None; }
    }

    private async Task<string?> HostDirAsync(CancellationToken ct)
    {
        if (_hostDir is not null) return _hostDir;
        if (Dir is not { } dir) return null;
        var host = configuration["DOCKER_BACKUP_HOST_DIR"] is { Length: > 0 } set ? set : await docker.OwnMountSourceAsync(dir, ct);
        return _hostDir = host is { Length: > 0 } && Path.IsPathRooted(host) ? host.TrimEnd('/') : null;
    }

    /// <summary>The path of the HOST that a path below the backup folder (inside the app) has, for a helper that mounts it; null when there is no backup folder or the path is not below it.</summary>
    public async Task<string?> HostPathAsync(string localPath, CancellationToken ct)
    {
        if (Dir is not { } dir || await HostDirAsync(ct) is not { } host) return null;
        var full = System.IO.Path.GetFullPath(localPath);
        return full.StartsWith(dir + "/", StringComparison.Ordinal) && !full.Contains("..") ? host + full[dir.Length..] : null;
    }

    private static string HelperName() => "dockerapp-helper-" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>The program of the streamed archive of the machine backup (decision 188): a tar of the volume (mounted at <c>/vol</c>, read only) as gzip on standard output. Exit code 1 of tar means "a file changed as we read it" (a volume in use).</summary>
    public static readonly string[] StreamCommand = ["tar", "czf", "-", "-C", "/vol", "."];

    /// <summary>The arguments that leave the content of a database's folders out of an archive (decision 207). The folder itself stays in it, empty, with its owner and mode, so a put-back into a new volume makes it again. The names passed <see cref="VolumeRules.Folder"/>: no pattern characters.</summary>
    public static string[] Excludes(IReadOnlyList<string>? without) => [.. (without ?? []).Select(f => "--exclude=./" + f + "/*")];

    /// <summary><see cref="StreamCommand"/> without those folders.</summary>
    public static string[] StreamArgs(IReadOnlyList<string>? without) => ["tar", "czf", "-", "-C", "/vol", .. Excludes(without), "."];

    /// <summary>
    /// BusyBox's <c>tar</c> unpacks a symbolic link without its owner (it comes out as root's): each link of the archive <c>$file</c> gets it from the archive's own list, in the same helper image that wrote it. Run in the volume's root; the arguments name
    /// folders that are left alone. Cosmetic, so it never fails a put-back (a name the list cannot show plainly is skipped).
    /// </summary>
    private const string LinkOwners = """
        tar tvzf "$file" | while read -r mode owner size day clock name; do
          case "$mode" in l*) ;; *) continue ;; esac
          name=${name%% -> *}
          for k in "$@"; do case "${name#./}" in "$k"/*) continue 2 ;; esac; done
          if [ -L "$name" ]; then chown -h "${owner%/*}:${owner#*/}" "$name" || :; fi
        done
        """;

    /// <summary>The script that unpacks a whole archive into a new volume: $0 the archive's name in <c>/backup</c>, $1 its SHA-256.</summary>
    public const string UnpackScript = """
        set -e
        echo "$1  /backup/$0" | sha256sum -c -
        file="/backup/$0"
        tar xzf "$file" -C /vol
        cd /vol
        set --

        """ + LinkOwners;

    /// <summary>
    /// The script that puts an archive back into a volume in which a database keeps folders (decision 207): $0 the archive's name in <c>/backup</c>, $1 its SHA-256, the rest the database's folders. Those folders are neither removed nor written. EVERY check comes before the
    /// first removal: the fingerprint, the archive read to its end, the database folders reached through real folders only (exit 4), and no database's files (<c>PG_VERSION</c>, <c>ibdata1</c>) anywhere else unless the archive holds them too (exit 5: something
    /// is not where the plan thinks it is). Then everything beside the database folders goes, and the archive is unpacked without them. A database folder that is not there is made empty from the archive (BusyBox: the pattern <c>folder/?*</c>, because <c>folder/*</c> would leave the folder itself out too).
    /// </summary>
    public const string MergeScript = """
        # put back beside a database's folders
        set -eu
        vol=/vol; in=/backup
        file="$in/$0"; sum=$1; shift
        echo "$sum  $file" | sha256sum -c - > /dev/null
        tar tzf "$file" > /dev/null
        cd "$vol"
        keeps="|"
        for k in "$@"; do
          p=""; old=$IFS; IFS=/
          for s in $k; do p="${p:+$p/}$s"; if [ -L "$p" ] || { [ -e "$p" ] && [ ! -d "$p" ]; }; then exit 4; fi; done
          IFS=$old
          keeps="$keeps$k|"
        done
        strange=$(find . \( -name PG_VERSION -o -name ibdata1 \) -print | while IFS= read -r x; do
          hit=""; for k in "$@"; do case "${x#./}" in "$k"/*) hit=1 ;; esac; done
          [ -n "$hit" ] || tar tzf "$file" | grep -qxF -- "$x" || echo "$x"
        done)
        [ -z "$strange" ] || exit 5
        clean() {
          for e in "$1"/* "$1"/.[!.]* "$1"/..?*; do
            [ -e "$e" ] || [ -L "$e" ] || continue
            r=${e#./}
            case "$keeps" in
              *"|$r|"*) ;;
              *"|$r/"*) clean "$e" ;;
              *) rm -rf -- "$e" ;;
            esac
          done
        }
        clean .
        skip=""
        for k in "$@"; do if [ -d "$k" ]; then skip="$skip --exclude=./$k"; else skip="$skip --exclude=./$k/?*"; fi; done
        set -f
        tar xzf "$file" -C "$vol" --numeric-owner $skip
        set +f

        """ + LinkOwners;

    /// <summary>
    /// Streams the archive of a volume to <paramref name="consume"/> and writes NO file: the same helper image as <see cref="BackupAsync"/>, run by the docker program the app already uses (<see cref="ComposeCli.RunHelperToStreamAsync"/>), with the volume as its only mount (read only), no network,
    /// no log driver and no folder of the backup. The answer's exit code is tar's: 0 is good, 1 is "changed while read" (the caller keeps the piece and marks it), anything else is a failure.
    /// </summary>
    public Task<ComposeResult> StreamAsync(ComposeCli compose, string volume, Func<Stream, CancellationToken, Task> consume, CancellationToken ct, IReadOnlyList<string>? without = null) =>
        compose.RunHelperToStreamAsync(HelperName(), ImageRef, volume, StreamArgs(without), consume, ComposeCli.ExecLimit, ct);

    private static string Code(EngineReply<int> reply) => reply.Ok ? (reply.Value == 0 ? "ok" : "failed") : reply.Code;

    /// <summary>Makes the copy of a volume as <c>vol-name-date-id.tar.gz</c> with its <c>.sha256</c>. The file is checked (it exists, it has a size, its fingerprint file holds a fingerprint); a failed copy leaves no file behind.</summary>
    public async Task<BackupResult> BackupAsync(string volume, Guid id, CancellationToken ct, IReadOnlyList<string>? without = null)
    {
        if (Dir is not { } dir) return new BackupResult("no_backup_dir");
        if (await HostDirAsync(ct) is not { } host) return new BackupResult("no_backup_dir");
        var file = CopyRules.FileName(volume, time.GetUtcNow(), id);
        var facts = await docker.InspectVolumeAsync(volume, ct);                                    // the Compose labels, to put back at a restore (STORAGE-3, ENGINE-7); a volume that cannot be read keeps none
        var project = facts.Ok ? facts.Value!.Stack : null;
        var key = project is null || !facts.Ok ? null : facts.Value!.Key;
        var path = dir + "/" + file;
        var script = "set -e; umask 077; tar czf \"/backup/$0\" -C /vol \"$@\" .; cd /backup; sha256sum \"$0\" > \"$0.sha256\"";
        HelperSpec spec = new(ImageRef, ["sh", "-c", script, file, .. Excludes(without)],
            [new HelperMount("volume", volume, "/vol", true), new HelperMount("bind", host, "/backup", false)]);
        var run = await docker.RunHelperAsync(HelperName(), ImageName, ImageTag, spec, ct);
        var code = Code(run);
        if (code != "ok") { Discard(path); return new BackupResult(code == "failed" ? "copy_failed" : code); }
        try
        {
            var size = new FileInfo(path) is { Exists: true } info ? info.Length : -1;
            var sha = Fingerprint().Match(File.ReadAllText(path + ".sha256")) is { Success: true } m ? m.Value : null;
            if (size < 0 || sha is null) { Discard(path); return new BackupResult("copy_failed"); }
            return new BackupResult("ok", path, size, sha, project, key);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("The file of a copy could not be read back: {Reason}", e.GetType().Name);
            Discard(path);
            return new BackupResult("copy_failed");
        }
    }

    /// <summary>
    /// Puts a copy back: the volume is made again (one that exists is <c>exists</c>, nothing is touched), the helper checks the fingerprint and unpacks the archive into it. A restore that fails removes the volume it made, so nothing half is left.
    /// </summary>
    public async Task<string> RestoreAsync(CopyRow copy, CancellationToken ct)
    {
        if (Dir is not { } dir || await HostDirAsync(ct) is not { } host) return "no_backup_dir";
        if (CopyFile(copy, dir) is not { } file) return "restore_failed";
        var expected = copy.Sha256!;
        var labels = new Dictionary<string, string>();
        if (copy.StackProject is not null) labels["com.docker.compose.project"] = copy.StackProject;
        if (copy.StackProject is not null && copy.StackVolume is not null) labels["com.docker.compose.volume"] = copy.StackVolume;
        return await UnpackAsync(copy.Target, labels, host, file, expected, ct);
    }

    /// <summary>The name of a copy's file when the copy can be used: a file of ours in the backup folder, with its side file and the fingerprint of the row (the row decides, never the side file alone, STORAGE-4); else null.</summary>
    private static string? CopyFile(CopyRow copy, string dir)
    {
        var file = System.IO.Path.GetFileName(copy.Path);
        return CopyRules.IsCopyFile(file) && System.IO.Path.GetDirectoryName(copy.Path) == dir && File.Exists(copy.Path) && File.Exists(copy.Path + ".sha256") && copy.Sha256 is { Length: 64 } ? file : null;
    }

    /// <summary>Puts a copy back into its volume beside the database folders <paramref name="keep"/> (<see cref="MergeScript"/>); the volume stays whatever happens.</summary>
    public async Task<string> MergeCopyAsync(CopyRow copy, IReadOnlyList<string> keep, CancellationToken ct)
    {
        if (Dir is not { } dir || await HostDirAsync(ct) is not { } host) return "no_backup_dir";
        return CopyFile(copy, dir) is { } file ? await MergeAsync(copy.Target, keep, host, file, copy.Sha256!, ct) : "restore_failed";
    }

    /// <summary>The same for the plain archive of a machine backup (as <see cref="RestoreArchiveAsync"/> takes it).</summary>
    public async Task<string> MergeArchiveAsync(string volume, IReadOnlyList<string> keep, string folder, string file, string sha256, CancellationToken ct)
    {
        if (sha256.Length != 64 || file.Length == 0 || file.Contains('/') || await HostPathAsync(folder, ct) is not { } host) return "restore_failed";
        if (!File.Exists(System.IO.Path.Combine(folder, file))) return "restore_failed";
        return await MergeAsync(volume, keep, host, file, sha256, ct);
    }

    private async Task<string> MergeAsync(string volume, IReadOnlyList<string> keep, string host, string file, string expected, CancellationToken ct)
    {
        if (keep.Count == 0 || keep.Any(k => VolumeRules.Folder(k) != k)) return "restore_failed";          // a name that is not a plain folder is never guessed at
        HelperSpec spec = new(ImageRef, ["sh", "-c", MergeScript, file, expected, .. keep],
            [new HelperMount("volume", volume, "/vol", false), new HelperMount("bind", host, "/backup", true)]);
        var code = Code(await docker.RunHelperAsync(HelperName(), ImageName, ImageTag, spec, ct));
        return code == "failed" ? "restore_failed" : code;
    }

    /// <summary>
    /// Puts the archive of a machine backup into a volume that does not exist (decision 203): <paramref name="folder"/> is a folder of this app below the backup folder that holds the plain archive <paramref name="file"/> (and nothing else); the helper gets that folder
    /// read only, checks <paramref name="sha256"/> and unpacks the archive. <paramref name="labels"/> are the Compose labels the live volume had, given back so Compose takes the volume as its own again. A failure removes the volume it made.
    /// </summary>
    public async Task<string> RestoreArchiveAsync(string volume, IReadOnlyDictionary<string, string> labels, string folder, string file, string sha256, CancellationToken ct)
    {
        if (sha256.Length != 64 || file.Length == 0 || file.Contains('/') || await HostPathAsync(folder, ct) is not { } host) return "restore_failed";
        if (!File.Exists(System.IO.Path.Combine(folder, file))) return "restore_failed";
        return await UnpackAsync(volume, labels, host, file, sha256, ct);
    }

    private async Task<string> UnpackAsync(string volume, IReadOnlyDictionary<string, string> labels, string host, string file, string expected, CancellationToken ct)
    {
        var exists = await docker.VolumeExistsAsync(volume, ct);
        if (!exists.Ok) return exists.Code;
        if (exists.Value) return "exists";
        var made = await docker.CreateVolumeAsync(volume, ct, labels);
        if (!made.Ok) return made.Code;
        HelperSpec spec = new(ImageRef, ["sh", "-c", UnpackScript, file, expected],
            [new HelperMount("volume", volume, "/vol", false), new HelperMount("bind", host, "/backup", true)]);
        var code = Code(await docker.RunHelperAsync(HelperName(), ImageName, ImageTag, spec, ct));
        if (code == "ok") return "ok";
        var gone = await docker.RemoveVolumeAsync(volume, CancellationToken.None);
        if (!gone.Ok) log.LogWarning("The volume of a failed restore could not be removed ({Code})", gone.Code);
        return code == "failed" ? "restore_failed" : code;
    }

    /// <summary>
    /// Puts one small file into a volume that a new app will mount (decision 79: the app's <c>install.json</c>): the volume is made first when it does not exist (with the labels Compose gives its own, so Compose takes it as its own at the first start), the
    /// text goes into a file of mode 0600 in the backup folder, and the helper copies it into the volume, gives it to <paramref name="owner"/> (a user id) and mode 0600. The text is never a command argument or an environment value (a container's
    /// settings can be read from Docker); the temporary file is deleted whatever happened. An existing file of that name is replaced. <paramref name="folder"/> is the folder of the volume the file goes into ("" for the root; the parts of
    /// <see cref="DockerApp.Install.InstallRules.LinkFolder"/>, already checked): it is an argument of the helper's command, never a part of its text.
    /// </summary>
    public async Task<string> PutFileAsync(string project, string volumeKey, string folder, string fileName, string text, int owner, CancellationToken ct)
    {
        if (Dir is not { } dir || await HostDirAsync(ct) is not { } host) return "no_backup_dir";
        var volume = project + "_" + volumeKey;
        var exists = await docker.VolumeExistsAsync(volume, ct);
        if (!exists.Ok) return exists.Code;
        var created = !exists.Value;
        if (created)
        {
            var made = await docker.CreateVolumeAsync(volume, ct, new Dictionary<string, string> { ["com.docker.compose.project"] = project, ["com.docker.compose.volume"] = volumeKey });
            if (!made.Ok) return made.Code;
        }
        var temp = ".put-" + Guid.NewGuid().ToString("N") + ".tmp";
        var path = dir + "/" + temp;
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;       // 0600 from the first byte
            await using (var stream = new FileStream(path, options))
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text), ct);
            HelperSpec spec = new(ImageRef, ["sh", "-c", PutCommand(created), temp, fileName, owner.ToString(System.Globalization.CultureInfo.InvariantCulture), folder],
                [new HelperMount("volume", volume, "/vol", false), new HelperMount("bind", host, "/put", true)]);
            var code = Code(await docker.RunHelperAsync(HelperName(), ImageName, ImageTag, spec, ct));
            return code == "failed" ? "copy_failed" : code;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A file for a new volume could not be written: {Reason}", e.GetType().Name);
            return "copy_failed";
        }
        finally { Discard(path); }
    }

    /// <summary>
    /// The helper's shell line of <see cref="PutFileAsync"/>. A volume this call made is given to the owner as a whole (mode 0755, as the image's own folder would have it): once it holds a file, Docker no longer copies the image's folder and its owner into it at the first
    /// start, and the app (not root) could not write there. A volume that already existed is never touched except for the folders below it that are missing (each one this call makes is given to the owner, mode 0700; one that exists keeps its owner and mode) and the one file.
    /// The arguments: $0 the temporary file, $1 the file's name, $2 the owner, $3 the folder (parts separated by a slash, each one checked by the caller; no pattern characters, and globbing is off).
    /// </summary>
    public static string PutCommand(bool volumeCreated) =>
        "set -e; set -f; umask 077; d=/vol; IFS=/; for p in $3; do d=\"$d/$p\"; if [ ! -d \"$d\" ]; then mkdir \"$d\"; chown \"$2\" \"$d\"; chmod 700 \"$d\"; fi; done; unset IFS; "
        + "cp \"/put/$0\" \"$d/$1\"; chown \"$2\" \"$d/$1\"; chmod 600 \"$d/$1\"" + (volumeCreated ? "; chown \"$2\" /vol; chmod 755 /vol" : "");

    /// <summary>Takes one file out of a folder of a volume again ("" for the root; a failed install must not leave its code behind); a file that is not there is fine. The folder is an argument of the helper, as in <see cref="PutFileAsync"/>.</summary>
    public async Task<string> DeleteFileAsync(string project, string volumeKey, string folder, string fileName, CancellationToken ct)
    {
        var volume = project + "_" + volumeKey;
        var exists = await docker.VolumeExistsAsync(volume, ct);
        if (!exists.Ok) return exists.Code;
        if (!exists.Value) return "ok";
        HelperSpec spec = new(ImageRef, ["sh", "-c", "rm -f \"/vol/$1/$0\"", fileName, folder], [new HelperMount("volume", volume, "/vol", false)]);
        var code = Code(await docker.RunHelperAsync(HelperName(), ImageName, ImageTag, spec, ct));
        return code == "failed" ? "copy_failed" : code;
    }

    /// <summary>Removes the file of a copy and its fingerprint file; false when one could not be removed (a file that is not there is removed).</summary>
    public bool Remove(string path)
    {
        if (Dir is not { } dir || System.IO.Path.GetDirectoryName(path) != dir || !CopyRules.IsCopyFile(System.IO.Path.GetFileName(path))) return false;
        try
        {
            File.Delete(path);
            File.Delete(path + ".sha256");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A copy could not be removed: {Reason}", e.GetType().Name);
            return false;
        }
    }

    private void Discard(string path)
    {
        try { File.Delete(path); File.Delete(path + ".sha256"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
