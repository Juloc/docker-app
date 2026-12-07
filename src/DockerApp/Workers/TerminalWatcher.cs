using DockerApp.Terminal;

namespace DockerApp;

/// <summary>
/// Looks at the open terminals every few seconds (slice 9, decision 77): the idle time, the longest life, the recording that waits to be written, the recordings whose days are over. What a crash left open is marked lost at the start, and what is open
/// when the app stops ends with the word <c>shutdown</c>. The work is <see cref="TerminalHub.SweepAsync"/>, which a test calls directly.
/// </summary>
public sealed class TerminalWatcher(TerminalHub hub, Base.Web.Settings.SettingsStore settings, ILogger<TerminalWatcher> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            await hub.MarkLostAsync(TerminalRules.Read(await settings.GetInstanceAsync(stopping)), stopping);
            using var timer = new PeriodicTimer(Every);
            while (await timer.WaitForNextTickAsync(stopping)) await hub.SweepAsync(stopping);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is Npgsql.NpgsqlException or InvalidOperationException) { log.LogWarning(e, "The terminals could not be looked at"); }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await hub.CloseAllAsync();
    }
}
