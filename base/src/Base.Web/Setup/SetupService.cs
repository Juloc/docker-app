using System.Collections.Concurrent;
using System.Globalization;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>What one person sees of the guided setup right now: their steps in order (App steps first, then their Person steps, without those that do not apply), which are done, and the stored state of each scope (<see cref="Merged"/> is the two put together for the plan).</summary>
internal sealed record SetupView(IReadOnlyList<SetupStep> Steps, IReadOnlySet<string> Done, IReadOnlyList<SetupPart> Parts)
{
    /// <summary>Whether the person may see any step at all (even if none applies right now).</summary>
    public bool Any { get; init; }

    /// <summary>Whether the person holds the installation's settings (an administrator): their steps are numbered after the two steps of the first start (decision 802, <see cref="SetupPlan.Numbering"/>).</summary>
    public bool Admin { get; init; }

    /// <summary>The number of this step and the total, as the person reads them ("Step 3 of 7").</summary>
    public (int N, int Of) Number(SetupStep step)
    {
        var (offset, total) = SetupPlan.Numbering(Steps.Count, Admin);
        return (offset + Steps.ToList().IndexOf(step) + 1, total);
    }

    public SetupState Merged => new(Parts.Any(p => p.State.Started), false, [.. Parts.SelectMany(p => p.State.Skipped)], null, [.. Parts.SelectMany(p => p.State.ConfirmedKeys ?? [])]);

    public bool HasBothScopes => Steps.Any(s => s.Scope == SetupScope.App) && Steps.Any(s => s.Scope == SetupScope.Person);

    public bool Hidden => Parts.All(p => p.State.HiddenFor(p.Steps));

    public bool Started => Parts.Any(p => p.State.Started);
}

/// <summary>The steps of one scope that apply to the viewer, with the stored state of that scope.</summary>
internal sealed record SetupPart(SetupScope Scope, IReadOnlyList<SetupStep> Steps, SetupState State);

/// <summary>
/// The guided setup of an app (decisions 796 and 797): reads and writes the states (the App state is one installation setting, the Person state a setting of the person, no table), asks the live checks of the steps and answers the page pipeline (<see cref="IShellSetup"/>).
/// A singleton; it is there in every app, the steps are empty when the app declares none. Everything is asked for one viewer: an administrator sees the App steps and their own Person steps, a person only their Person steps.
/// </summary>
internal sealed class SetupService(BaseAppOptions options, SettingsStore store, IServiceProvider root, TimeProvider time, ILogger<SetupService> log) : IShellSetup
{
    private const string DoDone = "done";     // the action of the step banner's form (not an error code)

    public IReadOnlyList<SetupStep> Steps => options.Setup ?? [];

    /// <summary>The name of the app (the end page says "{app} is set up").</summary>
    public string NameFor(string language) => options.NameFor(language);

    /// <summary>Where the app starts: the end page's way on.</summary>
    public string Start => options.Start;

    private readonly SemaphoreSlim _appLock = new(1, 1), _personLock = new(1, 1);

    /// <summary>How long the banner and the first visit may reuse the view of a person (the live checks) before they ask again; the frame's own writes and <see cref="SetupFrame.AfterStep"/> end it at once.</summary>
    public static readonly TimeSpan ViewCacheFor = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<Guid, (string Role, DateTimeOffset Until, SetupView View)> _views = new();

    /// <summary>Forgets the cached view of one person (null: of everybody, for a change of an App state).</summary>
    public void Forget(Guid? person)
    {
        if (person is { } id) _views.TryRemove(id, out _); else _views.Clear();
    }

