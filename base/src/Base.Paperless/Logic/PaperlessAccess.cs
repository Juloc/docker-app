using Base.Accounts;
using Base.Service;

namespace Base.Paperless;

/// <summary>Whether a person may still be served without a request of their own: active, and their role still holds the permission of the reader.</summary>
internal sealed class PaperlessAccess(UserStore users, Permissions permissions, PaperlessOptions options)
{
    public async Task<bool> MayAsync(Guid person, CancellationToken ct) =>
        await users.FindByIdAsync(person, ct) is { State: PersonState.Active, HubEnded: false, Role: { } role } && permissions.Has(role, options.Permission);
}
