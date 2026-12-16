using Base.Core;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Web;

/// <summary>
/// What a delegate of <see cref="PlatformOptions"/> gets (decision 782): a scope of the services and a request scope whose caller is the system (<see cref="Via.Platform"/>, the role admin, no person). The delegate runs the app's own services with <see cref="Run{TIn, TOut}"/>, so
/// their permission, their checks and their trips are the same as for a page. It is made after the API key was checked and lives for one answer.
/// </summary>
public sealed class PlatformCall : IAsyncDisposable
{
    /// <summary>The name the system caller carries in a history line.</summary>
    public const string CallerName = "platform";

    private readonly AsyncServiceScope _scope;

    internal PlatformCall(IServiceProvider root, CancellationToken ct, string address)
    {
        _scope = root.CreateAsyncScope();
        Ct = ct;
        Scope = _scope.ServiceProvider.GetRequiredService<RequestScope>();
        Scope.SetClient(new ClientInfo(address, null));
        Scope.UseCaller(new Caller(Guid.Empty, Permissions.AdminRole, CallerName, "en", Caller.DefaultTheme, null, Guid.Empty, "", false, Via: Via.Platform));
    }

    /// <summary>The services of the scope: the app's own stores and options.</summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    public RequestScope Scope { get; }

    public CancellationToken Ct { get; }

    /// <summary>Runs a service of the app as the system caller, exactly as a page's call would run it.</summary>
    public ValueTask<Result<TOut>> Run<TIn, TOut>(Service<TIn, TOut> service, TIn input) => Scope.Run(service, input, Ct);

    /// <summary>The service of the type <typeparamref name="TService"/> of the app (every service is a singleton of the services).</summary>
    public TService Service<TService>() where TService : notnull => Services.GetRequiredService<TService>();

    public ValueTask DisposeAsync() => _scope.DisposeAsync();
}
