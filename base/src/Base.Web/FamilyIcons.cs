namespace Base.Web;

/// <summary>
/// The family's 3D pictures for an app's own entries (decision 843): the address of the picture <paramref name="name"/> on THIS server, for
/// <c>AppEntry.ImageHref</c> (a hub's places such as Settings and Store); none when this server has no such picture, so the entry keeps its symbol.
/// </summary>
public static class FamilyIcons
{
    /// <summary>The address of the family picture, or none.</summary>
    public static string? Path(string name) => AppIcons.FamilyPath(name);
}
