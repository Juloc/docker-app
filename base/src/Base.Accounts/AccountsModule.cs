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
    /// <param name="importValidFor">How long an imported person can still move over with the old password (decision 757); null: 30 days.</param>
    /// <param name="secondFactor">Whether a right password alone signs in a person without an authenticator (<c>BaseAppOptions.SecondFactor</c>, AUTH-06, decision 789); default: optional.</param>
    /// <param name="registration">Set when the app takes people in by itself (decision 401): the setting, <c>/register</c>, invitations by members and the approval exist only then.</param>
    public static IServiceCollection AddBaseAccounts(this IServiceCollection services, string issuer, string secretKey, string? fixedSetupCode = null, IReadOnlyList<AppRole>? roles = null, RegistrationOptions? registration = null, TimeSpan? importValidFor = null, SecondFactorMode secondFactor = SecondFactorMode.Optional)
    {
        if (importValidFor is { } valid && (valid <= TimeSpan.Zero || valid > TimeSpan.FromDays(3650))) throw new ArgumentOutOfRangeException(nameof(importValidFor), "ImportValidFor is between a moment and ten years.");
        services.AddSingleton(new AccountOptions(issuer, importValidFor, secondFactor));
        services.AddSingleton(new SecretBox(secretKey));
        services.AddSingleton(new SetupCode(fixedSetupCode));
        services.AddSingleton<EmergencyAccess>();           // closed until a file in the data folder opens it at the start (decision 384)
        services.AddSingleton<UserStore>();
        services.AddSingleton<RowSecret>();                 // a secret of an app's own row, bound to its table and row (decision 582)
        services.AddSingleton<HubPeople>();                 // person to hub sub, the public read of the link (decision 579)
        services.AddSingleton<SessionStore>();
        services.TryAddSingleton<IAccountSwitch, NoAccountSwitch>();          // an app with several accounts registers its own (decision 1156)
        services.AddSingleton<KeptSessions>();
        services.AddSingleton<FrameHandoverStore>();    // the one-time codes of the hand-over to an app in a cross-site frame (decision 759)
        services.AddSingleton<FrameHandovers>();
        services.AddSingleton<SignInStepStore>();       // the pending second step of a sign-in (AUTH-06, decision 417)
        services.AddSingleton<RememberedDeviceStore>();     // the devices a person asked the sign-in to remember for 30 days (AUTH-18, decision 419)
        services.TryAddSingleton(TokenScopes.None);      // an app's own scopes (BaseAppOptions.TokenScopes) are registered before this call (decision 1088)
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
        services.AddSingleton<FirstAccountService>();     // the first account of the guided first start: with a password (second factor optional) or with a passkey (decision 802)
        services.AddSingleton<PeopleService>();
        services.AddSingleton<PeopleImport>();            // an app's people that come over once with their old password hash (decision 757)
        services.AddSingleton<PersonGroupStore>();        // groups of people, a household (decision 906)
        services.AddSingleton<OwnGroupDirectory>();       // the people of the own groups, id and name only (decision 906)
        services.AddSingleton<PersonShareStore>();        // one thing shared with one person of an own group (decision 907)
        services.AddSingleton(new RegistrationPolicy(registration));
        services.AddSingleton<RegistrationService>();
        services.AddSingleton<AccessEnding>();             // ends a person's sessions, keys and links in one transaction; the app adds its IAccessEnding hooks
        services.AddSingleton<HubAccounts>();
        services.AddSingleton<HubJoinStore>();              // the sign-ins through the hub that wait for one press (migration 039)
        services.AddSingleton<HubJoins>();
        services.AddSingleton<OidcAccounts>();            // the person of an outside OpenID Connect provider, by (issuer, sub) only (AUTH-19)
        services.TryAddSingleton(ConnectOptions.Off);       // an app that offers connect (BaseAppOptions.Connect) registers its options before this call (CONTRACT-03)
        services.AddSingleton<ConnectStore>();
        services.AddSingleton<ConnectedApps>();
        services.AddSingleton<HubGrantKeys>();       // the key an app hands to the hub it is linked to, from its own code (decision 752)
        services.AddSingleton<AppConnectionStore>();       // the asking half: the connects this app started and what they made (CONTRACT-03)
        services.AddSingleton<AppConnections>();
        services.AddSingleton<OutsideStore>();            // outside accounts: the clients, the flows, the connections and the queue of tokens to revoke (decision 367)
        services.AddHostedService<SessionPurgeWorker>();
        return services;
    }
}

/// <summary>Once an hour: removes sessions that have run out and tokens that ended long ago, and forgets old lockout counters.</summary>
internal sealed class SessionPurgeWorker(SessionStore sessions, FrameHandoverStore handovers, AccessTokenStore tokens, SignInStepStore signInSteps, RememberedDeviceStore devices, LoginLimiter limiter, UserStore users, AccountOptions accountOptions, TimeProvider clock, ILogger<SessionPurgeWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await sessions.PurgeAsync(stoppingToken); await handovers.PurgeAsync(stoppingToken); await tokens.PurgeAsync(stoppingToken); await signInSteps.PurgeAsync(stoppingToken); await devices.PurgeAsync(stoppingToken); await users.ExpireImportsAsync(clock.GetUtcNow() - accountOptions.ImportWindow, stoppingToken); limiter.Sweep(); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Removing old sessions failed; it is tried again in an hour"); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
