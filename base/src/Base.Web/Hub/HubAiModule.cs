using Base.Service;
using Base.Web.Settings;
namespace Base.Web;

public sealed record HubConnectionDto(string? Url, bool KeySet, string? Host, string? InnerUrl);
/// <summary>The models for the card Connections (0.5.1): the hub's answer as it is, after <see cref="HubAi.ParseModels"/>.</summary>
public sealed record AiModelsDto(AiModel[] Models, string? Default, string[] Unavailable);

/// <summary>
/// What the AI through the hub needs registered (AI-01): the key store (the address of the hub's API and the hub app key, pasted by hand, contract stage 2; the key goes in and never comes back),
/// the zone of a person for the day of the limits and the one client. The connection is saved by the services of <c>ConnectionServices</c>; a person's own state is <c>ReadAiState</c>.
/// </summary>
internal static class HubAiModule
{
    public static IServiceCollection AddBaseAi(this IServiceCollection services)
    {
        services.AddSingleton<HubKeyStore>();
        services.AddSingleton<Zones>();
        services.AddSingleton<PersonZone>(sp => new StoredPersonZone(sp.GetRequiredService<SettingsStore>(), sp.GetRequiredService<Zones>()).Read);     // the person's zone setting; an app with another source registers its own after AddBase
        services.AddSingleton<HubAi>();
        services.AddSingleton<AiOrders>();       // large AI jobs: a number of calls a person started, off until an admin allows it
        return services;
    }

    public static HubConnectionDto Dto(HubConnection c) => new(c.Url, c.Key is not null, c.Host, c.InnerUrl);
}