    /// <summary>A page that finds the view run out refills it, and the trips of the refill are told apart (<see cref="RequestScope.Refill"/>): the page's budget counts the page's own trips, the same on every run, not the one visit in thirty seconds that pays for all.</summary>
    private async ValueTask<SetupView> CachedViewAsync(RequestScope scope, Caller caller, CancellationToken ct)
    {
        if (_views.TryGetValue(caller.UserId, out var hit) && hit.Role == caller.Role && time.GetUtcNow() < hit.Until) return hit.View;
        SetupView view;
        var before = RequestDb.Enter(scope.Refill);
        try { view = await ViewAsync(scope.Allows, caller, ct); }
        finally { RequestDb.Enter(before); }
        _views[caller.UserId] = (caller.Role, time.GetUtcNow() + ViewCacheFor, view);
        return view;
    }

    /// <summary>How long a check (Applies and Done of one step) may take (a slower one counts as not done and as not applying, so a hanging check never holds a page).</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(2);

    private IReadOnlyList<SetupStep> Declared(SetupScope scope) => [.. Steps.Where(s => s.Scope == scope)];

    private async ValueTask<SetupState> ReadAsync(SetupScope scope, Caller caller, CancellationToken ct)
    {
        var json = scope == SetupScope.App
            ? (await store.GetInstanceAsync(ct)).GetValueOrDefault(SetupPlan.SettingKey)
            : (await store.GetAllAsync(caller.UserId, ct)).GetValueOrDefault(SetupPlan.SettingKey);
        return SetupPlan.Parse(json, Declared(scope));
    }

