using Base.Core;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Web;

/// <summary>
/// What <see cref="SetupStep.Done"/> and <see cref="SetupStep.Applies"/> get (decisions 796 and 797): a scope of the app's services and a request scope. For an App step the caller is the system (the role admin, no person, <see cref="PersonId"/> is null);
/// for a Person step the caller is the person who looks at the setup, so the app's own services answer for that person exactly as for a page. It lives for one check.
/// </summary>
public sealed class SetupCall : IAsyncDisposable
{
    private readonly AsyncServiceScope _scope;

    internal SetupCall(IServiceProvider root, CancellationToken ct, Caller? person)
    {
        _scope = root.CreateAsyncScope();
        Ct = ct;
        PersonId = person?.UserId;
        Scope = _scope.ServiceProvider.GetRequiredService<RequestScope>();
        Scope.SetClient(new ClientInfo("127.0.0.1", null));
        Scope.UseCaller(person is null
            ? new Caller(Guid.Empty, Permissions.AdminRole, PlatformCall.CallerName, "en", Caller.DefaultTheme, null, Guid.Empty, "", false, Via: Via.Platform)
            : person with { FormToken = "" });
    }

    /// <summary>The services of the scope: the app's own stores and options.</summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    public RequestScope Scope { get; }

    /// <summary>The person whose setup is looked at; null for an App step.</summary>
    public Guid? PersonId { get; }

    public CancellationToken Ct { get; }

    /// <summary>Runs a service of the app, exactly as a page's call would run it.</summary>
    public ValueTask<Result<TOut>> Run<TIn, TOut>(Service<TIn, TOut> service, TIn input) => Scope.Run(service, input, Ct);

    /// <summary>The service of the type <typeparamref name="TService"/> of the app (every service is a singleton of the services).</summary>
    public TService Service<TService>() where TService : notnull => Services.GetRequiredService<TService>();

    public ValueTask DisposeAsync() => _scope.DisposeAsync();
}
