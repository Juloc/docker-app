using System.Net;
using Base.Accounts;
using Base.Data;
using Base.Ui;
using Base.Web.Push;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Web.Notifications;

/// <summary>One summary that was told: whose and how many notices it names.</summary>
public sealed record QuietSummarySent(Guid Person, int Count);

/// <summary>
/// The summary at the end of a person's quiet hours (decision 783): the notices that waited are taken in ONE statement (<see cref="NotificationStore.ClaimDueSql"/>, which releases them in the same breath), and every person who has unread ones among them gets ONE push,
/// "N Mitteilungen", that leads to the bell. The state is in the database (<c>held_until</c>), so it survives a restart (a window that ended while the server was down is told at the next start) and a summary is never sent twice; the price is that a crash between the claim and the push
/// loses the push, never doubles it, and the bell has every notice anyway. Time comes from the <see cref="TimeProvider"/> (CODE-05). Without the app's address (the setting <c>site.address</c>) nothing is pushed, as for any push.
/// </summary>
public sealed class QuietSummary(DataSources data, QuietHoursReader reader, PushDispatcher dispatcher, PasskeySite site, TextCatalog texts, TimeProvider time, ILogger<QuietSummary> log)
{
    public const string Tag = "quiet-summary";

    /// <summary>Tells the summaries whose window has ended by now; the persons that were told.</summary>
    public async Task<IReadOnlyList<QuietSummarySent>> RunOnceAsync(CancellationToken ct)
    {
        var due = await data.Write.QueryAsync(NotificationStore.ClaimDueSql, static r => (Person: r.GetGuid(0), Count: (int)r.GetInt64(1)), ct, time.GetUtcNow());
        var told = new List<QuietSummarySent>();
        foreach (var (person, count) in due)
        {
            if (count <= 0) continue;                                    // everything that waited was read in the bell meanwhile
            try
            {
                string? language = null;
                try { language = (await reader.ForAsync(person, ct)).Language; }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e) { log.LogWarning(e, "The language of a person could not be read; the summary is told in the app's default language"); }       // the rows are claimed already: the push must still go
                if (site.Available) dispatcher.Enqueue(new PushJob(person, PushPayload.Build(Title(texts.For(language), count), "", Bell.Address, Tag), "normal"));
                told.Add(new QuietSummarySent(person, count));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e) { log.LogWarning(e, "A summary of the quiet hours could not be told"); }
        }
        return told;
    }

    /// <summary>"3 Mitteilungen" in the person's language (the push is not a page, so the text is looked up and decoded here).</summary>
    internal static string Title(TextSet set, int count) =>
        WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(set.GetPlural("quiet.summary", count))).Replace("{n}", count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

/// <summary>Runs <see cref="QuietSummary"/> every half minute for the life of the server, and once at the start (a window that ended while the server was down).</summary>
internal sealed class QuietSummaryWorker(QuietSummary summary, ILogger<QuietSummaryWorker> log) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        try
        {
            do
            {
                try { await summary.RunOnceAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "The summaries of the quiet hours could not be worked; they are tried again."); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
