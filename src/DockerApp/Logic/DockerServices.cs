using DockerApp.Docker;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DockerApp;

public static class DockerServices
{
    /// <summary>The parts of the app that are not pages or services: the engine client and its rules, the catalog file, the last look and the worker that keeps it fresh.</summary>
    public static IServiceCollection AddDockerApp(this IServiceCollection services)
    {
        services.AddSingleton<DockerEngine>();
        services.AddSingleton<DockerAccess>();
        services.AddSingleton<CatalogFile>();
        services.AddSingleton<MachineSnapshot>();
        services.AddHostedService<MachineWatcher>();
        services.AddSingleton<LoadSnapshot>();
        services.AddHostedService<LoadWatcher>();
        services.AddSingleton<LogFeed>();
        services.AddSingleton<ActionRunner>();
        services.AddSingleton<ComposeCli>();
        services.AddSingleton<StackFiles>();
        services.AddSingleton<StackStore>();
        services.AddSingleton<HistoryLog>();
        services.TryAddSingleton(GuardTiming.Default);
        services.TryAddSingleton<HealthProbe>();
        services.AddSingleton<HealthFile>();
        services.AddSingleton<DeployDesk>();
        services.AddSingleton<ImportFiles>();
        services.AddSingleton<AdoptDesk>();
        services.AddSingleton<SharedDb>();
        services.AddSingleton<DatabaseSnapshot>();
        services.AddHostedService<DatabaseWatcher>();
        return services;
    }
}
