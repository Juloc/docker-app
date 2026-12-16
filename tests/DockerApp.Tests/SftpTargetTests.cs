using System.Security.Cryptography;
using System.Text;
using Base.Web.Backup;
using DockerApp.Backup;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The SFTP target of the machine backup (decision 188, addendum): the pin of the host key, the migration's checks and the sealed password need no server (the checks need the test database, BASE_TEST_DB);
/// the round trip runs against a throw-away SFTP server and is skipped without one: DOCKER_TEST_SFTP=host:port (127.0.0.1 only) and DOCKER_TEST_SFTP_PIN=the server's own pin as ssh-keygen -lf shows it DOCKER_TEST_SFTP_USER, DOCKER_TEST_SFTP_PASSWORD and DOCKER_TEST_SFTP_ROOT name the probe's throw-away account and its backup folder.
/// </summary>
public class SftpTargetTests
{
    private const string Alg = "ssh-ed25519";
    private static readonly byte[] Blob = "abc"u8.ToArray();
    private const string BlobPin = "ssh-ed25519 SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0";   // SHA-256 of "abc", Base64 without padding

    [Fact]
    public void The_pin_is_the_algorithm_and_the_sha256_of_the_key_blob_without_padding() => Assert.Equal(BlobPin, SftpPin.Format(Alg, Blob));

    [Fact]
    public void A_matching_key_fits_the_pin() => Assert.True(SftpPin.Matches(BlobPin, Alg, Blob));

    [Fact]
    public void A_key_with_another_algorithm_does_not_fit()
    {
        Assert.False(SftpPin.Matches(BlobPin, "ssh-rsa", Blob));
        Assert.False(SftpPin.Matches(BlobPin, "ecdsa-sha2-nistp256", Blob));
    }

