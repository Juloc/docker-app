using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Data;
using Base.Web.Backup;
using Base.Web.Net;
using Npgsql;

namespace DockerApp.Backup;

/// <summary>The NAS app as this app is connected to it (the base's app connection of kind <c>app</c>): where to call and the key (opened here, sent only as Bearer to that address, never printed).</summary>
public sealed record NasLink(string Base, string Key, string[] Scopes)
{
    private bool PrintMembers(StringBuilder builder) { builder.Append("Base = ").Append(Base).Append(", Key = ***"); return true; }
}

/// <summary>Where the connection to the NAS app is looked up (the base keeps it; a test passes its own).</summary>
public interface INasLinks
{
    /// <summary>The connection with its key opened; null when this app is not connected to a NAS app (or its key cannot be opened).</summary>
    Task<NasLink?> FindAsync(CancellationToken ct);

    /// <summary>Whether a connection that holds the right <c>nas.backup</c> exists (no key is opened).</summary>
    Task<bool> ExistsAsync(CancellationToken ct);
}

/// <summary>
/// The NAS app's connection as the base keeps it (<c>app_connections</c>, the key sealed there, CONTRACT-03): the one of kind <c>app</c> that holds the right <c>nas.backup</c>. This app keeps no address and no key of its own for the NAS.
/// </summary>
public sealed class NasLinks(NpgsqlDataSource db, AppConnections connections) : INasLinks
{
    private async Task<ConnectionRow?> RowAsync(CancellationToken ct) =>
        (await db.QueryAsync(AppConnectionStore.ListSql, AppConnectionStore.Read, ct)).FirstOrDefault(r => r.Kind == ConnectionKind.App && r.Scopes.Contains(NasTargets.BackupScope, StringComparer.Ordinal));

    public async Task<bool> ExistsAsync(CancellationToken ct) => await RowAsync(ct) is not null;

    public async Task<NasLink?> FindAsync(CancellationToken ct) =>
        await RowAsync(ct) is { } row && await connections.GetAsync(row.Origin, ct) is { } c ? new NasLink(c.Base, c.Key, c.Scopes) : null;
}

/// <summary>What the door answered to a lease: its id and whether the NAS is up (<c>awake</c>) or being woken (<c>waking</c>).</summary>
public sealed record NasLease(string Id, string State);

/// <summary>What a lease is for: the reason the NAS app writes into its history, and how many minutes it is asked for (it renews itself while the work goes on). Only the setup of the target is short.</summary>
public sealed record NasUse(string Reason, int Minutes)
{
    public static readonly NasUse Night = new("Nachtsicherung", NasDoor.LeaseMinutes), Backup = new("Sicherung jetzt", NasDoor.LeaseMinutes), Restore = new("Wiederherstellung", NasDoor.LeaseMinutes),
        Test = new("Test-Wiederherstellung", NasDoor.LeaseMinutes), Setup = new("Sicherungsziel einrichten", NasDoor.SetupMinutes);
}

/// <summary>The SFTP target the door made or read: the password only in the answer of a POST (it never reaches a log, an error or the page).</summary>
public sealed record NasBackupTarget(string Host, int Port, string User, string Folder, string HostKey, string? Password)
{
    /// <summary>The remote root folder as a path of the SFTP server.</summary>
    public string Path => "/" + Folder;

    private bool PrintMembers(StringBuilder builder) { builder.Append("Host = ").Append(Host).Append(", Port = ").Append(Port).Append(", Password = ***"); return true; }
}

