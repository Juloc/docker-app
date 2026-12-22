using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Base.Web.Backup;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace DockerApp.Backup;

/// <summary>
/// The pinned host key of an SFTP target (decision 188, addendum): <c>"&lt;alg&gt; SHA256:&lt;base64 without padding&gt;"</c>, the form of <c>ssh-keygen -lf</c> with the algorithm of the key first. The fingerprint is SHA-256 of the key blob the server sent;
/// the pin is compared in constant time. A pin that is not of this form never matches.
/// </summary>
public static partial class SftpPin
{
    [GeneratedRegex(@"^[a-z0-9@._-]{1,60} SHA256:[A-Za-z0-9+/]{43}\z")]
    private static partial Regex Form();

    public static bool IsWellFormed(string? pin) => pin is not null && pin.Length <= 120 && Form().IsMatch(pin);

    /// <summary>An RSA key is one key whatever signature the server names (<c>rsa-sha2-256</c>, <c>rsa-sha2-512</c>); the pin says <c>ssh-rsa</c>.</summary>
    public static string Algorithm(string name) => name is "rsa-sha2-256" or "rsa-sha2-512" ? "ssh-rsa" : name;

    public static string Format(string algorithm, byte[] keyBlob) => Algorithm(algorithm) + " SHA256:" + Convert.ToBase64String(SHA256.HashData(keyBlob)).TrimEnd('=');

    public static bool Matches(string? pin, string algorithm, byte[] keyBlob)
    {
        if (!IsWellFormed(pin)) return false;
        var space = pin!.IndexOf(' ');
        var normal = Algorithm(pin[..space]) + pin[space..];
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(normal), Encoding.ASCII.GetBytes(Format(algorithm, keyBlob)));
    }
}

/// <summary>
/// A folder on an SFTP server (the NAS), password sign-in, the host key pinned (<see cref="SftpPin"/>): a key that does not fit ends the connect before anything is sent. The root must be there and writable; each set is a folder below it (0700).
/// Faults are fixed codes only: <c>sftp_unreachable</c>, <c>sftp_auth</c>, <c>host_key_mismatch</c>, <c>io</c>, <c>name</c>; no text of the server, no host, no password is ever in a message.
/// </summary>
public sealed class SftpMachineTarget(string name, string host, int port, string user, string hostKey, string root, string password) : IMachineTarget
{
    private SftpClient? _client;

    public string Name => name;

    /// <summary>Every fault of the library or the network is a fixed code; the text of an exception (the server's, a host, a path) never leaves.</summary>
    internal static BackupTargetException Fault(Exception e) => e switch
    {
        BackupTargetException b => b,
        SshAuthenticationException => new("sftp_auth", "The sign-in to the backup server was refused."),
        SshConnectionException or SshOperationTimeoutException or SocketException or TimeoutException => new("sftp_unreachable", "The backup server could not be reached."),
        _ => new("io", "The backup server could not be read or written."),
    };

