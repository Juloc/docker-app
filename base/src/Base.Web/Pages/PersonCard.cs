using Base.Ui;

namespace Base.Web;

/// <summary>
/// An app's card on base's person page <c>/people/{id}</c> (decision 866): what the app keeps about this person (a media app: the request rule, blocked media types) shows beside base's own facts, so the administrator finds a person in ONE place and
/// the app needs no list of people of its own. Register it with <c>services.AddSingleton&lt;IPersonCard, MyCard&gt;()</c> (or scoped, when it needs scoped services); the cards show below base's card, in the order they were registered. The page asks
/// <see cref="BasePermissions.People"/> before any card is loaded; a card that edits links to a page of the app (with its own permission), it posts nothing on base's page. A card that throws is left out and logged, so base's own actions on the person (block, delete)
/// stay reachable when an app fails.
/// </summary>
public interface IPersonCard
{
    /// <summary>Loads the card while the page loads (the page's context: the administrator who looks, the cancellation). Null shows nothing for this person (an app that keeps nothing about them).</summary>
    ValueTask<IComponent?> LoadAsync(PageContext c, Guid personId);
}
