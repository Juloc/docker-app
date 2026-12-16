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

    public static string Format(string algorithm, byte[] keyBlob) => algorithm + " SHA256:" + Convert.ToBase64String(SHA256.HashData(keyBlob)).TrimEnd('=');

    public static bool Matches(string? pin, string algorithm, byte[] keyBlob) =>
        IsWellFormed(pin) && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(pin!), Encoding.ASCII.GetBytes(Format(algorithm, keyBlob)));
}

/// <summary>
/// A folder on an SFTP server (the NAS), password sign-in, the host key pinned (<see cref="SftpPin"/>): a key that does not fit ends the connect before anything is sent. The root must be there and writable; each set is a folder below it (0700).
/// Faults are fixed codes only: <c>sftp_unreachable</c>, <c>sftp_auth</c>, <c>host_key_mismatch</c>, <c>io</c>, <c>name</c>; no text of the server, no host, no password is ever in a message.
/// </summary>
public sealed class SftpMachineTarget(string name, string host, int port, string user, string hostKey, string root, string password) : IMachineTarget
{
    private SftpClient? _client;

    public string Name => name;

    internal static BackupTargetException Fault(Exception e) => e switch
    {
        BackupTargetException b => b,
        SshAuthenticationException => new("sftp_auth", "The sign-in to the backup server was refused."),
        SshConnectionException or SshOperationTimeoutException or SocketException or TimeoutException => new("sftp_unreachable", "The backup server could not be reached."),
        _ => new("io", "The backup server could not be read or written."),
    };

    private static bool IsFault(Exception e) => e is SshException or SocketException or IOException or UnauthorizedAccessException or TimeoutException or ObjectDisposedException;

    private SftpClient Client => _client is { IsConnected: true } c ? c : throw new BackupTargetException("io", "The backup server could not be read or written.");

    private string Combine(string a, string b) => a.EndsWith('/') ? a + b : a + "/" + b;

    public async Task OpenAsync(CancellationToken ct)
    {
        if (!SftpPin.IsWellFormed(hostKey)) throw new BackupTargetException("host_key_mismatch", "The key of the backup server is not the pinned one.");
        var info = new Renci.SshNet.ConnectionInfo(host, port, user, new PasswordAuthenticationMethod(user, password)) { Timeout = TimeSpan.FromSeconds(15) };
        var client = new SftpClient(info) { OperationTimeout = TimeSpan.FromSeconds(60), KeepAliveInterval = TimeSpan.FromSeconds(30) };
        var mismatch = false;
        // the key is judged in the key exchange, before the password goes out: a wrong key refuses here and nothing is sent
        client.HostKeyReceived += (_, e) => { e.CanTrust = SftpPin.Matches(hostKey, e.HostKeyName, e.HostKey); mismatch |= !e.CanTrust; };
        try
        {
            await client.ConnectAsync(ct);
            _client = client;
            var probe = Combine(root, ".probe-" + Guid.NewGuid().ToString("N") + ".tmp");
            if (!await client.ExistsAsync(root, ct)) throw new BackupTargetException("io", "The backup folder is missing.");
            try { await using (client.Create(probe)) { } }
            finally { try { if (await client.ExistsAsync(probe, CancellationToken.None)) client.DeleteFile(probe); } catch (Exception e) when (IsFault(e)) { } }
        }
        catch (Exception e) when (IsFault(e) || e is BackupTargetException)
        {
            client.Dispose();
            _client = null;
            throw mismatch ? new BackupTargetException("host_key_mismatch", "The key of the backup server is not the pinned one.") : Fault(e);
        }
    }

    private async Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
    }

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
        if (create && !await Client.ExistsAsync(path, ct))
        {
            await Client.CreateDirectoryAsync(path, ct);
            Client.ChangePermissions(path, 700);   // 0700 (SSH.NET reads the digits as octal)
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

    public async Task<long?> FreeBytesAsync(CancellationToken ct)
    {
        try
        {
            var s = await Client.GetStatusAsync(root, ct);
            var size = s.BlockSize != 0 ? s.BlockSize : s.FileSystemBlockSize;
            return size == 0 || s.AvailableBlocks > long.MaxValue / size ? null : (long)(s.AvailableBlocks * size);
        }
        catch (Exception e) when (IsFault(e)) { return null; }   // a server without statvfs says nothing
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }
}

/// <summary>The files of one set on the server; the same behaviour as the base's <see cref="FolderTarget"/>: <c>name.part</c> then rename, an old file removed first, a listing without <c>.part</c> files.</summary>
internal sealed class SftpSetTarget(SftpClient client, string dir) : IBackupTarget
{
    private const string Part = ".part";

    public string Description => "sftp";

    private string PathOf(string name) => FolderTarget.IsSafeName(name) && !name.EndsWith(Part, StringComparison.Ordinal) ? dir + "/" + name : throw new BackupTargetException("name", "The name is not one of this backup's.");

    private static bool IsFault(Exception e) => e is SshException or SocketException or IOException or UnauthorizedAccessException or TimeoutException or ObjectDisposedException;

    private async Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (Exception e) when (IsFault(e)) { throw SftpMachineTarget.Fault(e); }
    }

    public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<IReadOnlyList<BackupTargetFile>> ListAsync(CancellationToken ct) => RunAsync<IReadOnlyList<BackupTargetFile>>(async () =>
    {
        var list = new List<BackupTargetFile>();
        await foreach (var f in client.ListDirectoryAsync(dir, ct))
            if (!f.IsDirectory && FolderTarget.IsSafeName(f.Name) && !f.Name.EndsWith(Part, StringComparison.Ordinal))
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
        try
        {
            if (await client.ExistsAsync(part, ct)) await client.DeleteFileAsync(part, ct);   // a stale one
            await client.UploadFileAsync(content, part, ct);
            client.ChangePermissions(part, 600);   // 0600
            if (await client.ExistsAsync(final, ct)) await client.DeleteFileAsync(final, ct);
            await client.RenameFileAsync(part, final, ct);
        }
        catch when (Cleanup(part)) { throw; }
        return 0;
    });

    // best effort and without a cancellation: a half file is never left when the put fails; always false, so the exception goes on
    private bool Cleanup(string part)
    {
        try { if (client.IsConnected && client.Exists(part)) client.DeleteFile(part); } catch (Exception e) when (IsFault(e)) { }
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

    private static bool IsFault(Exception e) => e is SshException or SocketException or IOException or TimeoutException or ObjectDisposedException;

    public override int Read(byte[] buffer, int offset, int count)
    {
        try { return inner.Read(buffer, offset, count); }
        catch (Exception e) when (IsFault(e)) { throw SftpMachineTarget.Fault(e); }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        try { return await inner.ReadAsync(buffer, ct); }
        catch (Exception e) when (IsFault(e)) { throw SftpMachineTarget.Fault(e); }
    }

    protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
}
