using Microsoft.Extensions.DependencyInjection.Extensions;
namespace Base.Web;

public sealed record HubSettingsDto(string? Url, string? ClientId, bool SecretSet, bool Enabled, string? Name);
public sealed record HubCheckDto(string Name, string Issuer, bool EndSession);

/// <summary>What the page of the hub for signing in shows, and the services the flow needs; the settings and the check are the services of <c>ConnectionServices</c>.</summary>
internal static class HubModule
{
    public static IServiceCollection AddBaseHub(this IServiceCollection services)
    {
        services.AddSingleton<HubSettingsStore>();
        services.AddSingleton(sp => new HubDirectory(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<HubTokens>();
        services.AddSingleton<StatementReplays>();          // the tool door's statements of the hub, used once (SEC-07, TOOL-03)
        services.AddSingleton<HubStatementReader>();
        services.AddSingleton<HubFlowStore>();
        services.AddSingleton<AiUse>();
        services.AddSingleton<HubAiChoice>();                // the hub's door about a person's AI switches (decision 1064)
        services.AddSingleton<HubSignIn>();
        services.AddSingleton<HubSettingsEvent>();
        services.AddSingleton<HubJoinCookies>();             // the browser's side of a sign-in that waits for one press: join, or start new
        services.AddSingleton<HubProof>();                   // what the host names of an older session (IHubJoinProof)
        services.AddSingleton<SilentHubStart>();             // the silent sign-in through the hub (decision 758)
        services.TryAddSingleton<ConnectClient>(_ => new ConnectClient());      // the asking half of connect (CONTRACT-03); a test registers one with a handler before this
        services.AddSingleton<ConnectionForgetter>();
        services.AddSingleton<Base.Accounts.IHubKeySource, HubKeySource>();      // the hub's one key for AppConnections.GetAsync (decision 416)
        return services;
    }

    public static HubSettingsDto Dto(HubConfig c) => new(c.Url, c.ClientId, c.Secret is not null, c.Enabled, c.Name);
}
