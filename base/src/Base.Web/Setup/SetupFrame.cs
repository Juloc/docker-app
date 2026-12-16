using System.Text.RegularExpressions;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// What an app's own page needs of the guided setup (decision 797): the address of the frame, and the two small helpers of a page that a step links to. The frame adds <c>?setup=&lt;key&gt;</c> to the step's link; the page reads it with <see cref="From"/>, keeps it in the address of its form
/// and, when its own form succeeded, leaves with <see cref="AfterStep"/>, which asks the step's check again and shows the next step.
/// </summary>
public static partial class SetupFrame
{
    public const string Address = "/setup/steps";

    /// <summary>The value of the field "do" that hides the banner (a constant, so the scan of error codes does not mistake it for one).</summary>
    public const string DismissDo = "dismiss";

    /// <summary>The name of the address part that says "this page was opened from step so-and-so".</summary>
    public const string Param = "setup";

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    internal static partial Regex KeyPattern();

    /// <summary>The key of the step this page was opened from (<c>?setup=</c>), or null when it was opened any other way. Only a well-formed key comes back.</summary>
    public static string? From(PageContext c) => c.Query(Param) is { } key && KeyPattern().IsMatch(key) ? key : null;

    /// <summary>The name of the address part that shows the frame's own page (the list and the card of the current step) instead of leading on to the step's page (<c>?overview=1</c>).</summary>
    public const string Overview = "overview";

    /// <summary>The address to redirect to after the page's own form succeeded: the frame asks the step's check again and leads straight to the page of the next open step (the same step again when it is still not done), or shows the end page when none is left.</summary>
    public static string AfterStep(string key) => $"{Address}?after={Uri.EscapeDataString(key)}";

    /// <summary>The link of a step with <c>setup=&lt;key&gt;</c> added, as the frame opens it.</summary>
    internal static string OpenLink(SetupStep step)
    {
        var hash = step.Link.IndexOf('#');
        var main = hash >= 0 ? step.Link[..hash] : step.Link;
        return main + (main.Contains('?') ? '&' : '?') + Param + "=" + Uri.EscapeDataString(step.Key) + (hash >= 0 ? step.Link[hash..] : "");
    }
}
