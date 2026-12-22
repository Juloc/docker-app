using System.Globalization;
using Base.Core;
using Base.Data;

namespace Base.Web;

/// <summary>
/// The AI inside an order (<see cref="HubAi.InOrder"/>), for a job handler of the app and nowhere else: a call can put the job off (<see cref="JobLaterException"/>, the handler lets it through). The person is the one who started the order.
/// </summary>
public sealed class AiOrderClient
{
    private readonly HubAi _ai;
    private readonly Guid _order;

    internal AiOrderClient(HubAi ai, Guid orderId) => (_ai, _order) = (ai, orderId);

    /// <summary>Asks the AI as <c>HubAi.AskAsync</c> does, counted in the order instead of the day, with up to <see cref="HubAi.OrderTimeout"/> for the answer.</summary>
    public Task<Result<string>> AskAsync(string purpose, string system, string text, IReadOnlyList<AiImage>? images = null, int maxTokens = HubAi.DefaultMaxTokens, CancellationToken ct = default) =>
        _ai.AskInOrderAsync(_order, purpose, system, text, images, maxTokens, ct);

    /// <summary>Orders a picture as <c>HubAi.DrawAsync</c> does, counted in the order instead of the day.</summary>
    public Task<Result<AiPicture>> DrawAsync(string purpose, string prompt, IReadOnlyList<AiImage>? references = null, CancellationToken ct = default) =>
        _ai.DrawInOrderAsync(_order, purpose, prompt, references, ct);
}

public sealed partial class HubAi
{
    /// <summary>How long one text call inside an order may take (a picture: <see cref="DrawTimeout"/>). Settable for tests only.</summary>
    public TimeSpan OrderTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The calls of an order (<see cref="AiOrders.StartAsync"/>), for a job handler. Each takes one of the order's calls before it is made and none of the day's. <c>ai_order_stopped</c> (stopped, finished, expired or unknown) and
    /// <c>ai_order_spent</c> send nothing. When the AI's budget is used up, or it surely made nothing (no connection, or a refusal of a hub that is away or not ready), the call is given back and <see cref="JobLaterException"/> is thrown, at once for
    /// every further call until then (the hub's <c>resetsAt</c>, else an hour; 10 minutes for one that is away). Every other answer counts, also <c>ai_unavailable</c> of a call the AI may have taken (our time limit, a broken connection).
    /// </summary>
    public AiOrderClient InOrder(Guid orderId) => new(this, orderId);

    internal Task<Result<string>> AskInOrderAsync(Guid orderId, string purpose, string system, string text, IReadOnlyList<AiImage>? images, int maxTokens, CancellationToken ct)
    {
        CheckPurpose(purpose);
        return InOrderAsync(orderId, purpose, (user, count) =>
            CallAsync(user, purpose, system ?? "", text ?? "", Math.Clamp(maxTokens, 1, MaxTokens), ct, images is { Count: > 0 } ? images : null, count, OrderTimeout), ct);
    }

    internal Task<Result<AiPicture>> DrawInOrderAsync(Guid orderId, string purpose, string prompt, IReadOnlyList<AiImage>? references, CancellationToken ct)
    {
        CheckPurpose(purpose);
        return InOrderAsync(orderId, purpose, (user, count) => DrawCallAsync(user, purpose, prompt ?? "", references is { Count: > 0 } ? references : null, ct, count), ct);
    }

    /// <summary>How long an order waits when the AI is surely away or not ready, so that a night without it fails no job.</summary>
    private static readonly TimeSpan AwayPause = TimeSpan.FromMinutes(10);

    private async Task<Result<T>> InOrderAsync<T>(Guid orderId, string purpose, Func<Guid, Count, Task<(Result<T> Result, string? HubCode)>> call, CancellationToken ct)
    {
        var order = await FindOrderAsync(orderId, ct);
        if (await OrderRefusalAsync(orderId, order, ct) is { } refused)
        {
            LogCall(purpose, refused, null);
            return refused;
        }
        var taken = false;
        var count = new Count(async token =>
        {
            taken = (await _db.ScalarAsync<int?>(AiOrderStore.TakeSql, token, orderId, _clock.GetUtcNow())) is not null;
            // not taken: stopped or put off meanwhile (another call), else all calls are used
            return taken ? null : await OrderRefusalAsync(orderId, await FindOrderAsync(orderId, token), token) ?? AiCodes.OrderSpentError();
        });
        var (result, hubCode) = await call(order!.UserId, count);
        LogCall(purpose, result.Error, hubCode);
        if (!taken) return result;
        var now = _clock.GetUtcNow();
        DateTimeOffset until;
        if (result.Error?.Code == AiCodes.UsedUp)
            until = result.Error.Fields?.TryGetValue("resetsAt", out var at) == true && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) && t > now ? t : now + TimeSpan.FromHours(1);
        // what only an administrator changes (no files, no pictures for this app) is told to the app instead: waiting would hide it for days
        else if (count.NothingMade && result.Error?.Code == AiCodes.Unavailable) until = now + AwayPause;
        else return result;
        await _db.ExecAsync(AiOrderStore.PostponeSql, CancellationToken.None, orderId, until);      // the call is given back, the order waits
        throw new JobLaterException(until);
    }

    private sealed record OrderRow(Guid UserId, string State, DateTimeOffset? ResumeAt, DateTimeOffset ExpiresAt, bool Allowed);

    private async Task<OrderRow?> FindOrderAsync(Guid orderId, CancellationToken ct) =>
        await _db.FirstAsync(AiOrderStore.FindSql, static r => new OrderRow(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.Time(2), r.Time(3), r.GetBoolean(4)), ct, orderId);

    /// <summary>Why the order takes no call now: null when it does, an error when it is over (an order that may not call any more is stopped here), and the job is put off while the order waits.</summary>
    private async Task<Error?> OrderRefusalAsync(Guid orderId, OrderRow? order, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (order is null || order.State != "running" || order.ExpiresAt <= now) return AiCodes.OrderStoppedError();
        if (!order.Allowed)
        {
            await _db.ExecAsync(AiOrderStore.ForbidSql, ct, orderId);
            return AiCodes.OrderStoppedError();
        }
        if (order.ResumeAt is { } later && later > now) throw new JobLaterException(later);
        return null;
    }
}
