namespace Base.Web;

/// <summary>
/// One Google API the base knows (decision 1058): its host name in the console (<paramref name="Id"/>), the text key of its name in words and the addresses it is asked at. Only <see cref="GoogleApis"/> makes one, so the fixed list is all there is.
/// </summary>
public sealed class GoogleApi
{
    internal GoogleApi(string id, string nameKey, params (string Host, string PathStart)[] places) => (Id, NameKey, Places) = (id, nameKey, places);

    /// <summary>The API as Google's console names it, <c>drive.googleapis.com</c>.</summary>
    public string Id { get; }

    /// <summary>The text key of its name in words (<c>google.api.drive</c>).</summary>
    public string NameKey { get; }

    /// <summary>Where a request of this API goes: host and the start of the path.</summary>
    public IReadOnlyList<(string Host, string PathStart)> Places { get; }

    public override string ToString() => Id;
}

/// <summary>
/// The Google APIs the base knows, one place for the guide page, the grant and the message "it is still turned off" (decision 1058). Which API a request is for is told by its ADDRESS, never by what Google answers.
/// </summary>
public static class GoogleApis
{
    public static GoogleApi Calendar { get; } = new("calendar-json.googleapis.com", "google.api.calendar", ("www.googleapis.com", "/calendar/"), ("www.googleapis.com", "/batch/calendar/"));

    public static GoogleApi Tasks { get; } = new("tasks.googleapis.com", "google.api.tasks", ("tasks.googleapis.com", "/"), ("www.googleapis.com", "/tasks/"), ("www.googleapis.com", "/batch/tasks/"));

    public static GoogleApi Drive { get; } = new("drive.googleapis.com", "google.api.drive", ("www.googleapis.com", "/drive/"), ("www.googleapis.com", "/upload/drive/"), ("www.googleapis.com", "/resumable/upload/drive/"), ("www.googleapis.com", "/batch/drive/"), ("drive.googleapis.com", "/"));

    public static IReadOnlyList<GoogleApi> All { get; } = [Calendar, Tasks, Drive];

    private const string ScopePrefix = "https://www.googleapis.com/auth/";

    /// <summary>The APIs of these scopes, in the order of the scopes (<c>…/auth/tasks*</c>, <c>…/auth/calendar*</c>, <c>…/auth/drive*</c>); a scope the base does not know adds nothing.</summary>
    public static IReadOnlyList<GoogleApi> Of(IEnumerable<string> scopes) =>
        [.. scopes.Where(s => s.StartsWith(ScopePrefix, StringComparison.Ordinal)).Select(s => s[ScopePrefix.Length..])
            .Select(name => name.StartsWith("tasks", StringComparison.Ordinal) ? Tasks : name.StartsWith("calendar", StringComparison.Ordinal) ? Calendar : name.StartsWith("drive", StringComparison.Ordinal) ? Drive : null)
            .OfType<GoogleApi>().Distinct()];

    /// <summary>The known API with this id, or null.</summary>
    public static GoogleApi? Find(string? id) => All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));

    /// <summary>The API a request to this address is for (https, the host and the start of the path), or null.</summary>
    public static GoogleApi? At(Uri? address) =>
        address is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true } ? null
        : All.FirstOrDefault(a => a.Places.Any(p => string.Equals(address.Host, p.Host, StringComparison.OrdinalIgnoreCase) && address.AbsolutePath.StartsWith(p.PathStart, StringComparison.Ordinal)));

    /// <summary>
    /// The page of Google's console that turns this API on: a fixed address with the id from the fixed list, and the project only when it is 1 to 20 ASCII digits (anything else is left out).
    /// </summary>
    public static string EnableUrl(GoogleApi api, string? projectNumber = null) => LibraryUrl(api.Id) + (IsProjectNumber(projectNumber) ? "?project=" + projectNumber : "");

    internal static bool IsProjectNumber(string? value) => value is { Length: >= 1 and <= 20 } && value.All(char.IsAsciiDigit);

    /// <summary>The library page of any API id (an app may name one the base does not know on the guide page).</summary>
    internal static string LibraryUrl(string id) => "https://console.cloud.google.com/apis/library/" + Uri.EscapeDataString(id);
}
