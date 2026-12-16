using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using Base.Data;

namespace Base.Service;

public static class ServiceRegistration
{
    /// <summary>
    /// Registers the framework (the request scope, the permission table, the id of the app for the names of the cookies) and, from the assemblies,
    /// every class derived from <see cref="Service{TIn, TOut}"/> as a singleton. The permission table is the app's role-to-permissions map.
    /// <typeparamref name="TSessions"/> is what knows sessions: the accounts' <c>SessionAccess</c> in an app, a stand-in in a test.
    /// </summary>
    public static IServiceCollection AddServices<TSessions>(this IServiceCollection services, string appId, IReadOnlyDictionary<string, string[]> permissions, params Assembly[] assemblies)
        where TSessions : class, ICallerReader, ISessionGate
    {
        services.AddSingleton(new Permissions(permissions));
        services.AddSingleton(new AppId(appId));
        services.AddSingleton<TSessions>();
        services.AddSingleton<ICallerReader>(sp => sp.GetRequiredService<TSessions>());
        services.AddSingleton<ISessionGate>(sp => sp.GetRequiredService<TSessions>());
        services.AddSingleton<WriteNotifier>();
        services.AddSingleton<PersonRequestNotifier>();
        services.AddHostedService<PersonRequestPump>();
        services.AddScoped<RequestScope>();
        var named = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in assemblies.Distinct().SelectMany(a => a.GetTypes()).Where(IsService))
        {
            // two assemblies (the base, a part, the app) may not both have a service of one name (decision 791)
            if (!named.TryAdd(type.FullName ?? type.Name, type)) throw new InvalidOperationException($"The service {type.FullName} exists twice: in {named[type.FullName ?? type.Name].Assembly.GetName().Name} and in {type.Assembly.GetName().Name}. Rename one.");
            services.AddSingleton(type);
            services.AddSingleton(sp => (IService)sp.GetRequiredService(type));
        }
        return services;
    }

    private static bool IsService(Type t)
    {
        if (t.IsAbstract || t.IsInterface) return false;
        for (var b = t.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Service<,>)) return true;
        return false;
    }

    /// <summary>
    /// Makes every service once, at start, so one that cannot name its permission stops the start and not the first request (the design of 1.0).
    /// </summary>
    public static void VerifyServices(this IServiceProvider services)
    {
        var all = services.GetServices<IService>().ToList();
        ToolMarks.Verify(all);
        foreach (var s in all) _ = s.Info;          // a service that cannot make its info stops the start here
    }
}
