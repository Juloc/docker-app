using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>A person of the hub as an app knows them: the id in the app and the hub's <c>sub</c> that names them there.</summary>
public sealed record HubPerson(Guid UserId, string Sub);

/// <summary>
/// The public read of the link between a person and the hub (decision 579): which <c>sub</c> the central sign-in gave a person of this app, and which active people have one. An app that is the hub's own client (JulOS) needs it to name a person in
/// a statement or in a message to the hub; it kept a copy of the SQL before. An administrative or system read, not a person's own: <see cref="UserStore.FindByHubSubAsync"/> is the way in (sub to person), this is the way out (person to sub), and neither asks
/// for a caller. A page or a service that shows it to a person asks for <see cref="BasePermissions.People"/> (area admin) first, as the other reads of the people do; a background job of the app is the system and needs none. Only a person who is
/// <see cref="PersonState.Active"/> is answered: a blocked, invited or registering person is none, so a statement is never made for them. The sub is no secret between the app and the hub, but it is a stable identifier of a person: it goes nowhere else.
/// </summary>
public sealed class HubPeople(NpgsqlDataSource db)
{
    /// <summary>The <c>sub</c> of an active person of the hub; null when the person does not exist, is not active or signs in locally (has no sub).</summary>
    public Task<string?> SubOfAsync(Guid userId, CancellationToken ct = default) =>
        db.FirstAsync($"select hub_sub from users u where id = $1 and state = $2 and hub_ended_at is null and hub_sub is not null and {UserStore.AtThisHubSql}", static r => r.GetString(0), ct, userId, PersonState.Active);

    /// <summary>Every active person that has a <c>sub</c>, by name (a stable order); people who sign in locally are not in it.</summary>
    public async Task<IReadOnlyList<HubPerson>> ActiveAsync(CancellationToken ct = default) =>
        await db.QueryAsync($"select id, hub_sub from users u where state = $1 and hub_ended_at is null and hub_sub is not null and {UserStore.AtThisHubSql} order by lower(name), id", static r => new HubPerson(r.GetGuid(0), r.GetString(1)), ct, PersonState.Active);
}
