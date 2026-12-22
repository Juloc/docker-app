using System.Net;
using System.Text;
using Base.Service;
using Base.Web.Backup;
using DockerApp.Backup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The NAS as a backup target (decision 188, addendum 3): the door client against an in-memory NAS app (every code of the contract, no text of the NAS and no key in an error, the lease always deleted, the renew cadence on a clock of its own),
/// the opening of a nas row (the host key is never pinned again by itself, one rotation at most) and the adding of the row (needs the test database).
/// </summary>
public class NasDoorTests
{
    private const string Key = "nas-key-throwaway-0001";
    private const string Pin = "ssh-ed25519 SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0";
    private const string OtherPin = "ssh-ed25519 SHA256:abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ";
    private const string Said = "NAS-TEXT-THAT-MUST-NOT-LEAK";

    /// <summary>A clock that moves only when a test says so; its timers fire in order of time.</summary>
    internal sealed class ManualTime : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<Timer> _timers = [];
        private long _ticks;
        public int Waiting { get { lock (_gate) return _timers.Count(t => t.Due is not null); } }
        public override long GetTimestamp() { lock (_gate) return _ticks; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override DateTimeOffset GetUtcNow() { lock (_gate) return new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero).AddTicks(_ticks); }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var t = new Timer(this, callback, state);
            lock (_gate) { _timers.Add(t); }
            t.Change(dueTime, period);
            return t;
        }

        /// <summary>Moves the clock by <paramref name="by"/> in steps of one second, so every timer that falls due fires at its moment.</summary>
        public async Task AdvanceAsync(TimeSpan by)
        {
            for (var left = (long)by.TotalSeconds; left > 0; left--)
            {
                List<Timer> due;
                lock (_gate) { _ticks += TimeSpan.TicksPerSecond; due = [.. _timers.Where(t => t.Due is { } d && d <= _ticks)]; }
                foreach (var t in due) t.Fire(_ticks);
                for (var i = 0; i < 20; i++) await Task.Yield();
                await Task.Delay(1);
            }
        }

        private sealed class Timer(ManualTime owner, TimerCallback callback, object? state) : ITimer
        {
            public long? Due; private long _period;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._gate)
                {
                    Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._ticks + dueTime.Ticks;
                    _period = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
                }
                return true;
            }
            public void Fire(long now) { Due = _period > 0 ? now + _period : null; callback(state); }
            public void Dispose() { lock (owner._gate) { Due = null; owner._timers.Remove(this); } }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class Links(string[]? scopes = null) : INasLinks
    {
        public string[] Scopes { get; set; } = scopes ?? NasTargets.Scopes;
        public Task<NasLink?> FindAsync(CancellationToken ct) => Task.FromResult<NasLink?>(new NasLink("https://nas.example.com", Key, Scopes));
        public Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(true);
    }

    /// <summary>The NAS app in memory: records every call and answers by the script of the test.</summary>
    internal sealed class NasApp : HttpMessageHandler
    {
        public readonly List<string> Calls = [];
        public readonly List<string> Auth = [];
        public readonly List<string> Bodies = [];
        public Func<string, HttpResponseMessage?>? Script;
        public string Status = "awake";
        public string LeaseState = "awake";
        public string HostKey = Pin;
        public int PasswordNo;

        public int Count(string call) { lock (Calls) return Calls.Count(c => c == call); }

        public static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        public static HttpResponseMessage Refuse(HttpStatusCode code, string said) => Json(code, "{\"code\":\"" + said + "\",\"message\":\"" + Said + "\",\"retryAfter\":1800}");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var call = request.Method + " " + request.RequestUri!.AbsolutePath;
            lock (Calls) { Calls.Add(call); Auth.Add(request.Headers.Authorization?.ToString() ?? ""); Bodies.Add(request.Content is null ? "" : request.Content.ReadAsStringAsync(ct).Result); }
            if (Script?.Invoke(call) is { } scripted) return Task.FromResult(scripted);
            return Task.FromResult(call switch
            {
                "POST /api/nas/v1/leases" => Json(LeaseState == "awake" ? HttpStatusCode.OK : HttpStatusCode.Accepted, "{\"leaseId\":\"lease-1\",\"state\":\"" + LeaseState + "\",\"readyInSeconds\":0,\"until\":\"2026-12-16T05:00:00Z\"}"),
                "GET /api/nas/v1/status" => Json(HttpStatusCode.OK, "{\"state\":\"" + Status + "\"}"),
                "POST /api/nas/v1/leases/lease-1/renew" => Json(HttpStatusCode.OK, "{\"leaseId\":\"lease-1\",\"until\":\"x\"}"),
                "DELETE /api/nas/v1/leases/lease-1" => new HttpResponseMessage(HttpStatusCode.NoContent),
                "POST /api/nas/v1/backup-target" => Json(HttpStatusCode.OK, Target("made-up-password-" + ++PasswordNo + "-0000")),
                "GET /api/nas/v1/backup-target" => Json(HttpStatusCode.OK, Target(null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            });
        }

        private string Target(string? password) =>
            "{\"host\":\"192.0.2.20\",\"port\":22,\"user\":\"app-backup\",\"folder\":\"app-backup\"," + (password is null ? "" : "\"password\":\"" + password + "\",") + "\"hostKey\":\"" + HostKey + "\"}";
    }

    private static NasDoor Door(NasApp app, TimeProvider? time = null, INasLinks? links = null) => new(links ?? new Links(), time ?? new ManualTime(), NullLogger<NasDoor>.Instance, app);

    private static async Task<BackupTargetException> FailureAsync(Func<Task> work) => await Assert.ThrowsAsync<BackupTargetException>(work);

    // ---- the codes

    [Theory]
    [InlineData("{\"code\":\"nas.host_not_found\"}", "nas_host_not_found")]
    [InlineData("{\"error\":{\"code\":\"nas.host_not_found\"}}", "nas_host_not_found")]
    [InlineData("{\"code\":\"waker_failed\"}", "nas_waker_failed")]
    [InlineData("{\"error\":{\"code\":\"nas.waker_failed\",\"message\":\"x\"}}", "nas_waker_failed")]
    [InlineData("{\"code\":\"nas.two_step\"}", "nas_two_step")]
    public void The_code_is_read_at_the_top_and_inside_error_and_a_503_with_a_known_code_is_not_nas_error(string json, string code)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(code, NasDoor.CodeOf(503, doc.RootElement.Clone()));
    }

    [Theory]
    [InlineData(403, "quiet_hours", "nas_quiet_hours")]
    [InlineData(403, "not_confirmed", "nas_not_confirmed")]
    [InlineData(403, "wake_not_allowed", "nas_wake_not_allowed")]
    [InlineData(403, "outside_care", "nas_outside_care")]
    [InlineData(409, "paused", "nas_paused")]
    [InlineData(429, "too_soon", "nas_too_soon")]
    [InlineData(429, "daily_cap", "nas_daily_cap")]
    [InlineData(503, "nas.no_waker", "nas_no_waker")]
    [InlineData(503, "nas.agent_offline", "nas_agent_offline")]
    [InlineData(503, "nas.agent_timeout", "nas_agent_timeout")]
    [InlineData(503, "nas.hub_unreachable", "nas_hub_unreachable")]
    [InlineData(503, "nas.host_not_found", "nas_host_not_found")]
    [InlineData(503, "nas.waker_failed", "nas_waker_failed")]
    [InlineData(503, "nas.unknown_person", "nas_unknown_person")]
    [InlineData(503, "nas.asleep", "nas_asleep")]
    [InlineData(503, "nas.unreachable", "nas_unreachable")]
    [InlineData(409, "nas.backup_name_taken", "nas_backup_name_taken")]
    [InlineData(404, "lease_not_found", "nas_lease_not_found")]
    [InlineData(404, "backup_not_found", "nas_backup_not_found")]
    [InlineData(401, "invalid_key", "nas_unauthorized")]
    [InlineData(403, "something_new", "nas_forbidden")]
    [InlineData(404, "something_new", "nas_not_found")]
    [InlineData(409, "something_new", "nas_conflict")]
    [InlineData(429, "something_new", "nas_too_many")]
    [InlineData(500, "something_new", "nas_error")]
    [InlineData(503, "../../etc/passwd", "nas_error")]
    [InlineData(418, "x", "nas_refused")]
    public async Task Every_refusal_of_the_contract_is_a_fixed_code_and_never_the_text_or_the_key(int status, string said, string code)
    {
        var app = new NasApp { Script = _ => NasApp.Refuse((HttpStatusCode)status, said) };
        using var door = Door(app);
        var e = await FailureAsync(() => door.StartLeaseAsync(default));
        Assert.Equal(code, e.Code);
        Assert.DoesNotContain(Said, e.Message + e.ToString());
        Assert.DoesNotContain(Key, e.Message + e.ToString());
        Assert.DoesNotContain("1800", e.Message);
        Assert.Equal("Bearer " + Key, app.Auth[0]);
    }

    [Fact]
    public async Task A_refusal_that_is_not_json_an_answer_that_is_too_big_and_a_net_fault_are_fixed_codes()
    {
        using (var door = Door(new NasApp { Script = _ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>" + Said) } }))
            Assert.Equal("nas_error", (await FailureAsync(() => door.StatusAsync(default))).Code);
        using (var door = Door(new NasApp { Script = _ => NasApp.Json(HttpStatusCode.OK, "{\"state\":\"" + new string('a', NasDoor.MaxBody) + "\"}") }))
            Assert.Equal("nas_bad_answer", (await FailureAsync(() => door.StatusAsync(default))).Code);
        using (var door = Door(new NasApp { Script = _ => NasApp.Json(HttpStatusCode.OK, "not json " + Said) }))
            Assert.Equal("nas_bad_answer", (await FailureAsync(() => door.StatusAsync(default))).Code);
        using (var door = Door(new NasApp { Script = _ => throw new HttpRequestException(Said + Key) }))
        {
            var e = await FailureAsync(() => door.StatusAsync(default));
            Assert.Equal("nas_app_unreachable", e.Code);
            Assert.DoesNotContain(Said, e.Message);
            Assert.DoesNotContain(Key, e.Message);
        }
        using (var door = Door(new NasApp(), links: new NoLink()))
            Assert.Equal("nas_not_connected", (await FailureAsync(() => door.StatusAsync(default))).Code);
    }

    private sealed class NoLink : INasLinks
    {
        public Task<NasLink?> FindAsync(CancellationToken ct) => Task.FromResult<NasLink?>(null);
        public Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(false);
    }

    [Theory]
    [InlineData("{\"leaseId\":\"../x\",\"state\":\"awake\"}")]
    [InlineData("{\"state\":\"awake\"}")]
    public async Task A_lease_answer_that_is_not_valid_is_bad_answer(string body)
    {
        using var door = Door(new NasApp { Script = c => c.StartsWith("POST") ? NasApp.Json(HttpStatusCode.OK, body) : null });
        Assert.Equal("nas_bad_answer", (await FailureAsync(() => door.StartLeaseAsync(default))).Code);
    }

    [Theory]
    [InlineData("{\"host\":\"192.0.2.20\",\"port\":0,\"user\":\"u\",\"folder\":\"f\",\"password\":\"abcdefgh12\",\"hostKey\":\"" + Pin + "\"}")]
    [InlineData("{\"host\":\"192.0.2.20\",\"port\":22,\"user\":\"u\",\"folder\":\"../f\",\"password\":\"abcdefgh12\",\"hostKey\":\"" + Pin + "\"}")]
    [InlineData("{\"host\":\"192.0.2.20\",\"port\":22,\"user\":\"u\",\"folder\":\"f\",\"password\":\"abcdefgh12\",\"hostKey\":\"nonsense\"}")]
    [InlineData("{\"host\":\"192.0.2.20\",\"port\":22,\"user\":\"u\",\"folder\":\"f\",\"hostKey\":\"" + Pin + "\"}")]
    [InlineData("{\"host\":\"192.0.2.20\",\"port\":22,\"user\":\"u v\",\"folder\":\"f\",\"password\":\"abcdefgh12\",\"hostKey\":\"" + Pin + "\"}")]
    public async Task A_target_answer_that_is_not_valid_is_bad_answer_and_the_password_is_not_in_the_error(string body)
    {
        using var door = Door(new NasApp { Script = c => c.StartsWith("POST") ? NasApp.Json(HttpStatusCode.OK, body) : null });
        var e = await FailureAsync(() => door.MakeTargetAsync(default));
        Assert.Equal("nas_bad_answer", e.Code);
        Assert.DoesNotContain("abcdefgh12", e.ToString());
    }

    [Fact]
    public async Task The_target_is_read_with_its_folder_as_a_path_and_the_password_is_not_printed()
    {
        var app = new NasApp();
        using var door = Door(app);
        var made = await door.MakeTargetAsync(default);
        Assert.Equal("/app-backup", made.Path);
        Assert.Equal("app-backup", made.User);
        Assert.DoesNotContain(made.Password!, made.ToString());
        Assert.Null((await door.ReadTargetAsync(default)).Password);
    }

    // ---- the lease

    [Fact]
    public async Task A_lease_of_an_awake_NAS_is_deleted_once_at_the_end_and_the_body_is_the_agreed_one()
    {
        var app = new NasApp();
        using var door = Door(app);
        var session = await door.WakeAsync(default);
        Assert.Equal(1, app.Count("POST /api/nas/v1/leases"));
        Assert.Equal(0, app.Count("GET /api/nas/v1/status"));
        Assert.Equal("{\"reason\":\"Nachtsicherung\",\"minutes\":120}", app.Bodies[0]);
        await session.DisposeAsync();
        await session.DisposeAsync();
        Assert.Equal(1, app.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task A_waking_NAS_is_asked_every_ten_seconds_until_it_is_awake()
    {
        var time = new ManualTime();
        var app = new NasApp { LeaseState = "waking", Status = "waking" };
        using var door = Door(app, time);
        var wake = door.WakeAsync(default);
        await WaitAsync(() => app.Count("GET /api/nas/v1/status") == 1);
        await time.AdvanceAsync(TimeSpan.FromSeconds(9));
        Assert.Equal(1, app.Count("GET /api/nas/v1/status"));
        await time.AdvanceAsync(TimeSpan.FromSeconds(1));
        await WaitAsync(() => app.Count("GET /api/nas/v1/status") == 2);
        app.Status = "awake";
        await time.AdvanceAsync(TimeSpan.FromSeconds(10));
        await using var session = await wake;
        Assert.Equal(3, app.Count("GET /api/nas/v1/status"));
        Assert.Equal(0, app.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task A_NAS_that_does_not_wake_in_ten_minutes_fails_with_a_code_and_the_lease_is_deleted()
    {
        var time = new ManualTime();
        var app = new NasApp { LeaseState = "waking", Status = "waking" };
        using var door = Door(app, time);
        var wake = door.WakeAsync(default);
        await WaitAsync(() => app.Count("GET /api/nas/v1/status") == 1);
        await time.AdvanceAsync(TimeSpan.FromMinutes(10));
        Assert.Equal("nas_wake_timeout", (await FailureAsync(() => wake)).Code);
        Assert.Equal(1, app.Count("DELETE /api/nas/v1/leases/lease-1"));
        Assert.InRange(app.Count("GET /api/nas/v1/status"), 60, 62);
    }

    [Fact]
    public async Task A_cancel_while_waiting_deletes_the_lease()
    {
        var time = new ManualTime();
        var app = new NasApp { LeaseState = "waking", Status = "waking" };
        using var door = Door(app, time);
        using var cts = new CancellationTokenSource();
        var wake = door.WakeAsync(cts.Token);
        await WaitAsync(() => app.Count("GET /api/nas/v1/status") == 1);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wake);
        Assert.Equal(1, app.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task The_lease_is_renewed_every_five_minutes_and_a_lease_that_ended_stops_the_job()
    {
        var time = new ManualTime();
        var app = new NasApp();
        using var door = Door(app, time);
        await using var session = await door.WakeAsync(default);
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromSeconds(299));
        Assert.Equal(0, app.Count("POST /api/nas/v1/leases/lease-1/renew"));
        await time.AdvanceAsync(TimeSpan.FromSeconds(1));
        await WaitAsync(() => app.Count("POST /api/nas/v1/leases/lease-1/renew") == 1);
        Assert.Equal("{\"minutes\":120}", app.Bodies.Last());
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromMinutes(5));
        await WaitAsync(() => app.Count("POST /api/nas/v1/leases/lease-1/renew") == 2);
        // a fault of one renewal is tried again at the next tick; the lease has not ended
        app.Script = c => c.Contains("renew") ? NasApp.Refuse(HttpStatusCode.ServiceUnavailable, "nas.agent_offline") : null;
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromMinutes(5));
        await WaitAsync(() => app.Count("POST /api/nas/v1/leases/lease-1/renew") == 3);
        Assert.False(session.Lost.IsCancellationRequested);
        // lease_not_found: it has ended
        app.Script = c => c.Contains("renew") ? NasApp.Refuse(HttpStatusCode.NotFound, "lease_not_found") : null;
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromMinutes(5));
        await WaitAsync(() => session.Lost.IsCancellationRequested);
        Assert.Equal("nas_lease_not_found", session.LostCode);
        await time.AdvanceAsync(TimeSpan.FromMinutes(10));
        Assert.Equal(4, app.Count("POST /api/nas/v1/leases/lease-1/renew"));      // no renewal after it ended
    }

    internal static async Task WaitAsync(Func<bool> until)
    {
        for (var i = 0; i < 400 && !until(); i++) await Task.Delay(5);
        Assert.True(until(), "waited for a state that did not come");
    }

    // ---- the setup lease: confirmed by a person's click (page), never by a tool or the night

    private const string HubId = "hub-person-0123456789";

    private static string LeaseBody(NasApp app) => app.Bodies[app.Calls.IndexOf("POST /api/nas/v1/leases")];

    [Fact]
    public async Task The_nightly_lease_sends_the_night_reason_and_neither_confirmed_nor_person()
    {
        var app = new NasApp();
        using var door = Door(app);
        await using (await door.WakeAsync(default)) { }
        Assert.Equal("{\"reason\":\"Nachtsicherung\",\"minutes\":120}", LeaseBody(app));
    }

    [Fact]
    public async Task A_lease_confirmed_by_a_person_is_the_setup_lease_of_fifteen_minutes_with_the_hub_id()
    {
        var app = new NasApp();
        using var door = Door(app);
        await using (await door.WakeAsync(default, HubId, NasUse.Setup)) { }
        Assert.Equal("{\"reason\":\"Sicherungsziel einrichten\",\"minutes\":15,\"confirmed\":true,\"person\":\"" + HubId + "\"}", LeaseBody(app));
    }

    [Theory]
    [InlineData("backup", "Sicherung jetzt")]
    [InlineData("restore", "Wiederherstellung")]
    [InlineData("test", "Test-Wiederherstellung")]
    public async Task A_persons_backup_restore_and_test_take_the_long_lease_with_their_own_reason(string kind, string reason)
    {
        var app = new NasApp();
        using var door = Door(app);
        var use = kind switch { "backup" => NasUse.Backup, "restore" => NasUse.Restore, _ => NasUse.Test };
        await using (await door.WakeAsync(default, HubId, use)) { }
        Assert.Equal("{\"reason\":\"" + reason + "\",\"minutes\":120,\"confirmed\":true,\"person\":\"" + HubId + "\"}", LeaseBody(app));
    }

    [Theory]
    [InlineData("too_soon", "nas_too_soon")]
    [InlineData("daily_cap", "nas_daily_cap")]
    public async Task A_refused_setup_lease_is_a_fixed_code_that_never_holds_the_hub_id(string said, string code)
    {
        var logs = new ListLog();
        var app = new NasApp { Script = _ => NasApp.Refuse(HttpStatusCode.TooManyRequests, said) };
        using var door = new NasDoor(new Links(), new ManualTime(), logs, app);
        var e = await FailureAsync(() => door.WakeAsync(default, HubId));
        Assert.Equal(code, e.Code);
        Assert.DoesNotContain(HubId, e.Message + e.ToString() + string.Join("\n", logs.Lines));
    }

    private sealed class ListLog : Microsoft.Extensions.Logging.ILogger<NasDoor>
    {
        public readonly List<string> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + exception);
    }

    [Fact]
    public async Task Adding_by_a_persons_click_sends_the_setup_lease_and_by_a_tool_sends_neither_confirmed_nor_person()
    {
        await using var rig = await StartAsync();
        await rig.Nas.AddAsync(true, default, HubId);
        Assert.Contains("\"confirmed\":true,\"person\":\"" + HubId + "\"", LeaseBody(rig.App));
        Assert.Contains("\"minutes\":15", LeaseBody(rig.App));
        await using var rig2 = await StartAsync();
        await rig2.Nas.AddAsync(false, default);                    // the tool: the service passes null
        Assert.DoesNotContain("confirmed", LeaseBody(rig2.App));
        Assert.DoesNotContain("person", LeaseBody(rig2.App));
        Assert.Contains("\"reason\":\"Sicherungsziel einrichten\",\"minutes\":15", LeaseBody(rig2.App));
    }

    [Fact]
    public async Task A_person_in_the_browser_without_a_hub_id_confirms_by_the_local_name()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var hub = kit.App.Services.GetRequiredService<Base.Accounts.HubPeople>();
        var id = Guid.NewGuid();                                                     // no such person in the database: no hub id, so the local name
        var who = new Caller(id, "admin", "x", "en", "auto", null, Guid.NewGuid(), "t", false, Via: Via.Browser);
        Assert.Equal("local:" + id.ToString("N"), await NasConfirm.PersonAsync(who, hub, default));
        Assert.Null(await NasConfirm.PersonAsync(who with { Via = Via.Token }, hub, default));
    }

    [Fact]
    public async Task Only_a_person_in_the_browser_confirms()
    {
        var hub = new Base.Accounts.HubPeople(NpgsqlDataSource.Create("Host=127.0.0.1;Port=1"));      // never asked: a caller that is no browser person is null before the read
        Caller Who(Via via) => new(Guid.NewGuid(), "admin", "x", "en", "auto", null, Guid.NewGuid(), "t", false, Via: via);
        Assert.Null(await NasConfirm.PersonAsync(Who(Via.Token), hub, default));
        Assert.Null(await NasConfirm.PersonAsync(Who(Via.Hub), hub, default));
        Assert.Null(await NasConfirm.PersonAsync(Who(Via.Rule), hub, default));
    }

    // ---- opening a nas row, adding it (test database)

    private static TargetRow Row(Guid id, string pin = Pin) => new(id, "sftp", "NAS", "/app-backup", true, "192.0.2.20", 22, "app-backup", pin, "nas");

    private sealed record Rig(AppKit Kit, NasApp App, NasDoor Door, NasTargets Nas, ManualTime Time) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { Door.Dispose(); await Kit.DisposeAsync(); }
    }

    private static async Task<Rig> StartAsync(NasApp? app = null)
    {
        app ??= new NasApp();
        var time = new ManualTime();
        var kit = await AppKit.StartAsync(background: false);
        var door = Door(app, time);
        var keys = kit.App.Services.GetRequiredService<BackupKeys>();
        var store = kit.App.Services.GetRequiredService<BackupStore>();
        return new Rig(kit, app, door, new NasTargets(door, new Links(), keys, store), time);
    }

    /// <summary>A target that refuses the sign-in unless the password is the one it wants.</summary>
    private sealed class Opens(string wants, List<string?> tried) : IMachineTarget
    {
        public string? Password;
        public string Name => "NAS";
        public Task OpenAsync(CancellationToken ct) { tried.Add(Password); return Password == wants ? Task.CompletedTask : throw new BackupTargetException("sftp_auth", "refused"); }
        public Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<Base.Web.Backup.IBackupTarget> SetAsync(string set, bool create, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteSetAsync(string set, CancellationToken ct) => throw new NotSupportedException();
        public Task<long?> FreeBytesAsync(CancellationToken ct) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Adding_makes_the_row_pins_the_key_seals_the_password_releases_the_lease_and_a_second_call_updates_the_one_row()
    {
        await using var rig = await StartAsync();
        var added = await rig.Nas.AddAsync(false, default);
        Assert.False(added.Updated);
        var row = Assert.Single(await rig.Kit.App.Services.GetRequiredService<BackupStore>().TargetsAsync(false, default));
        Assert.Equal(("sftp", "nas", "/app-backup", "192.0.2.20", 22, "app-backup", Pin), (row.Kind, row.Source, row.Path, row.Host, row.Port, row.UserName, row.HostKey));
        Assert.Equal("made-up-password-1-0000", await rig.Kit.App.Services.GetRequiredService<BackupKeys>().TargetPasswordAsync(row, default));
        Assert.Equal(1, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
        var sealedBytes = (byte[])(await rig.Kit.ScalarAsync("select sealed from connection_keys where name like 'backup-target:%'"))!;
        Assert.DoesNotContain("made-up-password", Encoding.Latin1.GetString(sealedBytes));
        Assert.Equal(0L, Convert.ToInt64(await rig.Kit.ScalarAsync("select count(*) from backup_targets where host_key like '%made-up%' or name like '%made-up%' or path like '%made-up%'")));
        var store = rig.Kit.App.Services.GetRequiredService<BackupStore>();
        var keys = rig.Kit.App.Services.GetRequiredService<BackupKeys>();
        // the tool again with the same key: the row is refreshed, the password is kept, nothing is rotated
        Assert.True((await rig.Nas.AddAsync(false, default)).Updated);
        Assert.True((await rig.Nas.AddAsync(false, default)).Updated);
        Assert.Equal(1, rig.App.Count("POST /api/nas/v1/backup-target"));
        Assert.Equal("made-up-password-1-0000", await keys.TargetPasswordAsync(row, default));
        Assert.Equal(3, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
        // the tool with a changed key: refused, nothing changes, the key seen is kept for the page
        rig.App.HostKey = OtherPin;
        Assert.Equal("host_key_changed", (await FailureAsync(() => rig.Nas.AddAsync(false, default))).Code);
        var same = Assert.Single(await store.TargetsAsync(false, default));
        Assert.Equal(Pin, same.HostKey);
        Assert.Equal(OtherPin, same.SeenHostKey);
        Assert.Equal(1, rig.App.Count("POST /api/nas/v1/backup-target"));
        Assert.Equal("made-up-password-1-0000", await keys.TargetPasswordAsync(same, default));
        // a person accepts it: the same row, the new key pinned, a new password
        Assert.True((await rig.Nas.AddAsync(true, default)).Updated);
        var again = Assert.Single(await store.TargetsAsync(false, default));
        Assert.Equal(row.Id, again.Id);
        Assert.Equal(OtherPin, again.HostKey);
        Assert.Null(again.SeenHostKey);
        Assert.Equal("made-up-password-2-0000", await keys.TargetPasswordAsync(again, default));
    }

    [Fact]
    public async Task A_second_call_while_one_is_going_is_busy_and_a_row_that_cannot_be_written_leaves_no_sealed_secret()
    {
        await using var rig = await StartAsync(new NasApp { LeaseState = "waking", Status = "waking" });
        var first = rig.Nas.AddAsync(false, default);
        await WaitAsync(() => rig.App.Count("GET /api/nas/v1/status") >= 1);
        Assert.Equal("busy", (await FailureAsync(() => rig.Nas.AddAsync(false, default))).Code);
        rig.App.Status = "awake";
        await rig.Time.AdvanceAsync(TimeSpan.FromSeconds(10));
        await first;
        Assert.Equal(1, rig.App.Count("POST /api/nas/v1/backup-target"));
        // a row that cannot be written (the one index allows one nas row; here a different row stands in the way of the insert)
        await using var rig2 = await StartAsync();
        await rig2.Kit.ScalarAsync("create unique index test_block on backup_targets (name)");
        await rig2.Kit.ScalarAsync("insert into backup_targets (id, kind, name, path) values ('" + Guid.NewGuid() + "', 'folder', 'NAS', '/x')");
        await Assert.ThrowsAnyAsync<Exception>(() => rig2.Nas.AddAsync(false, default));
        Assert.Equal(0L, Convert.ToInt64(await rig2.Kit.ScalarAsync("select count(*) from connection_keys where name like 'backup-target:%'")));
        Assert.Equal(1, rig2.App.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task A_lease_answer_is_read_leniently_and_one_without_a_readable_id_is_bad_answer()
    {
        // any 2xx, an unknown state is a wake under way (the status is polled)
        var app = new NasApp { Status = "awake", Script = c => c == "POST /api/nas/v1/leases" ? NasApp.Json(HttpStatusCode.Created, "{\"leaseId\":\"lease-1\",\"state\":\"gone\"}") : null };
        using var door = Door(app);
        await using (await door.WakeAsync(default)) Assert.Equal(1, app.Count("GET /api/nas/v1/status"));
        foreach (var body in new[] { "{\"state\":\"awake\"}", "{\"leaseId\":\"../x\",\"state\":\"awake\"}", "{\"leaseId\":5}" })
        {
            var bad = new NasApp { Script = c => c == "POST /api/nas/v1/leases" ? NasApp.Json(HttpStatusCode.Accepted, body) : null };
            using var d = Door(bad);
            Assert.Equal("nas_bad_answer", (await FailureAsync(() => d.WakeAsync(default))).Code);
            Assert.Equal(0, bad.Count("DELETE /api/nas/v1/leases/lease-1"));        // there is no id to delete: the lease ends by itself
        }
    }

    [Theory]
    [InlineData("nas.example.com", true)]
    [InlineData("nas-1", true)]
    [InlineData("192.0.2.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("2001:db8::20", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.1", false)]
    [InlineData("::1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("localhost", false)]
    [InlineData("x.localhost", false)]
    [InlineData("1.2.3.4.5", false)]
    [InlineData("nas_1.example.com", false)]
    [InlineData("nas..example.com", false)]
    [InlineData("-nas.example.com", false)]
    [InlineData("nas.example.com/x", false)]
    [InlineData("[2001:db8::1]", false)]
    public void The_host_of_the_door_is_a_name_or_an_address_that_is_not_this_machine(string host, bool ok) => Assert.Equal(ok, NasDoor.HostOk(host));

    [Fact]
    public async Task A_host_that_is_not_allowed_is_bad_answer()
    {
        using var door = Door(new NasApp { Script = c => c.StartsWith("POST") ? NasApp.Json(HttpStatusCode.OK, "{\"host\":\"169.254.169.254\",\"port\":22,\"user\":\"u\",\"folder\":\"f\",\"password\":\"abcdefgh12\",\"hostKey\":\"" + Pin + "\"}") : null });
        Assert.Equal("nas_bad_answer", (await FailureAsync(() => door.MakeTargetAsync(default))).Code);
    }

    [Fact]
    public async Task A_release_that_fails_unreachable_or_5xx_is_tried_once_more_after_five_seconds_and_not_more()
    {
        var time = new ManualTime();
        var app = new NasApp();
        using var door = Door(app, time);
        var session = await door.WakeAsync(default);
        var fails = 0;
        app.Script = c => c.StartsWith("DELETE") && fails++ < 5 ? NasApp.Refuse(HttpStatusCode.ServiceUnavailable, "x") : null;
        var dispose = session.DisposeAsync().AsTask();
        await WaitAsync(() => app.Count("DELETE /api/nas/v1/leases/lease-1") == 1);
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromSeconds(5));
        await dispose;
        Assert.Equal(2, app.Count("DELETE /api/nas/v1/leases/lease-1"));
        // a refusal that is not a wait is not tried again
        var other = new NasApp();
        using var d2 = Door(other, time);
        var s2 = await d2.WakeAsync(default);
        other.Script = c => c.StartsWith("DELETE") ? NasApp.Refuse(HttpStatusCode.Forbidden, "x") : null;
        await s2.DisposeAsync();
        Assert.Equal(1, other.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    private sealed class BreaksAfter(int good) : INasLinks
    {
        private int _n;
        public Task<NasLink?> FindAsync(CancellationToken ct) => ++_n > good ? throw new InvalidOperationException(Said + Key) : Task.FromResult<NasLink?>(new NasLink("https://nas.example.com", Key, NasTargets.Scopes));
        public Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(true);
    }

    [Fact]
    public async Task A_renewal_that_breaks_in_any_way_raises_lost_with_a_code_and_never_ends_in_silence()
    {
        var time = new ManualTime();
        var app = new NasApp();
        using var door = Door(app, time, new BreaksAfter(2));         // the lease POST and the first renewal go through; the next look for the connection throws
        await using var session = await door.WakeAsync(default);
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromMinutes(5));
        await WaitAsync(() => app.Count("POST /api/nas/v1/leases/lease-1/renew") == 1);
        await WaitAsync(() => time.Waiting == 1);
        await time.AdvanceAsync(TimeSpan.FromMinutes(5));
        await WaitAsync(() => session.Lost.IsCancellationRequested);
        Assert.Equal("nas_renew_failed", session.LostCode);
    }

    [Fact]
    public async Task Adding_without_the_connection_or_a_right_or_with_a_refusal_writes_nothing_and_leaves_no_lease()
    {
        await using var rig = await StartAsync();
        var store = rig.Kit.App.Services.GetRequiredService<BackupStore>();
        var noScope = new NasTargets(rig.Door, new Links(["nas.backup"]), rig.Kit.App.Services.GetRequiredService<BackupKeys>(), store);
        Assert.Equal("nas_scope_missing", (await FailureAsync(() => noScope.AddAsync(false, default))).Code);
        var none = new NasTargets(rig.Door, new NoLink(), rig.Kit.App.Services.GetRequiredService<BackupKeys>(), store);
        Assert.Equal("nas_not_connected", (await FailureAsync(() => none.AddAsync(false, default))).Code);
        Assert.Equal(0, rig.App.Count("POST /api/nas/v1/leases"));
        // the target cannot be made: the lease is still deleted
        rig.App.Script = c => c == "POST /api/nas/v1/backup-target" ? NasApp.Refuse(HttpStatusCode.Conflict, "nas.backup_name_taken") : null;
        Assert.Equal("nas_backup_name_taken", (await FailureAsync(() => rig.Nas.AddAsync(false, default))).Code);
        Assert.Equal(1, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
        Assert.Empty(await store.TargetsAsync(false, default));
        // quiet hours: no lease was made, so none is deleted
        rig.App.Script = c => c == "POST /api/nas/v1/leases" ? NasApp.Refuse(HttpStatusCode.Forbidden, "quiet_hours") : null;
        Assert.Equal("nas_quiet_hours", (await FailureAsync(() => rig.Nas.AddAsync(false, default))).Code);
        Assert.Equal(1, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task A_sign_in_that_is_refused_gets_one_new_password_and_one_more_try_and_then_the_lease_is_the_run_s_to_release()
    {
        await using var rig = await StartAsync();
        await rig.Nas.AddAsync(false, default);
        var store = rig.Kit.App.Services.GetRequiredService<BackupStore>();
        var keys = rig.Kit.App.Services.GetRequiredService<BackupKeys>();
        var row = (await store.TargetsAsync(true, default)).Single();
        var tried = new List<string?>();
        // the NAS wants the password of the next POST (number 2)
        rig.Nas.Make = (_, password) => new Opens("made-up-password-2-0000", tried) { Password = password };
        var opened = await rig.Nas.OpenAsync(row, default);
        Assert.Equal(["made-up-password-1-0000", "made-up-password-2-0000"], tried);
        Assert.Equal(2, rig.App.Count("POST /api/nas/v1/backup-target"));             // the adding and the one rotation
        Assert.Equal("made-up-password-2-0000", await keys.TargetPasswordAsync(row, default));
        Assert.Equal(1, rig.App.Count("GET /api/nas/v1/backup-target"));
        Assert.Equal(1, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));          // only the adding's; this lease goes with the run
        await opened.Lease.DisposeAsync();
        Assert.Equal(2, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task A_second_refusal_after_the_rotation_fails_the_target_without_a_loop_and_deletes_the_lease()
    {
        await using var rig = await StartAsync();
        await rig.Nas.AddAsync(false, default);
        var row = (await rig.Kit.App.Services.GetRequiredService<BackupStore>().TargetsAsync(true, default)).Single();
        var tried = new List<string?>();
        rig.Nas.Make = (_, password) => new Opens("never", tried) { Password = password };
        var posts = rig.App.Count("POST /api/nas/v1/backup-target");
        var e = await FailureAsync(() => rig.Nas.OpenAsync(row, default));
        Assert.Equal("sftp_auth", e.Code);
        Assert.Equal(2, tried.Count);
        Assert.Equal(posts + 1, rig.App.Count("POST /api/nas/v1/backup-target"));
        Assert.Equal(2, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    [Fact]
    public async Task A_fault_that_is_not_a_refused_sign_in_is_not_rotated_and_the_lease_is_deleted()
    {
        await using var rig = await StartAsync();
        await rig.Nas.AddAsync(false, default);
        var row = (await rig.Kit.App.Services.GetRequiredService<BackupStore>().TargetsAsync(true, default)).Single();
        rig.Nas.Make = (_, _) => new Fails("sftp_unreachable");
        var posts = rig.App.Count("POST /api/nas/v1/backup-target");
        Assert.Equal("sftp_unreachable", (await FailureAsync(() => rig.Nas.OpenAsync(row, default))).Code);
        Assert.Equal(posts, rig.App.Count("POST /api/nas/v1/backup-target"));
        Assert.Equal(2, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    private sealed class Fails(string code) : IMachineTarget
    {
        public string Name => "NAS";
        public Task OpenAsync(CancellationToken ct) => throw new BackupTargetException(code, "x");
        public Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<Base.Web.Backup.IBackupTarget> SetAsync(string set, bool create, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteSetAsync(string set, CancellationToken ct) => throw new NotSupportedException();
        public Task<long?> FreeBytesAsync(CancellationToken ct) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_changed_host_key_fails_as_host_key_changed_and_is_never_pinned_again_by_a_run()
    {
        await using var rig = await StartAsync();
        await rig.Nas.AddAsync(false, default);
        var store = rig.Kit.App.Services.GetRequiredService<BackupStore>();
        var row = (await store.TargetsAsync(true, default)).Single();
        rig.App.HostKey = OtherPin;
        var tried = new List<string?>();
        rig.Nas.Make = (_, p) => new Opens("made-up-password-1-0000", tried) { Password = p };
        var posts = rig.App.Count("POST /api/nas/v1/backup-target");
        Assert.Equal("host_key_changed", (await FailureAsync(() => rig.Nas.OpenAsync(row, default))).Code);
        Assert.Empty(tried);                                                               // no sign-in was tried, so no password went to the new key
        Assert.Equal(posts, rig.App.Count("POST /api/nas/v1/backup-target"));
        Assert.Equal(Pin, (await store.TargetsAsync(true, default)).Single().HostKey);     // still the pinned one
        Assert.Equal(2, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
        // the same when the key changes only at a rotation
        rig.App.HostKey = Pin;
        rig.Nas.Make = (_, p) => { rig.App.HostKey = OtherPin; return new Opens("made-up-password-2-0000", tried) { Password = p }; };
        Assert.Equal("host_key_changed", (await FailureAsync(() => rig.Nas.OpenAsync(row, default))).Code);
        Assert.Equal(Pin, (await store.TargetsAsync(true, default)).Single().HostKey);
    }

    [Fact]
    public async Task A_cancel_while_the_NAS_wakes_up_for_a_run_deletes_the_lease()
    {
        await using var rig = await StartAsync(new NasApp { LeaseState = "waking", Status = "waking" });
        var row = Row(Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        var open = rig.Nas.OpenAsync(row, cts.Token);
        await WaitAsync(() => rig.App.Count("GET /api/nas/v1/status") == 1);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
        Assert.Equal(1, rig.App.Count("DELETE /api/nas/v1/leases/lease-1"));
    }

    // ---- the migration

    [Fact]
    public async Task The_table_knows_the_source_allows_one_nas_row_and_only_of_the_kind_sftp()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        await kit.ScalarAsync("insert into backup_targets (id, kind, name, path) values ('" + Guid.NewGuid() + "', 'folder', 'f', '/f')");
        Assert.Equal("own", (await kit.ScalarAsync("select source from backup_targets"))?.ToString());
        await kit.ScalarAsync($"insert into backup_targets (id, kind, name, path, host, port, user_name, host_key, source) values ('{Guid.NewGuid()}', 'sftp', 'NAS', '/b', 'example.com', 22, 'u', '{Pin}', 'nas')");
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync($"insert into backup_targets (id, kind, name, path, host, port, user_name, host_key, source) values ('{Guid.NewGuid()}', 'sftp', 'NAS2', '/b', 'example.com', 22, 'u', '{Pin}', 'nas')"));
        await kit.ScalarAsync($"insert into backup_targets (id, kind, name, path, host, port, user_name, host_key) values ('{Guid.NewGuid()}', 'sftp', 'own', '/b', 'example.com', 22, 'u', '{Pin}')");   // an own sftp row is fine
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync("insert into backup_targets (id, kind, name, path, source) values ('" + Guid.NewGuid() + "', 'folder', 'x', '/x', 'nas')"));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync("insert into backup_targets (id, kind, name, path, source) values ('" + Guid.NewGuid() + "', 'folder', 'y', '/y', 'cloud')"));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync("update backup_targets set last_code = '' where kind = 'folder'"));
        await Assert.ThrowsAsync<PostgresException>(() => kit.ScalarAsync($"update backup_targets set last_code = '{new string('c', 41)}' where kind = 'folder'"));
        await kit.ScalarAsync("update backup_targets set last_code = 'nas_paused' where kind = 'folder'");
    }
}