/// <summary>
/// The client of the NAS app's door for the docker app's machine backup (decision 188, addendum 3; the contract is the NAS app's docs, "For other apps"): leases (wake, renew, release), the status and the backup target. Every call carries the connection's key as Bearer.
/// The guards are the family's one copy (<see cref="Outbound"/>, as the connect client and the hub client use it): ten seconds for a call, five to connect, no redirect, no proxy, no cookie, an answer of at most 16 KiB.
/// Every refusal and every fault is a <see cref="BackupTargetException"/> with a fixed code, <c>nas_&lt;code&gt;</c>: a code of the NAS app only when it is on the list below, else one by the HTTP status; never the NAS app's text, never a key or a password.
/// </summary>
public sealed partial class NasDoor : IDisposable
{
    public const int MaxBody = 16 * 1024, LeaseMinutes = 120;
    public const int SetupMinutes = 15;
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10), PollEvery = TimeSpan.FromSeconds(10), WakeLimit = TimeSpan.FromMinutes(10);

    /// <summary>The codes of the NAS app that are passed on as <c>nas_&lt;code&gt;</c> (the dot of <c>nas.agent_offline</c> becomes an underscore of the word after it); any other code is a code by status.</summary>
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "quiet_hours", "not_confirmed", "wake_not_allowed", "outside_care", "paused", "too_soon", "daily_cap", "lease_not_found", "backup_not_found", "backup_name_taken",
        "no_waker", "agent_offline", "agent_timeout", "hub_unreachable", "asleep", "not_configured", "backup_no_volume", "host_key_failed", "unreachable", "denied", "api_unsupported", "unknown_answer",
        "host_not_found", "unknown_person", "no_agent", "agent_bad_answer", "waker_refused", "waker_busy", "waker_failed", "no_agent_right", "hub_denied", "hub_busy", "auth_failed", "two_step",
    };

    private readonly INasLinks _links;
    private readonly TimeProvider _time;
    private readonly ILogger<NasDoor> _log;
    private readonly HttpClient _http;

    public NasDoor(INasLinks links, TimeProvider time, ILogger<NasDoor> log, HttpMessageHandler? handler = null)
    {
        _links = links; _time = time; _log = log;
        if (handler is null)
        {
            var real = Outbound.CreateHandler(new OutboundRules(AllowPrivate: true, AllowLiterals: true, AllowLocalNames: true, SkipRefused: true));
            real.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
            handler = real;
        }
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _http.Dispose();

    internal TimeProvider Time => _time;
    internal ILogger Log => _log;

    public static BackupTargetException Fail(string code) => new(code, "The NAS app did not take the request (" + code + ").");

    /// <summary>The fixed code of a refusal: the NAS app's own code when it is a known one, else one by the status.</summary>
    public static string CodeOf(int status, JsonElement? body)
    {
        string? said = null;
        if (body is { ValueKind: JsonValueKind.Object } root)
        {
            if (root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String) said = c.GetString();
            else if (root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("code", out var c2) && c2.ValueKind == JsonValueKind.String) said = c2.GetString();
        }
        if (said is { Length: <= 40 })
        {
            var word = said.StartsWith("nas.", StringComparison.Ordinal) || said.StartsWith("nas_", StringComparison.Ordinal) ? said[4..] : said;
            if (Known.Contains(word)) return "nas_" + word;
        }
        return status switch
        {
            401 => "nas_unauthorized",
            403 => "nas_forbidden",
            404 => "nas_not_found",
            409 => "nas_conflict",
            429 => "nas_too_many",
            >= 500 => "nas_error",
            _ => "nas_refused",
        };
    }

    /// <summary>One call: the status (200 to 299 only; anything else is thrown as a code) and the answer's JSON (null for no content).</summary>
    private async Task<(int Status, JsonElement? Json)> SendAsync(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        var link = await _links.FindAsync(ct) ?? throw Fail("nas_not_connected");
        if (HubUrlOk(link.Base) is not { } origin) throw Fail("nas_not_connected");
        using var request = new HttpRequestMessage(method, origin + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", link.Key);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CallLimit);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)response.StatusCode;
            var bytes = await ReadBoundedAsync(await response.Content.ReadAsStreamAsync(limit.Token), limit.Token);
            JsonElement? json = null;
            if (bytes is { Length: > 0 })
            {
                try { using var doc = JsonDocument.Parse(bytes); json = doc.RootElement.Clone(); }
                catch (JsonException) { if (status is >= 200 and < 300) throw Fail("nas_bad_answer"); }
            }
            else if (bytes is null && status is >= 200 and < 300) throw Fail("nas_bad_answer");
            if (status is < 200 or >= 300) throw Fail(CodeOf(status, json));
            return (status, json);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Fail("nas_app_unreachable"); }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException) { _log.LogWarning("The NAS app cannot be reached: {Reason}", e.GetType().Name); throw Fail("nas_app_unreachable"); }
    }

    /// <summary>The address as an origin (http or https, a host, nothing else), or null.</summary>
    private static string? HubUrlOk(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 && u.AbsolutePath == "/" && u.Host.Length > 0
            ? u.GetLeftPart(UriPartial.Authority) : null;

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        await using var _ = stream;
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > MaxBody) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    private static string? Str(JsonElement? e, string name) => e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\z")] private static partial Regex Word();
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}\z")] private static partial Regex UserName();

    /// <summary>The host of the target: a DNS name (letters, digits, dash, dot) or an IP literal, never this machine, a link-local (169.254.169.254 too), a multicast or an unspecified address.</summary>
    public static bool HostOk(string? host)
    {
        if (host is not { Length: >= 1 and <= 253 } || host.Contains('[') || host.Contains(']')) return false;
        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            if (host.Contains('%')) return false;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            return !(System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast
                || ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && (ip.GetAddressBytes() is [169, 254, ..] or [>= 224, ..] or [0, ..]));
        }
        if (host.All(c => char.IsAsciiDigit(c) || c == '.')) return false;                 // numbers that are no address (127.1 is parsed above; 1.2.3.4.5 is nothing)
        if (!System.Text.RegularExpressions.Regex.IsMatch(host, @"^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?\z") || host.Contains("..")) return false;
        return !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase));
    }

    // ---- leases

    /// <summary>
    /// Asks for a lease (<c>POST /api/nas/v1/leases</c>) with the reason and the minutes of <paramref name="use"/> (the nightly backup when not said). With the name of a person who pressed a button or approved a call (their hub id, or <c>local:</c> and their id here)
    /// it is <c>confirmed</c> with that person, which the NAS app also grants by day; without one the NAS app holds the app <c>docker</c> to its own hours. The name is sent to the NAS app only; it is never logged and never in an error.
    /// </summary>
    public async Task<NasLease> StartLeaseAsync(CancellationToken ct, string? confirmedBy = null, NasUse? use = null)
    {
        use ??= NasUse.Night;
        var body = confirmedBy is null
            ? JsonSerializer.Serialize(new { reason = use.Reason, minutes = use.Minutes })
            : JsonSerializer.Serialize(new { reason = use.Reason, minutes = use.Minutes, confirmed = true, person = confirmedBy });
        var (_, json) = await SendAsync(HttpMethod.Post, "/api/nas/v1/leases", body, ct);
        var id = Str(json, "leaseId");
        if (id is null || !Word().IsMatch(id))
        {
            // the NAS may have made a lease we cannot name: it is not renewed, so it ends by itself
            _log.LogWarning("The NAS app answered a lease request without a lease id that can be read; the lease ends by itself.");
            throw Fail("nas_bad_answer");
        }
        return new NasLease(id, Str(json, "state") == "awake" ? "awake" : "waking");       // a state that is not known is a wake under way: the status is polled
    }

    /// <summary>The NAS's state as the NAS app stored it (<c>awake</c>, <c>waking</c>, <c>asleep</c>, <c>sleeping_soon</c>, <c>unknown</c>); a word it does not know is <c>unknown</c>.</summary>
    public async Task<string> StatusAsync(CancellationToken ct)
    {
        var (_, json) = await SendAsync(HttpMethod.Get, "/api/nas/v1/status", null, ct);
        return Str(json, "state") is "awake" or "waking" or "asleep" or "sleeping_soon" ? Str(json, "state")! : "unknown";
    }

    public async Task RenewAsync(string leaseId, CancellationToken ct) =>
        await SendAsync(HttpMethod.Post, "/api/nas/v1/leases/" + leaseId + "/renew", JsonSerializer.Serialize(new { minutes = LeaseMinutes }), ct);

    public async Task ReleaseAsync(string leaseId, CancellationToken ct) =>
        await SendAsync(HttpMethod.Delete, "/api/nas/v1/leases/" + leaseId, null, ct);

    /// <summary>
    /// A lease the NAS is awake under: asks for it, and when the NAS is only being woken, asks the status every ten seconds until it is awake, at most ten minutes (<c>nas_wake_timeout</c>). When anything goes wrong on the way (also a cancel) the lease is
    /// deleted before the fault goes on. The session renews the lease every five minutes until it is disposed.
    /// </summary>
    public async Task<NasSession> WakeAsync(CancellationToken ct, string? confirmedBy = null, NasUse? use = null)
    {
        var lease = await StartLeaseAsync(ct, confirmedBy, use);
        var session = new NasSession(this, lease.Id);
        try
        {
            if (lease.State != "awake") await WaitAwakeAsync(ct);
            session.StartRenewing();
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private async Task WaitAwakeAsync(CancellationToken ct)
    {
        var started = _time.GetTimestamp();
        while (true)
        {
            if (await StatusAsync(ct) == "awake") return;
            if (_time.GetElapsedTime(started) >= WakeLimit) throw Fail("nas_wake_timeout");
            await Task.Delay(PollEvery, _time, ct);
        }
    }

    // ---- the backup target

    /// <summary>Makes the SFTP target, or sets a new password for it (<c>POST /api/nas/v1/backup-target</c>, no body). The answer holds the password, once.</summary>
    public Task<NasBackupTarget> MakeTargetAsync(CancellationToken ct) => TargetAsync(HttpMethod.Post, true, ct);

    /// <summary>Reads the SFTP target without its password (<c>GET</c>); <c>nas_backup_not_found</c> while none has been made.</summary>
    public Task<NasBackupTarget> ReadTargetAsync(CancellationToken ct) => TargetAsync(HttpMethod.Get, false, ct);

    private async Task<NasBackupTarget> TargetAsync(HttpMethod method, bool withPassword, CancellationToken ct)
    {
        var (_, json) = await SendAsync(method, "/api/nas/v1/backup-target", null, ct);
        var bad = Fail("nas_bad_answer");
        if (json is not { ValueKind: JsonValueKind.Object } o) throw bad;
        var host = Str(o, "host");
        var user = Str(o, "user");
        var folder = Str(o, "folder")?.Trim('/');
        var key = Str(o, "hostKey");
        var password = Str(o, "password");
        if (!o.TryGetProperty("port", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var port) || port is < 1 or > 65535) throw bad;
        if (!HostOk(host)) throw bad;
        if (user is null || !UserName().IsMatch(user)) throw bad;
        if (folder is not { Length: >= 1 and <= 200 } || folder.Any(c => c < ' ' || c == '\u007f' || c == '\\') || folder.Split('/').Any(s => s is "" or "." or "..")) throw bad;
        if (!SftpPin.IsWellFormed(key)) throw bad;
        if (withPassword && (password is not { Length: >= 8 and <= 200 } || password.Any(c => c <= ' ' || c >= '\u007f'))) throw bad;
        return new NasBackupTarget(host!, port, user, folder, key!, withPassword ? password : null);
    }
}

/// <summary>
/// A lease the NAS is held awake under. It renews itself every five minutes until it is disposed; <c>404 lease_not_found</c> (or a key that is refused) means it has ended: <see cref="Lost"/> is then cancelled and <see cref="LostCode"/> says why, so a write that is under way stops and its target fails.
/// Another fault of a renewal is tried again at the next tick (the lease lives 120 minutes). <see cref="DisposeAsync"/> deletes the lease, once, whatever happened (also after a cancel, so it does not use a token); a failed delete is logged by its code and never thrown.
/// </summary>
public sealed class NasSession : IAsyncDisposable
{
    public static readonly TimeSpan RenewEvery = TimeSpan.FromMinutes(5), ReleaseRetry = TimeSpan.FromSeconds(5);

    private readonly NasDoor _door;
    private readonly CancellationTokenSource _stop = new(), _lost = new();
    private Task _loop = Task.CompletedTask;
    private int _disposed;

    internal NasSession(NasDoor door, string leaseId) { _door = door; LeaseId = leaseId; }

    public string LeaseId { get; }

    /// <summary>Cancelled when the lease has ended under the job.</summary>
    public CancellationToken Lost => _lost.Token;

    public string? LostCode { get; private set; }

    internal void StartRenewing() => _loop = Task.Run(RenewLoopAsync);

    private async Task RenewLoopAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(RenewEvery, _door.Time, _stop.Token);
                try { await _door.RenewAsync(LeaseId, _stop.Token); }
                catch (BackupTargetException e) when (e.Code is "nas_lease_not_found" or "nas_unauthorized" or "nas_not_connected")
                {
                    Lose(e.Code);
                    return;
                }
                catch (BackupTargetException e) { _door.Log.LogWarning("The NAS lease could not be renewed: {Code}", e.Code); }      // tried again at the next tick
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            // the loop never ends in silence: whatever broke it, the write stops with a code
            _door.Log.LogWarning("The renewal of the NAS lease broke: {Kind}", e.GetType().Name);
            Lose("nas_renew_failed");
        }
    }

    private void Lose(string code)
    {
        LostCode = code;
        try { _lost.Cancel(); } catch (ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _stop.Cancel();
        try { await _loop; }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { _door.Log.LogWarning("The holding of the NAS lease ended with a fault: {Kind}", e.GetType().Name); }
        for (var attempt = 1; ; attempt++)
        {
            try { await _door.ReleaseAsync(LeaseId, CancellationToken.None); break; }
            catch (BackupTargetException e) when (e.Code == "nas_lease_not_found") { break; }           // it had ended already
            catch (BackupTargetException e) when (attempt == 1 && e.Code is "nas_app_unreachable" or "nas_error")
            {
                _door.Log.LogWarning("The NAS lease could not be released ({Code}); one more try in five seconds", e.Code);
                try { await Task.Delay(ReleaseRetry, _door.Time); } catch (OperationCanceledException) { }
            }
            catch (BackupTargetException e) { _door.Log.LogWarning("The NAS lease could not be released: {Code}", e.Code); break; }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { _door.Log.LogWarning("The NAS lease could not be released: {Kind}", e.GetType().Name); break; }      // a release never throws
        }
        _stop.Dispose();
        _lost.Dispose();
    }
}
