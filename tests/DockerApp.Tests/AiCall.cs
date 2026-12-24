using Base.Core;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// A service as an AI reaches it once the person said yes: the person of the session, come through the token door, the client "laptop". A write service checks a token caller against the token's own table: such a test passes <c>Via.Browser</c>. For the tools that always ask (dangerous or going out, decision 234), which a test cannot run through the door itself.
/// </summary>
internal static class AiCall
{
    public static async Task<Result<TOut>> RunAsync<TService, TIn, TOut>(AppKit kit, string session, TIn input, Via via = Via.Token) where TService : Service<TIn, TOut>
    {
        var ct = TestContext.Current.CancellationToken;
        Caller? person;
        await using (var first = kit.App.Services.CreateAsyncScope())
        {
            var reader = first.ServiceProvider.GetRequiredService<RequestScope>();
            reader.Enter();
            person = await reader.ResolveCallerAsync(session, ct);
        }
        await using var scope = kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        request.Enter();
        request.UseCaller(person! with { Via = via, Client = via == Via.Token ? "laptop" : null });
        return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, ct);
    }
}
