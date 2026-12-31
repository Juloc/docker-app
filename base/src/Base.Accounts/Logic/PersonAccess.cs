using System.Text.RegularExpressions;

namespace Base.Accounts;

/// <summary>
/// The one condition "this person's access holds" (AUTH-14) for a statement: the account is <see cref="PersonState.Active"/> in the app AND the hub has not ended their access (<c>users.hub_ended_at</c>). Either half alone is not the
/// question: a person the hub took the access from stays <c>active</c> in the app. Every statement of the base and of an app that reaches a person or their things asks it through here; an app's rule check finds the ones that ask only the state.
/// In C# the same question is <see cref="UserRow.AccessHolds"/>. The names are code of the caller, never input.
/// </summary>
public static partial class PersonAccess
{
    /// <summary>For a statement that reads the table <c>users</c>: <paramref name="users"/> is its alias there (or <c>users</c>). Gives <c>u.state = 'active' and u.hub_ended_at is null</c>.</summary>
    public static string Holds(string users) => Name().IsMatch(users)
        ? $"{users}.state = '{PersonState.Active}' and {users}.hub_ended_at is null"
        : throw new ArgumentException("The alias of the table users.", nameof(users));

    /// <summary>
    /// For a statement without the table <c>users</c>: whether the access of the person named by <paramref name="person"/> holds. A column is written with its table (<c>mail_account.owner_id</c>): alone, it could mean a column of
    /// <c>users</c> itself and the condition would hold for everybody. A parameter (<c>$1</c>) works too.
    /// </summary>
    public static string HoldsFor(string person) => Person().IsMatch(person)
        ? $"exists (select 1 from users holder where holder.id = {person} and {Holds("holder")})"
        : throw new ArgumentException("A column with its table, or a parameter.", nameof(person));

    [GeneratedRegex(@"^[A-Za-z_]\w*\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^(\$[1-9]\d*|[A-Za-z_]\w*\.[A-Za-z_]\w*)\z")]
    private static partial Regex Person();
}