    /// <summary>Runs work: a cancel goes on as it is, everything else that fails becomes a <see cref="BackupTargetException"/> with a fixed code.</summary>
    internal static async Task<T> GuardAsync<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { throw Fault(e); }
    }

    private SftpClient Client => _client is { IsConnected: true } c ? c : throw new BackupTargetException("io", "The backup server could not be read or written.");

    private string Combine(string a, string b) => a.EndsWith('/') ? a + b : a + "/" + b;

    public async Task OpenAsync(CancellationToken ct)
    {
        if (!root.StartsWith('/') || root.Contains('\0')) throw new BackupTargetException("name", "The backup folder is not an absolute path.");
        if (!SftpPin.IsWellFormed(hostKey)) throw new BackupTargetException("host_key_mismatch", "The key of the backup server is not the pinned one.");
        var info = new Renci.SshNet.ConnectionInfo(host, port, user, new PasswordAuthenticationMethod(user, password)) { Timeout = TimeSpan.FromSeconds(15) };
        var client = new SftpClient(info) { OperationTimeout = TimeSpan.FromSeconds(60), KeepAliveInterval = TimeSpan.FromSeconds(30) };
        var mismatch = false;
        // the key is judged in the key exchange, before the password goes out: a wrong key refuses here and nothing is sent
        client.HostKeyReceived += (_, e) => { e.CanTrust = SftpPin.Matches(hostKey, e.HostKeyName, e.HostKey); mismatch |= !e.CanTrust; };
        var probe = Combine(root, ".probe-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await client.ConnectAsync(ct);
            _client = client;
            if (!await client.ExistsAsync(root, ct) || !client.GetAttributes(root).IsDirectory) throw new BackupTargetException("io", "The backup folder is missing.");
            await using (client.Create(probe)) { }
        }
        catch (Exception e)
        {
            try { if (client.IsConnected && client.Exists(probe)) client.DeleteFile(probe); } catch (Exception) { }   // also after a cancel
            client.Dispose();
            _client = null;
            if (e is OperationCanceledException) throw;
            throw mismatch ? new BackupTargetException("host_key_mismatch", "The key of the backup server is not the pinned one.") : Fault(e);
        }
        try { if (await client.ExistsAsync(probe, CancellationToken.None)) client.DeleteFile(probe); } catch (Exception) { }
    }

    private static Task<T> RunAsync<T>(Func<Task<T>> work) => GuardAsync(work);

    public Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct) => RunAsync<IReadOnlyList<string>>(async () =>
    {
        var names = new List<string>();
        await foreach (var f in Client.ListDirectoryAsync(root, ct))
            if (f.IsDirectory && BackupRules.ParseSet(f.Name) is not null) names.Add(f.Name);
        return [.. names.Order(StringComparer.Ordinal)];
    });

    private string SetPath(string set) => BackupRules.ParseSet(set) is not null ? Combine(root, set) : throw new BackupTargetException("name", "That is not the name of a set.");

    public Task<IBackupTarget> SetAsync(string set, bool create, CancellationToken ct) => RunAsync<IBackupTarget>(async () =>
    {
        var path = SetPath(set);
        var there = await Client.ExistsAsync(path, ct);
        if (create && !there) { await Client.CreateDirectoryAsync(path, ct); there = true; }
        if (there)
        {
            // private every time a set is opened (also one an earlier run made); for a read only, a folder that cannot be changed is not a fault
            try { Client.ChangePermissions(path, 700); }   // 0700 (SSH.NET reads the digits as octal)
            catch (Exception) when (!create) { }
        }
        return new SftpSetTarget(Client, path);
    });

    public Task DeleteSetAsync(string set, CancellationToken ct) => RunAsync(async () =>
    {
        var path = SetPath(set);
        if (!await Client.ExistsAsync(path, ct)) return 0;
        var files = new List<string>();
        await foreach (var f in Client.ListDirectoryAsync(path, ct))
            if (!f.IsDirectory && f.Name is not ("." or "..")) files.Add(f.FullName);
        foreach (var f in files) await Client.DeleteFileAsync(f, ct);
        await Client.DeleteDirectoryAsync(path, ct);
        return 0;
    });

    public Task<IBackupTarget?> KeyFolderAsync(bool create, CancellationToken ct) => RunAsync<IBackupTarget?>(async () =>
    {
        var path = Combine(root, "key");
        if (!await Client.ExistsAsync(path, ct))
        {
            if (!create) return null;
            await Client.CreateDirectoryAsync(path, ct);
        }
        try { Client.ChangePermissions(path, 700); }
        catch (Exception) when (!create) { }
        return new SftpSetTarget(Client, path);
    });

    public Task RemoveKeyFolderAsync(CancellationToken ct) => RunAsync(async () =>
    {
        var path = Combine(root, "key");
        if (!await Client.ExistsAsync(path, ct)) return 0;
        await foreach (var f in Client.ListDirectoryAsync(path, ct))
            if (f.Name is not ("." or "..")) return 0;          // something else lies there: it stays
        await Client.DeleteDirectoryAsync(path, ct);
        return 0;
    });

    public async Task<long?> FreeBytesAsync(CancellationToken ct)
    {
        try
        {
            var s = await Client.GetStatusAsync(root, ct);
            var size = s.BlockSize != 0 ? s.BlockSize : s.FileSystemBlockSize;
            return size == 0 || s.AvailableBlocks > long.MaxValue / size ? null : (long)(s.AvailableBlocks * size);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }   // a server without statvfs says nothing
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The files of one set on the server; the same behaviour as the base's <see cref="FolderTarget"/>: <c>name.part</c> then rename, a listing without <c>.part</c> and <c>.old</c> files. An old file is never removed before the new one is in place:
/// it is replaced in one step (posix rename) or moved aside to <c>name.old</c> and moved back when the rename fails, so a fault leaves the old or the new version, never none.
/// </summary>
public sealed class SftpSetTarget(SftpClient client, string dir) : IBackupTarget
{
    private const string Part = ".part", Old = ".old";

    /// <summary>The tests turn it off to run the fallback (a server without posix rename).</summary>
    public static bool PosixRename = true;

    public string Description => "sftp";

    private static bool Internal(string name) => name.EndsWith(Part, StringComparison.Ordinal) || name.EndsWith(Old, StringComparison.Ordinal);

    private string PathOf(string name) => FolderTarget.IsSafeName(name) && !Internal(name) ? dir + "/" + name : throw new BackupTargetException("name", "The name is not one of this backup's.");

    private static Task<T> RunAsync<T>(Func<Task<T>> work) => SftpMachineTarget.GuardAsync(work);

    public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<IReadOnlyList<BackupTargetFile>> ListAsync(CancellationToken ct) => RunAsync<IReadOnlyList<BackupTargetFile>>(async () =>
    {
        var list = new List<BackupTargetFile>();
        await foreach (var f in client.ListDirectoryAsync(dir, ct))
            if (!f.IsDirectory && FolderTarget.IsSafeName(f.Name) && !Internal(f.Name))
                list.Add(new BackupTargetFile(f.Name, f.Length, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)));
        return list;
    });

    public Task<byte[]?> ReadAsync(string name, CancellationToken ct) => RunAsync(async () =>
    {
        var path = PathOf(name);
        if (!await client.ExistsAsync(path, ct)) return null;
        await using var s = client.OpenRead(path);
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return (byte[]?)ms.ToArray();
    });

    public Task<Stream?> OpenReadAsync(string name, CancellationToken ct) => RunAsync(async () =>
    {
        var path = PathOf(name);
        return await client.ExistsAsync(path, ct) ? (Stream?)new GuardedStream(client.OpenRead(path)) : null;
    });

    public Task PutAsync(string name, Stream content, CancellationToken ct) => RunAsync(async () =>
    {
        var final = PathOf(name);
        var part = final + Part;
        var old = final + Old;
        var keepPart = false;       // the new version lives only in the .part: it stays when the old one could not be put back
        try
        {
            if (await client.ExistsAsync(part, ct)) await client.DeleteFileAsync(part, ct);   // a stale one
            await using (var file = client.Create(part))
            {
                client.ChangePermissions(part, 600);   // 0600 before the first byte is written
                await content.CopyToAsync(file, ct);
                await file.FlushAsync(ct);
            }
            if (!await client.ExistsAsync(final, ct)) client.RenameFile(part, final);
            else if (!TryPosix(part, final))
            {
                if (await client.ExistsAsync(old, ct)) await client.DeleteFileAsync(old, ct);     // a stale one
                client.RenameFile(final, old);
                try { client.RenameFile(part, final); }
                catch
                {
                    try { client.RenameFile(old, final); } catch (Exception) { keepPart = true; }
                    throw;
                }
                try { client.DeleteFile(old); } catch (Exception) { }   // the new version is in place; a stale .old is swept by the next put and with the set
            }
        }
        catch when (Cleanup(part, () => keepPart)) { throw; }
        return 0;
    });

    private bool TryPosix(string part, string final)
    {
        if (!PosixRename) return false;
        try { client.RenameFile(part, final, true); return true; }
        catch (Exception e) when (e is not OperationCanceledException && client.IsConnected) { return false; }   // no posix rename here (both files are still as they were)
    }

    // best effort and without a cancellation: a half file is never left when the put fails (except the only copy of the new version); always false, so the exception goes on
    private bool Cleanup(string part, Func<bool> keep)
    {
        try { if (!keep() && client.IsConnected && client.Exists(part)) client.DeleteFile(part); } catch (Exception) { }
        return false;
    }

    public Task DeleteAsync(string name, CancellationToken ct) => RunAsync(async () =>
    {
        var path = PathOf(name);
        if (await client.ExistsAsync(path, ct)) await client.DeleteFileAsync(path, ct);
        return 0;
    });

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;   // the connection belongs to the target
}

/// <summary>A read stream whose faults are fixed codes (a server text never leaves it).</summary>
internal sealed class GuardedStream(Stream inner) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        try { return inner.Read(buffer, offset, count); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { throw SftpMachineTarget.Fault(e); }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        try { return await inner.ReadAsync(buffer, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { throw SftpMachineTarget.Fault(e); }
    }

    protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
}
