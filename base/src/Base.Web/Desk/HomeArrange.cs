namespace Base.Web.Desk;

/// <summary>
/// The arrangement of a phone's home screen (decision 469): where an app goes when the person drops it on the favourites (<c>home</c>), in the dock (<c>dock</c>), or on the remove target (<c>off-home</c> takes it
/// from the favourites only, <c>off-dock</c> from the dock only; an app is never uninstalled). Pure: the lists in, the lists out, so the service only stores what this returns. The place is an index into the list the person SAW with the app
/// itself left out (<c>shown</c>); a desk that has not been arranged yet (<paramref name="arranged"/> false) and has an empty list takes over what was shown (a new desk shows every app, and the first four in the dock), so the first arrangement makes the shown apps the favourites; after it an empty list stays empty. The favourites hold up to <see cref="DeskRules.MaxFavourites"/> apps (200), so a first arrangement keeps every shown app of any real desk.
/// </summary>
public static class HomeArrange
{
    /// <summary>The apps the dock holds (the phone's dock has four places).</summary>
    public const int DockSize = 4;

    public static readonly string[] Targets = ["home", "dock", "off-home", "off-dock"];

    public static (List<string> Favourites, List<string> Pinned) Apply(IReadOnlyList<string> favourites, IReadOnlyList<string> pinned, bool arranged, IReadOnlyList<string> shownHome, IReadOnlyList<string> shownDock, string app, string to, int at)
    {
        var fav = (favourites.Count == 0 && !arranged ? shownHome : favourites).Distinct().Take(DeskRules.MaxFavourites).ToList();
        var pins = (pinned.Count == 0 && !arranged ? shownDock.Take(DockSize) : pinned).Distinct().ToList();
        var wasAt = fav.IndexOf(app);
        switch (to)
        {
            case "off-home": fav.Remove(app); break;
            case "off-dock": pins.Remove(app); break;
            case "home":
                fav.Remove(app); pins.Remove(app);
                Insert(fav, shownHome.Where(a => a != app).ToList(), app, at);
                break;
            case "dock":
                fav.Remove(app); pins.Remove(app);
                var anchors = shownDock.Where(a => a != app).ToList();
                if (pins.Count >= DockSize)
                {
                    // a full dock: the app takes the place of the one under the finger, which goes to the home screen where the app was
                    var under = anchors.Count == 0 ? pins[^1] : anchors[Math.Clamp(at, 0, anchors.Count - 1)];
                    var slot = pins.IndexOf(under);
                    if (slot < 0) slot = pins.Count - 1;
                    var displaced = pins[slot];
                    pins[slot] = app;
                    if (!fav.Contains(displaced)) fav.Insert(wasAt < 0 || wasAt > fav.Count ? fav.Count : wasAt, displaced);
                }
                else Insert(pins, anchors, app, at);
                break;
        }
        return (fav.Take(DeskRules.MaxFavourites).ToList(), pins);
    }

    /// <summary>The app goes before the one the person saw at <paramref name="at"/> (an index into <paramref name="shown"/>); past the end, or when that one is not in the stored list, at the end.</summary>
    private static void Insert(List<string> list, List<string> shown, string app, int at)
    {
        var anchor = at >= 0 && at < shown.Count ? list.IndexOf(shown[at]) : -1;
        list.Insert(anchor < 0 ? list.Count : anchor, app);
    }
}
