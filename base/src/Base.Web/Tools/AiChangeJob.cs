using System.Globalization;
using Base.Accounts;
using Base.Web.Settings;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Base.Web;

/// <summary>
/// One batched notice (TOOL-06, decision 375): the AI of <see cref="Person"/> made <see cref="Count"/> changes since <see cref="Since"/>, and nothing told the administrators yet. <see cref="Link"/> is the page that shows them (a local path of this app). The notice has the words
/// ready in both languages of the family (<see cref="Title"/>, <see cref="TitleDe"/>) so a notify part that sends it elsewhere needs no texts of its own.
/// </summary>
/// <param name="Administrators">The names of the people who hold the administrator role at this moment: whom the notice is for.</param>
public sealed record AiChangeNotice(string Person, int Count, DateTimeOffset Since, string Link, IReadOnlyList<string> Administrators)
{
    /// <summary>The path of the page that shows the changes.</summary>
    public const string ActivityLink = "/settings/ai-activity";

    public string Title => Count == 1 ? "The AI made 1 change" : string.Create(CultureInfo.InvariantCulture, $"The AI made {Count} changes");

    public string TitleDe => Count == 1 ? "Die KI hat 1 Änderung gemacht" : string.Create(CultureInfo.InvariantCulture, $"Die KI hat {Count} Änderungen gemacht");
}

/// <summary>
/// Where the notice of the changes of an AI goes (TOOL-06, decision 375). The base calls it at most once per person and per window (<see cref="AiChangeJob.NoticeWindow"/>), only when something changed, with all the changes of the stretch counted once. The default
/// (<see cref="HistoryAiChangeNotifier"/>) writes a line to the history of the person's account. A later notify part (the hub's notice of an app, <c>POST /api/apps/notify</c>) replaces it by registering its own <see cref="IAiChangeNotifier"/>; nothing else changes. A notifier that
/// throws keeps the changes un-noticed: the next round tries again, so a notice is never lost, only late.
/// </summary>
public interface IAiChangeNotifier
{
    Task NotifyAsync(AiChangeNotice notice, CancellationToken ct);
}

/// <summary>The default notifier: one line in the history of the person whose AI acted (event <c>ai.notice</c>, the count and the start of the stretch). No message leaves the app.</summary>
internal sealed class HistoryAiChangeNotifier(AuditStore audit) : IAiChangeNotifier
{
    public Task NotifyAsync(AiChangeNotice notice, CancellationToken ct) =>
        audit.AddAsync(notice.Person, "ai.notice", null, string.Create(CultureInfo.InvariantCulture, $"changes={notice.Count} since={notice.Since:yyyy-MM-ddTHH:mm:ssZ} link={notice.Link}"), ct);
}

/// <summary>
/// The small hosted job of the AI's changes (TOOL-06, decision 375). Each minute it sends the batched notices (<see cref="NoticeAsync"/>): a person whose AI made changes that no notice told about, the first of them older than <see cref="NoticeWindow"/>, gets ONE
/// notice with the count, so two changes in a quarter of an hour are one notice and a person is never told more than once per window. Each hour it purges (<see cref="PurgeAsync"/>): the archive and the changes older than the setting <see cref="KeepDaysKey"/>
/// (<see cref="DefaultKeepDays"/> days when nobody set it) go; nothing younger is touched. Both methods are public so a test runs one round at a chosen time.
/// </summary>
public sealed class AiChangeJob(NpgsqlDataSource db, IAiChangeNotifier notifier, SettingsStore settings, TimeProvider clock, ILogger<AiChangeJob> log, ErrorBuffer? errors = null) : BackgroundService
{
    /// <summary>The instance setting that says how many days the archive and the changes are kept.</summary>
    public const string KeepDaysKey = "ai.keepDays";

    public const int DefaultKeepDays = 90, MinKeepDays = 7, MaxKeepDays = 365;

    /// <summary>How long a person's changes are gathered into one notice.</summary>
    public static readonly TimeSpan NoticeWindow = TimeSpan.FromMinutes(15);

    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Sends the notices that are due and marks what they told. Returns how many were sent.</summary>
    public async Task<int> NoticeAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var due = await AiChangeStore.DueNoticesAsync(db, clock.GetUtcNow(), NoticeWindow, ct);
            if (due.Count == 0) return 0;
            var admins = await AiChangeStore.AdministratorsAsync(db, ct);
            var sent = 0;
            foreach (var d in due)
            {
                try
                {
                    await notifier.NotifyAsync(new AiChangeNotice(d.Person, d.Count, d.Since, AiChangeNotice.ActivityLink, admins), ct);
                    await AiChangeStore.MarkNoticedAsync(db, d.UserId, d.LastId, ct);
                    sent++;
                }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning("A notice of AI changes could not be sent ({Type}); it is tried again.", e.GetType().Name); }
            }
            return sent;
        }
        finally { _one.Release(); }
    }

    /// <summary>The days the changes and the archive are kept: the setting, or <see cref="DefaultKeepDays"/> when it is missing or out of range.</summary>
    public async Task<int> KeepDaysAsync(CancellationToken ct)
    {
        var all = await settings.GetInstanceAsync(ct);
        return all.TryGetValue(KeepDaysKey, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days is >= MinKeepDays and <= MaxKeepDays ? days : DefaultKeepDays;
    }

    /// <summary>Deletes the archived rows and the changes older than the keep time. Returns how many of each.</summary>
    public async Task<(int Archived, int Changes)> PurgeAsync(CancellationToken ct) =>
        await AiChangeStore.PurgeAsync(db, clock.GetUtcNow() - TimeSpan.FromDays(await KeepDaysAsync(ct)), ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        var purged = DateTimeOffset.MinValue;
        try
        {
            do
            {
                try
                {
                    await NoticeAsync(stoppingToken);
                    if (clock.GetUtcNow() - purged > TimeSpan.FromHours(1)) { await PurgeAsync(stoppingToken); purged = clock.GetUtcNow(); }
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The job of the AI's changes failed ({Type}); it runs again in a minute.", e.GetType().Name); errors?.Worker(nameof(AiChangeJob), e); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