    [Fact]
    public void A_key_with_another_hash_does_not_fit()
    {
        Assert.False(SftpPin.Matches(BlobPin, Alg, "abd"u8.ToArray()));
        Assert.False(SftpPin.Matches(BlobPin, Alg, []));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ssh-ed25519")]
    [InlineData("SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0")]
    [InlineData("ssh-ed25519 ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0")]
    [InlineData("ssh-ed25519 SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0=")]      // padded
    [InlineData("ssh-ed25519 SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa")]        // short
    [InlineData("ssh-ed25519 SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0 ")]      // trailing space
    [InlineData("ssh-ed25519  SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0")]
    public void A_malformed_pin_never_fits(string? pin)
    {
        Assert.False(SftpPin.IsWellFormed(pin));
        Assert.False(SftpPin.Matches(pin, Alg, Blob));
    }

    [Fact]
    public void An_sftp_row_without_its_parts_or_its_password_does_not_open()
    {
        var bad = Assert.Throws<BackupTargetException>(() => MachineTargets.Open(new TargetRow(Guid.NewGuid(), "sftp", "nas", "/b", true), "x"));
        Assert.Equal("io", bad.Code);
        var row = new TargetRow(Guid.NewGuid(), "sftp", "nas", "/b", true, "192.0.2.10", 22, "u", BlobPin);
        Assert.Equal("sftp_auth", Assert.Throws<BackupTargetException>(() => MachineTargets.Open(row, null)).Code);
        Assert.IsType<SftpMachineTarget>(MachineTargets.Open(row, "x"));
    }

    [Fact]
    public async Task A_pin_that_is_not_well_formed_fails_before_any_connection()
    {
        await using var target = new SftpMachineTarget("nas", "192.0.2.10", 22, "u", "garbage", "/b", "x");
        Assert.Equal("host_key_mismatch", (await Assert.ThrowsAsync<BackupTargetException>(() => target.OpenAsync(default))).Code);
    }

    // ---- the migration and the sealed password (test database)

    private const string Insert = "insert into backup_targets (id, kind, name, path{0}) values ('{1}', '{2}', 'n', '/b'{3})";
    private static string Row(string kind, string cols = "", string vals = "") => string.Format(Insert, cols, Guid.NewGuid(), kind, vals);

    [Fact]
    public async Task The_table_takes_a_complete_sftp_row_and_refuses_an_incomplete_or_a_wrong_one()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        await kit.ScalarAsync(Row("sftp", ", host, port, user_name, host_key", $", 'example.com', 22, 'u', '{BlobPin}'"));
        await kit.ScalarAsync(Row("folder"));
        // an sftp row lacks one of the four
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", port, user_name, host_key", $", 22, 'u', '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, user_name, host_key", $", 'example.com', 'u', '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, host_key", $", 'example.com', 22, '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, user_name", ", 'example.com', 22, 'u'")));
        // the limits
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, user_name, host_key", $", 'example.com', 0, 'u', '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, user_name, host_key", $", 'example.com', 65536, 'u', '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, user_name, host_key", $", '{new string('h', 254)}', 22, 'u', '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, user_name, host_key", $", 'example.com', 22, '{new string('u', 65)}', '{BlobPin}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("sftp", ", host, port, user_name, host_key", $", 'example.com', 22, 'u', '{new string('k', 121)}'")));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync(Row("nfs")));
    }

    [Fact]
    public async Task The_password_is_sealed_under_the_name_of_its_target_and_is_in_no_table_in_clear()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var id = Guid.NewGuid();
        var row = new TargetRow(id, "sftp", "nas", "/b", true, "example.com", 22, "u", BlobPin);
        var keys = kit.App.Services.GetRequiredService<BackupKeys>();
        Assert.Null(await keys.TargetPasswordAsync(row, default));
        await keys.SetTargetPasswordAsync(id, "made-up-password-0001", default);
        Assert.Equal("made-up-password-0001", await keys.TargetPasswordAsync(row, default));
        Assert.Null(await keys.TargetPasswordAsync(row with { Kind = "folder" }, default));
        var sealedBytes = (byte[])(await kit.ScalarAsync($"select sealed from connection_keys where name = 'backup-target:{id}'"))!;
        Assert.DoesNotContain("made-up-password", Encoding.Latin1.GetString(sealedBytes));
        // only exactly that form of name is allowed
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync("insert into connection_keys (name, id, sealed) values ('backup-target:x', gen_random_uuid(), '\\x00')"));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync($"insert into connection_keys (name, id, sealed) values ('backup-target:{id.ToString().ToUpperInvariant()}', gen_random_uuid(), '\\x00')"));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync($"insert into connection_keys (name, id, sealed) values ('backup-target:{id}x', gen_random_uuid(), '\\x00')"));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync("insert into connection_keys (name, id, sealed) values ('other', gen_random_uuid(), '\\x00')"));
    }

    // ---- a live round trip (throw-away SFTP server)

    private static (string Host, int Port, string Pin) Server()
    {
        var at = Environment.GetEnvironmentVariable("DOCKER_TEST_SFTP");
        var pin = Environment.GetEnvironmentVariable("DOCKER_TEST_SFTP_PIN");
        Assert.SkipWhen(string.IsNullOrEmpty(at) || string.IsNullOrEmpty(pin) || Pw == "" || User == "" || Root == "", "DOCKER_TEST_SFTP and DOCKER_TEST_SFTP_PIN are not set (a throw-away SFTP server)");
        var parts = at!.Split(':');
        Assert.StartsWith("127.0.0.1", parts[0]);   // a probe on this machine only
        return (parts[0], int.Parse(parts[1]), pin!);
    }

    private static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";
    private static string Root => Env("DOCKER_TEST_SFTP_ROOT");
    private static string User => Env("DOCKER_TEST_SFTP_USER");
    private static string Pw => Env("DOCKER_TEST_SFTP_PASSWORD");
    private static SftpMachineTarget Target(string pin, string? password = null, string? root = null) { var s = Server(); return new("probe", s.Host, s.Port, User, pin, root ?? Root, password ?? Pw); }

    private static Renci.SshNet.SftpClient Look(string pin)
    {
        var look = new Renci.SshNet.SftpClient(Server().Host, Server().Port, User, Pw);
        look.HostKeyReceived += (_, e) => e.CanTrust = SftpPin.Matches(pin, e.HostKeyName, e.HostKey);
        look.Connect();
        return look;
    }

    /// <summary>The log of the probe's sshd (LogLevel VERBOSE), as a plain string.</summary>
    private static string ProbeLog()
    {
        var name = Env("DOCKER_TEST_SFTP_CONTAINER");
        Assert.SkipWhen(name == "", "DOCKER_TEST_SFTP_CONTAINER is not set (the probe's name, to read its log)");
        var psi = new System.Diagnostics.ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("logs"); psi.ArgumentList.Add(name);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var text = p.StandardOutput.ReadToEnd() + err.Result;
        p.WaitForExit();
        return text;
    }

    [Fact]
    public async Task A_second_put_keeps_the_content_and_leaves_no_old_or_part_file_with_posix_rename_and_without()
    {
        var pin = Server().Pin;
        await using var target = Target(pin);
        await target.OpenAsync(default);
        var set = "set-20261216-030002-manual";
        try
        {
            var files = await target.SetAsync(set, true, default);
            foreach (var posix in new[] { true, false })
            {
                SftpSetTarget.PosixRename = posix;
                await files.PutAsync("r.enc", new MemoryStream("first"u8.ToArray()), default);
                await files.PutAsync("r.enc", new MemoryStream("second"u8.ToArray()), default);
                Assert.Equal("second"u8.ToArray(), await files.ReadAsync("r.enc", default));
                using var look = Look(pin);
                Assert.Equal(["r.enc"], look.ListDirectory(Root + "/" + set).Where(f => !f.IsDirectory).Select(f => f.Name));
                await files.DeleteAsync("r.enc", default);
            }
            // a stale .old or .part of an earlier fault is never listed, never taken for a file, and goes with the set
            using (var look = Look(pin)) { look.WriteAllText(Root + "/" + set + "/z.enc.old", "x"); look.WriteAllText(Root + "/" + set + "/z.enc.part", "x"); }
            Assert.Empty(await files.ListAsync(default));
            SftpSetTarget.PosixRename = false;
            await files.PutAsync("z.enc", new MemoryStream("a"u8.ToArray()), default);
            await files.PutAsync("z.enc", new MemoryStream("b"u8.ToArray()), default);
            Assert.Equal("b"u8.ToArray(), await files.ReadAsync("z.enc", default));
        }
        finally { SftpSetTarget.PosixRename = true; await target.DeleteSetAsync(set, default); }
        using var after = Look(pin);
        Assert.False(after.Exists(Root + "/" + set));
    }

    [Fact]
    public async Task A_set_folder_made_open_is_private_again_when_it_is_opened()
    {
        var pin = Server().Pin;
        await using var target = Target(pin);
        await target.OpenAsync(default);
        var set = "set-20261216-030003-manual";
        using var look = Look(pin);
        look.CreateDirectory(Root + "/" + set);
        look.ChangePermissions(Root + "/" + set, 755);
        try
        {
            await target.SetAsync(set, false, default);
            var dir = look.Get(Root + "/" + set);
            Assert.True(!dir.GroupCanRead && !dir.OthersCanRead && !dir.OthersCanExecute && dir.OwnerCanWrite);
        }
        finally { await target.DeleteSetAsync(set, default); }
    }

    [Fact]
    public async Task A_root_that_is_empty_relative_or_a_file_is_refused()
    {
        var pin = Server().Pin;
        foreach (var bad in new[] { "", "relative/path" })
        {
            await using var t = Target(pin, root: bad == "" ? "" : bad);
            Assert.Equal("name", (await Assert.ThrowsAsync<BackupTargetException>(() => t.OpenAsync(default))).Code);
        }
        await using var file = Target(pin, root: "/etc/hostname");
        Assert.Equal("io", (await Assert.ThrowsAsync<BackupTargetException>(() => file.OpenAsync(default))).Code);
    }

    [Fact]
    public async Task A_cancelled_open_is_a_cancel_and_leaves_no_probe_file()
    {
        var pin = Server().Pin;
        await using var target = Target(pin);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => target.OpenAsync(cts.Token));
        using var look = Look(pin);
        Assert.DoesNotContain(look.ListDirectory(Root), f => f.Name.StartsWith(".probe-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_rsa_host_key_is_pinned_by_the_sha256_of_its_blob_under_the_name_ssh_rsa()
    {
        var at = Environment.GetEnvironmentVariable("DOCKER_TEST_SFTP_RSA");
        var pin = Environment.GetEnvironmentVariable("DOCKER_TEST_SFTP_RSA_PIN");
        Assert.SkipWhen(string.IsNullOrEmpty(at) || string.IsNullOrEmpty(pin) || Pw == "" || User == "" || Root == "", "DOCKER_TEST_SFTP_RSA and DOCKER_TEST_SFTP_RSA_PIN are not set (an RSA-only throw-away SFTP server)");
        var parts = at!.Split(':');
        Assert.StartsWith("127.0.0.1", parts[0]);
        // what SSH.NET reports for the key, looked at once (the name the server signed with, and that the blob is the key as sent)
        string? name = null; string? sha = null; string? own = null;
        using (var c = new Renci.SshNet.SftpClient(parts[0], int.Parse(parts[1]), User, Pw))
        {
            c.HostKeyReceived += (_, e) => { name = e.HostKeyName; sha = "SHA256:" + e.FingerPrintSHA256; own = SftpPin.Format(e.HostKeyName, e.HostKey); e.CanTrust = true; };
            c.Connect();
        }
        Assert.NotNull(name);
        Assert.Equal(pin, own);                              // the pin made from the blob equals ssh-keygen's
        Assert.EndsWith(sha!, pin);                          // and SSH.NET's own SHA-256 says the same
        await using var target = new SftpMachineTarget("rsa", parts[0], int.Parse(parts[1]), User, pin!, Root, Pw);
        await target.OpenAsync(default);
        await using var wrong = new SftpMachineTarget("rsa", parts[0], int.Parse(parts[1]), User, pin![..^3] + "AAA", Root, Pw);
        Assert.Equal("host_key_mismatch", (await Assert.ThrowsAsync<BackupTargetException>(() => wrong.OpenAsync(default))).Code);
    }

    [Fact]
    public async Task A_set_is_put_listed_read_and_deleted_on_the_server()
    {
        var pin = Server().Pin;
        await using var target = Target(pin);
        await target.OpenAsync(default);
        var set = "set-20261216-030000-manual";
        await target.DeleteSetAsync(set, default);
        Assert.DoesNotContain(set, await target.ListSetsAsync(default));
        var files = await target.SetAsync(set, true, default);
        var content = RandomNumberGenerator.GetBytes(300_000);
        await files.PutAsync("a.enc", new MemoryStream(content), default);
        await files.PutAsync("b.enc", new MemoryStream("one"u8.ToArray()), default);
        await files.PutAsync("b.enc", new MemoryStream("two"u8.ToArray()), default);       // an old file is replaced
        Assert.Equal(["a.enc", "b.enc"], (await files.ListAsync(default)).Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal(300_000, (await files.ListAsync(default)).Single(f => f.Name == "a.enc").Bytes);
        Assert.Equal(content, await files.ReadAsync("a.enc", default));
        Assert.Equal("two"u8.ToArray(), await files.ReadAsync("b.enc", default));
        await using (var s = await files.OpenReadAsync("b.enc", default)) { using var ms = new MemoryStream(); await s!.CopyToAsync(ms); Assert.Equal("two"u8.ToArray(), ms.ToArray()); }
        Assert.Null(await files.ReadAsync("nothing.enc", default));
        Assert.Null(await files.OpenReadAsync("nothing.enc", default));
        Assert.Contains(set, await target.ListSetsAsync(default));
        // the set's folder is private (0700) and a file is 0600: looked at with a client of the test's own
        using (var look = new Renci.SshNet.SftpClient(Server().Host, Server().Port, User, Pw))
        {
            look.HostKeyReceived += (_, e) => e.CanTrust = SftpPin.Matches(pin, e.HostKeyName, e.HostKey);
            look.Connect();
            var dir = look.Get(Root + "/" + set);
            Assert.True(dir.OwnerCanRead && dir.OwnerCanWrite && dir.OwnerCanExecute && !dir.GroupCanRead && !dir.GroupCanWrite && !dir.GroupCanExecute && !dir.OthersCanRead && !dir.OthersCanWrite && !dir.OthersCanExecute);
            var file = look.Get(Root + "/" + set + "/a.enc");
            Assert.True(file.OwnerCanRead && file.OwnerCanWrite && !file.OwnerCanExecute && !file.GroupCanRead && !file.GroupCanWrite && !file.OthersCanRead && !file.OthersCanWrite);
        }
        Assert.Equal("name", (await Assert.ThrowsAsync<BackupTargetException>(() => files.ReadAsync("../x", default))).Code);
        Assert.Equal("name", (await Assert.ThrowsAsync<BackupTargetException>(() => files.PutAsync("x.part", new MemoryStream(), default))).Code);
        Assert.Equal("name", (await Assert.ThrowsAsync<BackupTargetException>(() => target.SetAsync("not-a-set", true, default))).Code);
        await files.DeleteAsync("b.enc", default);
        Assert.Equal(["a.enc"], (await files.ListAsync(default)).Select(f => f.Name));
        var free = await target.FreeBytesAsync(default);
        Assert.True(free is > 0);
        await target.DeleteSetAsync(set, default);
        Assert.DoesNotContain(set, await target.ListSetsAsync(default));
    }

    [Fact]
    public async Task A_half_written_file_is_not_listed_and_a_failed_put_leaves_none()
    {
        await using var target = Target(Server().Pin);
        await target.OpenAsync(default);
        var set = "set-20261216-030001-manual";
        var files = await target.SetAsync(set, true, default);
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => files.PutAsync("c.enc", new ThrowingStream(), default));
            Assert.Empty(await files.ListAsync(default));
        }
        finally { await target.DeleteSetAsync(set, default); }
    }

    private sealed class ThrowingStream : Stream
    {
        private int _n;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { if (_n++ > 0) throw new IOException("boom"); buffer[offset] = 1; return 1; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_wrong_pin_is_refused_before_the_sign_in()
    {
        var pin = Server().Pin;
        var wrong = pin[..^2] + (pin[^2] == 'A' ? "B" : "A") + pin[^1];
        await using var control = Target(pin, "wrong-password");
        var before = ProbeLog();
        await Assert.ThrowsAsync<BackupTargetException>(() => control.OpenAsync(default));     // control: a refused sign-in leaves a trace in the log
        await Task.Delay(1000);
        var afterControl = ProbeLog();
        Assert.Contains("Failed password for " + User, afterControl[before.Length..]);
        await using var target = Target(wrong);
        // the right password with the wrong pin still ends as the key refusal, never as a sign-in (nothing was sent), and the text names nothing
        var e = await Assert.ThrowsAsync<BackupTargetException>(() => target.OpenAsync(default));
        Assert.Equal("host_key_mismatch", e.Code);
        Assert.DoesNotContain(Pw, e.Message);
        Assert.DoesNotContain("127.0.0.1", e.Message);
        // a wrong pin with a wrong password is also the key refusal: the key is judged first
        await using var both = Target(wrong, "wrong-password");
        Assert.Equal("host_key_mismatch", (await Assert.ThrowsAsync<BackupTargetException>(() => both.OpenAsync(default))).Code);
        // proof that no sign-in was tried: the server's log of the two wrong-pin opens has no password line and no accepted or failed sign-in of the user
        await Task.Delay(1000);
        var added = ProbeLog()[afterControl.Length..];
        Assert.Contains("Connection", added);                // the connections did happen
        Assert.DoesNotContain("password", added, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Accepted", added);
        Assert.DoesNotContain("Failed", added);
        Assert.DoesNotContain("Authenticat", added, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_wrong_password_is_sftp_auth_and_a_closed_port_is_unreachable_and_a_missing_root_is_io()
    {
        var s = Server();
        await using (var target = Target(s.Pin, "wrong-password"))
        {
            var e = await Assert.ThrowsAsync<BackupTargetException>(() => target.OpenAsync(default));
            Assert.Equal("sftp_auth", e.Code);
            Assert.DoesNotContain("wrong-password", e.Message);
        }
        await using (var closed = new SftpMachineTarget("probe", "127.0.0.1", 1, User, s.Pin, Root, Pw))
        {
            var e = await Assert.ThrowsAsync<BackupTargetException>(() => closed.OpenAsync(default));
            Assert.Equal("sftp_unreachable", e.Code);
            Assert.DoesNotContain("127.0.0.1", e.Message);
        }
        await using var missing = Target(s.Pin, root: Root + "-missing");
        Assert.Equal("io", (await Assert.ThrowsAsync<BackupTargetException>(() => missing.OpenAsync(default))).Code);
    }
}
