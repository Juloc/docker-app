using DockerApp.Caddy;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Install;
using DockerApp.Registry;
using DockerApp.Stacks;
using DockerApp.Terminal;
using DockerApp.Schedules;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DockerApp.Backup;
using DockerApp.Cleanup;
using DockerApp.Deploy;

namespace DockerApp;

public static class DockerServices
{
    /// <summary>The parts of the app that are not pages or services: the engine client and its rules, the catalog file, the last look and the worker that keeps it fresh.</summary>
    public static IServiceCollection AddDockerApp(this IServiceCollection services)
    {
        services.AddSingleton<DockerEngine>();
        services.AddSingleton<DockerAccess>();
        services.AddSingleton<VersionMarks>();
        services.AddSingleton<CatalogFile>();
        // decision 171: the store catalog is built and published by the app (the registry and the raw files are public, read without a sign-in)
        services.AddHttpClient(CatalogBuild.ClientName, c => c.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<CatalogBuild>();
        services.AddSingleton<CatalogPictures>();
        services.AddSingleton<CatalogPublisher>();
        services.AddSingleton<CatalogWatcher>();
        services.AddHostedService(p => p.GetRequiredService<CatalogWatcher>());
        // decision 182: sources of apps from elsewhere, fetched over https (no redirect is followed by the client itself: the fetcher follows at most three, each to https)
        services.AddHttpClient(SourceFetcher.ClientName, c => c.Timeout = Timeout.InfiniteTimeSpan).ConfigurePrimaryHttpMessageHandler(p => SourceAddresses.Handler(p.GetRequiredService<ISourceResolver>()));
        services.TryAddSingleton<ISourceResolver, DnsSourceResolver>();
        services.AddSingleton<SourceStore>();
        services.AddSingleton<SourceFetcher>();
        services.AddSingleton<SourceDesk>();
        services.AddHttpContextAccessor();          // the store's source doors read the person JulOS names (decision 237)
        services.AddSingleton<DoorPerson>();
        services.AddHostedService<SourceWatcher>();
        services.AddSingleton<MachineSnapshot>();
        services.AddHostedService<MachineWatcher>();
        services.AddSingleton<LoadSnapshot>();
        services.AddHostedService<LoadWatcher>();
        services.AddSingleton<CellWatcher>();
        services.AddSingleton<DockerApp.Machine.StackHeads>();
        services.AddHostedService(p => p.GetRequiredService<CellWatcher>());
        services.AddSingleton<LogFeed>();
        services.AddSingleton<ActionRunner>();
        services.AddSingleton<ComposeCli>();
        services.AddSingleton<StackFiles>();
        services.AddSingleton<StackStore>();
        services.AddSingleton<ExceptionStore>();
        services.AddSingleton<HistoryLog>();
        services.AddSingleton<HistoryStore>();
        services.AddSingleton<CopyStore>();
        services.AddSingleton<VolumeCopies>();
        services.AddSingleton<PointStore>();
        services.AddSingleton<ChangeStore>();
        services.AddSingleton<PointDesk>();
        services.AddSingleton<StorageDesk>();
        // decision 188: the backup of the whole machine (keys, store of runs, the run, the test restore, the clock)
        services.AddSingleton<BackupKeys>();
        // addendum 3: the NAS as a target, through the NAS app's door (the connection is the base's)
        services.TryAddSingleton<INasLinks, NasLinks>();
        services.TryAddSingleton<NasDoor>();
        services.AddSingleton<NasTargets>();
        services.AddSingleton<BackupStore>();
        services.AddSingleton<BackupTemp>();
        services.AddSingleton<MachineJobLock>();
        services.AddSingleton<BackupDesk>();
        services.AddSingleton<BackupTestDesk>();
        services.AddSingleton<RestoreDesk>();
        services.AddSingleton<BackupClock>();
        services.AddHostedService<BackupWatcher>();
        services.AddSingleton<CleanupDesk>();
        services.AddSingleton<BatchRunner>();
        services.AddSingleton<JobHistory>();
        services.AddHostedService<CopyExpiry>();
        // slice 7 (decision 75): Docker's events into the history, and its messages through the base's HubMessages (decision 78)
        services.AddSingleton<OwnWork>();
        services.AddSingleton<EventStore>();
        services.AddSingleton<EventMessages>();
        services.AddSingleton<Notices>();
        services.AddSingleton<Base.Web.Desk.ISearchSource, DockerApp.Search.DockerSearch>();
        services.TryAddSingleton(EventTiming.Default);
        services.AddSingleton<EventProcessor>();
        services.AddSingleton<EventFollower>();
        services.AddHostedService<EventWatcher>();
        services.TryAddSingleton(GuardTiming.Default);
        services.TryAddSingleton(new MajorWall());                       // decision 221: only a test sets it off
        services.TryAddSingleton<HealthProbe>();
        services.AddSingleton<HealthFile>();
        services.AddSingleton<DriftDesk>();
        services.AddHostedService<StartAdopter>();
        services.AddSingleton<DeployDesk>();
        services.AddSingleton<CaddyKeyStore>();
        services.AddSingleton<CaddyClient>();
        services.AddSingleton<HubStoreClient>();
        services.TryAddSingleton(InstallTiming.Default);
        services.AddSingleton<InstallDesk>();
        services.TryAddSingleton(RegistryRoutes.Default);
        services.AddSingleton<RegistryClient>();
        services.AddSingleton<CoreRequests>();
        services.AddSingleton<UpdateStore>();
        services.AddSingleton<UpdateScanner>();
        services.AddSingleton<UpdateDesk>();
        services.AddSingleton<UpdateRunner>();
        services.AddSingleton<UpdatePlanner>();
        services.AddHostedService<UpdateWindow>();
        // decision 91: the schedules and the clock that runs them
        services.AddSingleton<ScheduleStore>();
        services.AddSingleton<ScheduleDesk>();
        services.AddHostedService<ScheduleWatcher>();
        services.AddSingleton<ImportFiles>();
        services.AddSingleton<SideCarry>();
        services.AddSingleton<AdoptDesk>();
        services.AddSingleton<SharedDb>();
        services.AddSingleton<SharedDbNetwork>();
        services.AddSingleton<DatabaseSnapshot>();
        services.AddHostedService<DatabaseWatcher>();
        // slice 9 (decision 77): the terminal of a container, recorded
        services.AddSingleton<TerminalStore>();
        services.AddSingleton<TerminalHub>();
        services.AddHostedService<TerminalWatcher>();
        return services;
    }
}
