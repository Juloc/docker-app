using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>
/// The guided setup of an app (decision 796): reads and writes the state (one installation setting, no table), asks the live checks of the steps and answers the page pipeline (<see cref="IShellSetup"/>). A singleton; it is there in every app, the steps are empty when the app declares none.
/// </summary>
internal sealed class SetupFrame(BaseAppOptions options, SettingsStore store, IServiceProvider root, ILogger<SetupFrame> log) : IShellSetup
{
    public const string Address = "/setup/steps";

    /// <summary>The value of the field "do" that hides the banner (a constant, so the scan of error codes does not mistake it for one).</summary>
    public const string DismissDo = "dismiss";

    private volatile bool _settled;       // started or hidden was seen once: the first visit asks nothing again until the next start

    public IReadOnlyList<SetupStep> Steps => options.Setup ?? [];

    public async ValueTask<SetupState> ReadAsync(CancellationToken ct) =>
        SetupPlan.Parse((await store.GetInstanceAsync(ct)).GetValueOrDefault(SetupPlan.SettingKey), Steps);

    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>How long a Done check may take (a slower one counts as not done, so a hanging check never holds a page).</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Reads the state, lets <paramref name="change"/> make the new one and writes it, one at a time in this process, so two administrators who press at once do not lose each other's skip or hide. A null from <paramref name="change"/> writes nothing.
    /// Returns what was written, or null when the change refused.
    /// </summary>
    public async ValueTask<SetupState?> UpdateAsync(Func<SetupState, SetupState?> change, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var next = change(await ReadAsync(ct));
            if (next is not null) await store.SetInstanceAsync(SetupPlan.SettingKey, SetupPlan.ToJson(next), ct);
            return next;
        }
        finally { _lock.Release(); }
    }

    /// <summary>The keys of the steps whose check says done now. The checks run at the same moment, each with its own scope and at most <see cref="CheckTimeout"/>; a check that throws or is too slow counts as not done (logged by type only).</summary>
    public async ValueTask<IReadOnlySet<string>> DoneAsync(CancellationToken ct, string? onlyKey = null)
    {
        var steps = Steps.Where(s => onlyKey is null || s.Key == onlyKey).ToList();
        var results = await Task.WhenAll(steps.Select(step => CheckAsync(step, ct)));
        return steps.Where((_, i) => results[i]).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<bool> CheckAsync(SetupStep step, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CheckTimeout);
        try
        {
            await using var call = new PlatformCall(root, limit.Token, "127.0.0.1");
            return await step.Done(call).AsTask().WaitAsync(CheckTimeout, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log.LogWarning("Setup step {Step}: the Done check failed or was too slow ({Type}); it counts as not done.", step.Key, e.GetType().Name);
            return false;
        }
    }

    private static bool IsAdmin(RequestScope scope) => scope.Allows(BasePermissions.Settings);

    public async ValueTask<string?> FirstVisitAsync(RequestScope scope, Caller caller, CancellationToken ct)
    {
        if (_settled || Steps.Count == 0 || !IsAdmin(scope)) return null;
        try
        {
            var first = false;
            var written = await UpdateAsync(state =>
            {
                if (state.Started || state.Dismissed) return null;
                first = true;
                return state with { Started = true };
            }, ct);
            if (!first) { _settled = true; return null; }
            _settled = written is not null;
            return Address;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log.LogWarning("Setup: the first visit could not be marked ({Type}); the home page is shown.", e.GetType().Name);
            return null;
        }
    }

    public async ValueTask<IComponent?> BannerAsync(RequestScope scope, Caller caller, string path, string here, CancellationToken ct)
    {
        if (Steps.Count == 0 || !IsAdmin(scope) || path.StartsWith(Address, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var state = await ReadAsync(ct);
            if (!state.Started || state.HiddenFor(Steps)) return null;
            var done = await DoneAsync(ct);
            if (SetupPlan.Finished(Steps, done, state)) return null;
            return Banner(done, here);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log.LogWarning("Setup: the banner could not be made ({Type}); the page is shown without it.", e.GetType().Name);
            return null;
        }
    }

    private El Banner(IReadOnlySet<string> done, string here) =>
        new El(Tag.Div, new Notice("",
            new Say("guide.banner", ("n", SetupPlan.DoneCount(Steps, done).ToString(System.Globalization.CultureInfo.InvariantCulture)), ("m", Steps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            new El(Tag.Div,
                new LinkButton(Address, "guide.banner_go", ButtonKind.Tonal) { IconName = Ic.Right, Mini = true },
                new Form(Address, new HiddenField("do", DismissDo), new HiddenField("back", here), new Button("guide.banner_hide", ButtonKind.Quiet) { })
                { Layout = "" }).Class("cluster"))).Class("setup-banner");
}