    /// <summary>
    /// Reads the state of one scope, lets <paramref name="change"/> make the new one and writes it, one at a time in this process, so two people who press at once do not lose each other's skip or hide. A null from <paramref name="change"/> writes nothing.
    /// Returns what was written, or null when the change refused.
    /// </summary>
    public async ValueTask<SetupState?> UpdateAsync(SetupScope scope, Caller caller, Func<SetupState, SetupState?> change, CancellationToken ct)
    {
        var gate = scope == SetupScope.App ? _appLock : _personLock;
        await gate.WaitAsync(ct);
        try
        {
            var next = change(await ReadAsync(scope, caller, ct));
            if (next is null) return null;
            if (scope == SetupScope.App) await store.SetInstanceAsync(SetupPlan.SettingKey, SetupPlan.ToJson(next), ct);
            else await store.SetAsync(caller.UserId, SetupPlan.SettingKey, SetupPlan.ToJson(next), ct);
            Forget(scope == SetupScope.App ? null : caller.UserId);
            return next;
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// The view of one person: their candidate steps by permission, the live questions <see cref="SetupStep.Applies"/> and the live checks, all at the same moment, each with its own scope and at most <see cref="CheckTimeout"/>.
    /// With <paramref name="only"/> just that step is asked (a press asks no other check); the others count as applying and not done.
    /// </summary>
    public async ValueTask<SetupView> ViewAsync(Func<string, bool> allows, Caller caller, CancellationToken ct, string? only = null)
    {
        var candidates = SetupPlan.ForViewer(Steps, allows(BasePermissions.Settings), allows);
        if (candidates.Count == 0) return new SetupView([], new HashSet<string>(), []) { Any = false };
        var states = new Dictionary<SetupScope, SetupState>();
        foreach (var scope in candidates.Select(s => s.Scope).Distinct()) states[scope] = await ReadAsync(scope, caller, ct);
        var asked = await Task.WhenAll(candidates.Select(step => only is not null && step.Key != only ? Task.FromResult((true, false)) : CheckAsync(step, step.Scope == SetupScope.Person ? caller : null, ct)));
        var notApplying = candidates.Where((_, i) => !asked[i].Item1).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var steps = SetupPlan.ForViewer(candidates, allows(BasePermissions.Settings), allows, notApplying);
        var done = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < candidates.Count; i++)
            if (!notApplying.Contains(candidates[i].Key) && SetupPlan.IsDone(candidates[i], asked[i].Item2, states[candidates[i].Scope])) done.Add(candidates[i].Key);
        var parts = states.Select(kv => new SetupPart(kv.Key, [.. steps.Where(s => s.Scope == kv.Key)], kv.Value)).Where(p => p.Steps.Count > 0).ToList();
        return new SetupView(steps, done, parts) { Any = true, Admin = allows(BasePermissions.Settings) };
    }

    private sealed class Probe(bool applies) { public volatile bool Applies = applies; }

    private async Task<(bool Applies, bool Done)> CheckAsync(SetupStep step, Caller? person, CancellationToken ct)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CheckTimeout);
        var probe = new Probe(step.Applies is null);
        var work = RunCheckAsync(step, person, limit.Token, probe);
        try
        {
            var result = await work.WaitAsync(CheckTimeout, ct);
            limit.Dispose();
            return result;
        }
        catch (Exception e) when (e is TimeoutException || (e is OperationCanceledException && ct.IsCancellationRequested))
        {
            // the check goes on in the background until it ends (it is asked to stop); its scope is disposed and its exception seen only then
            limit.Cancel();
            _ = work.ContinueWith(t => { _ = t.Exception; limit.Dispose(); }, TaskScheduler.Default);
            if (e is TimeoutException)
            {
                log.LogWarning("Setup step {Step}: the check was too slow; it counts as not done (and as not applying when it was the Applies question).", step.Key);
                return (probe.Applies, false);
            }
            throw;
        }
    }

    private async Task<(bool Applies, bool Done)> RunCheckAsync(SetupStep step, Caller? person, CancellationToken token, Probe probe)
    {
        try
        {
            await using var call = new SetupCall(root, token, person);
            if (step.Applies is { } asks)
            {
                probe.Applies = false;
                probe.Applies = await asks(call);
                if (!probe.Applies) return (false, false);
            }
            return (true, step.Done is { } check && await check(call));
        }
        catch (Exception e)
        {
            log.LogWarning("Setup step {Step}: the check failed ({Type}); it counts as not done (and as not applying when it was the Applies question).", step.Key, e.GetType().Name);
            return (probe.Applies, false);
        }
    }

    /// <summary>Marks the scopes of the view as begun ("Weiter" and the banner work from here on). Returns whether anything was written.</summary>
    public async ValueTask<bool> StartAsync(SetupView view, Caller caller, CancellationToken ct)
    {
        var wrote = false;
        foreach (var part in view.Parts.Where(p => !p.State.Started))
        {
            await UpdateAsync(part.Scope, caller, st => st with { Started = true }, ct);
            wrote = true;
        }
        return wrote;
    }

    /// <summary>Puts a step off. Null when the step is not the viewer's or may not be skipped.</summary>
    public async ValueTask<SetupState?> SkipAsync(SetupView view, Caller caller, string? key, CancellationToken ct)
    {
        var step = view.Steps.FirstOrDefault(s => s.Key == key);
        return step is null ? null : await UpdateAsync(step.Scope, caller, st => SetupPlan.Skip(Declared(step.Scope), st, key), ct);
    }

    /// <summary>Confirms a step without a check (the press is the work); true for it. For a step with a check false, and nothing is written.</summary>
    public async ValueTask<bool> ConfirmAsync(SetupStep step, Caller caller, CancellationToken ct) =>
        await UpdateAsync(step.Scope, caller, st => SetupPlan.Confirm(Declared(step.Scope), st, step.Key), ct) is not null;

    /// <summary>Hides the banner for the steps the viewer sees now, in every scope they have.</summary>
    public async ValueTask HideAsync(SetupView view, Caller caller, CancellationToken ct)
    {
        foreach (var part in view.Parts) await UpdateAsync(part.Scope, caller, st => st.Hide(part.Steps), ct);
    }

    public async ValueTask<string?> FirstVisitAsync(RequestScope scope, Caller caller, CancellationToken ct)
    {
        if (Steps.Count == 0 || caller.UserId == Guid.Empty) return null;
        try
        {
            var view = await CachedViewAsync(scope, caller, ct);       // asked at most every 30 seconds per person, so a visit of the home costs nothing once everything is begun
            var fresh = view.Parts.Where(p => !p.State.Started && !p.State.Dismissed).ToList();
            if (fresh.Count == 0) return null;
            foreach (var part in fresh) await UpdateAsync(part.Scope, caller, st => st.Started || st.Dismissed ? null : st with { Started = true }, ct);
            return SetupFrame.Address;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log.LogWarning("Setup: the first visit could not be marked ({Type}); the home page is shown.", e.GetType().Name);
            return null;
        }
    }

    public async ValueTask<IComponent?> BannerAsync(RequestScope scope, Caller caller, string path, string here, CancellationToken ct, bool stepOnly = false)
    {
        if (Steps.Count == 0 || path.StartsWith(SetupFrame.Address, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var view = await CachedViewAsync(scope, caller, ct);
            if (view.Steps.Count == 0) return null;
            // a page the frame opened (?setup=<key>): the way back and the press that finishes the step, whatever the state of the banner
            if (FromKey(here) is { } key && view.Steps.FirstOrDefault(s => s.Key == key) is { } step)
                return StepBanner(step, view.Number(step).N, view.Number(step).Of);
            if (stepOnly) return null;
            if (!view.Started || view.Hidden || SetupPlan.Finished(view.Steps, view.Done, view.Merged)) return null;
            return Banner(view, here);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log.LogWarning("Setup: the banner could not be made ({Type}); the page is shown without it.", e.GetType().Name);
            return null;
        }
    }

    private static string? FromKey(string here)
    {
        var q = here.IndexOf('?');
        if (q < 0) return null;
        return QueryHelpers.ParseQuery(here[q..]).TryGetValue(SetupFrame.Param, out var v) && v.Count == 1 && v[0] is { } key && SetupFrame.KeyPattern().IsMatch(key) ? key : null;
    }

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static El Banner(SetupView view, string here)
    {
        // the same numbering as the header of the step pages and the door: the number of the step that is open now (decision 803)
        var (n, m) = SetupPlan.Next(view.Steps, view.Done, view.Merged) is { } current ? view.Number(current) : view.Number(view.Steps[^1]);
        return new El(Tag.Div, Notice.Info(
            new Say("guided.banner", ("n", Num(n)), ("m", Num(m))),
            new El(Tag.Div,
                new LinkButton(SetupFrame.Address, "guided.banner_go", ButtonKind.Tonal) { IconName = Ic.Right, Mini = true },
                new Form(SetupFrame.Address, new HiddenField("do", SetupFrame.DismissDo), new HiddenField("back", here), new Button("guided.banner_hide", ButtonKind.Quiet) { })
                { Layout = "" }).Class("cluster"))).Class("setup-banner");
    }

    /// <summary>The head of a page a step opened (decision 803): the same "Step n of m" line and bar as the door steps, then, only when there is something to press, "Done, next" and "Skip" (a step without its own form; one with a form has its own "Später").</summary>
    private static El StepBanner(SetupStep step, int n, int m)
    {
        List<IComponent> parts = [new StepHeader(n, m, new SetupWords(step.Title))];
        List<IComponent> press = [];
        // the page's own form is the step's "weiter" (SetupStep.HasForm): no second button for the same thing
        if (!step.HasForm) press.Add(new Button("guided.done_next", ButtonKind.Tonal) { Name = "do", Value = DoDone, IconName = Ic.Check });
        // a step with its own form has its own "Später" in its foot row: the quiet row is only for a step without one
        if (step.MaySkip && !step.HasForm) press.Add(new Button("guided.skip", ButtonKind.Quiet) { Name = "do", Value = "skip", IconName = Ic.Clock });
        if (press.Count > 0) parts.Add(new Form(SetupFrame.Address, [new HiddenField("key", step.Key), .. press]) { Layout = "cluster" });
        return new El(Tag.Div, [.. parts]).Class("setup-head");
    }
}

/// <summary>A text an app declared (a <see cref="Localized"/>) in the language of the viewer.</summary>
internal sealed class SetupWords(Base.Core.Localized text, string lead = "") : IComponent
{
    public void Write(ref Html h) => h.Text(lead + text.For(h.Texts.Language));
}
