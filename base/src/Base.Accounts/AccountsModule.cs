using Base.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>Registers the accounts of the base in an app.</summary>
public static class AccountsModule
{
    /// <summary>The numbered SQL scripts of the accounts.</summary>
    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(AccountsModule).Assembly, "accounts");

    /// <param name="issuer">The name of the app, shown by authenticator apps.</param>
    /// <param name="secretKey">The key for encrypted values, see <see cref="SecretBox.ResolveKey"/>.</param>
    /// <param name="fixedSetupCode">Only for tests: a known setup code instead of a random one.</param>
    /// <param name="roles">The roles of the app (default: admin and member).</param>
    /// <param name="registration">Set when the app takes people in by itself (decision 401): the setting, <c>/register</c>, invitations by members and the approval exist only then.</param>
    public static IServiceCollection AddBaseAccounts(this IServiceCollection services, string issuer, string secretKey, string? fixedSetupCode = null, IReadOnlyList<AppRole>? roles = null, RegistrationOptions? registration = null)
    {
        services.AddSingleton(new AccountOptions(issuer));
        services.AddSingleton(new SecretBox(secretKey));
        services.AddSingleton(new SetupCode(fixedSetupCode));
        services.AddSingleton<EmergencyAccess>();           // closed until a file in the data folder opens it at the start (decision 384)
        services.AddSingleton<UserStore>();
        services.AddSingleton<RowSecret>();                 // a secret of an app's own row, bound to its table and row (decision 582)
        services.AddSingleton<HubPeople>();                 // person to hub sub, the public read of the link (decision 579)
        services.AddSingleton<SessionStore>();
        services.AddSingleton<SignInStepStore>();       // the pending second step of a sign-in (AUTH-06, decision 417)
        services.AddSingleton<RememberedDeviceStore>();     // the devices a person asked the sign-in to remember for 30 days (AUTH-18, decision 419)
        services.AddSingleton<AccessTokenStore>();
        services.AddSingleton<TokenCallerReader>();       // the reader of the tool door (1.3): NOT the ICallerReader of the app, which stays the session's (SEC-07)
        services.AddSingleton<AuditStore>();
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<LoginLimiter>();
        services.AddSingleton<PasskeySite>();             // the address passkeys are bound to, the one setting they need (AUTH-17); read at the start, told when it is saved
        services.AddSingleton<PasskeyThrottle>();
        services.AddSingleton<IPasskeys, Fido2Passkeys>();
        services.AddSingleton<PasskeyStore>();
        services.AddSingleton<PasskeyService>();
        services.AddSingleton<PushStore>();               // the VAPID pair and the subscriptions of the phone push (decision 403)
        services.AddSingleton(new AppRoles(roles ?? AppRoles.Default));
        services.AddSingleton<InviteStore>();
        services.AddSingleton<HubSignInOffer>();          // told by the hub settings; the setup is closed while it is on (AUTH-09)
        services.AddSingleton<AccountService>();
        services.AddSingleton<PeopleService>();
        services.AddSingleton(new RegistrationPolicy(registration));
        services.AddSingleton<RegistrationService>();
        services.AddSingleton<HubAccounts>();
        services.TryAddSingleton(ConnectOptions.Off);       // an app that offers connect (BaseAppOptions.Connect) registers its options before this call (CONTRACT-03)
        services.AddSingleton<ConnectStore>();
        services.AddSingleton<ConnectedApps>();
        services.AddSingleton<AppConnectionStore>();       // the asking half: the connects this app started and what they made (CONTRACT-03)
        services.AddSingleton<AppConnections>();
        services.AddSingleton<OutsideStore>();            // outside accounts: the clients, the flows, the connections and the queue of tokens to revoke (decision 367)
        services.AddHostedService<SessionPurgeWorker>();
        return services;
    }
}

/// <summary>Once an hour: removes sessions that have run out and tokens that ended long ago, and forgets old lockout counters.</summary>
internal sealed class SessionPurgeWorker(SessionStore sessions, AccessTokenStore tokens, SignInStepStore signInSteps, RememberedDeviceStore devices, LoginLimiter limiter, ILogger<SessionPurgeWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await sessions.PurgeAsync(stoppingToken); await tokens.PurgeAsync(stoppingToken); await signInSteps.PurgeAsync(stoppingToken); await devices.PurgeAsync(stoppingToken); limiter.Sweep(); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Removing old sessions failed; it is tried again in an hour"); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
