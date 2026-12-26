using Base.Ui;

namespace Base.Paperless;

/// <summary>From the state the app read to the base's parts, and from their posts to the inputs of the services.</summary>
public static class PaperlessViews
{
    /// <summary>The card of one search.</summary>
    public static PaperlessCard Card(PaperlessState state, PaperlessSearchState search, string switchAction, string retryAction, string connectHref) =>
        new(search.Kind, search.TitleKey)
        {
            AddressSet = state.AddressSet, Connected = state.Connected, TokenNeeded = state.TokenNeeded, Enabled = search.Enabled, IntervalMinutes = state.IntervalMinutes,
            LastRunAt = search.LastRunAt, LastNew = search.LastNew, Seen = search.Seen, Taken = search.Taken, Running = search.Running, LastError = search.LastError,
            Failures = [.. search.Failures.Select(f => new PaperlessFailureLine(f.DocumentId, f.Title, f.Code))],
            SwitchAction = switchAction, RetryAction = retryAction, ConnectHref = connectHref,
        };

    /// <summary>What a preview found, for <see cref="PaperlessSearchForm.Preview"/>.</summary>
    public static IReadOnlyList<PaperlessFindLine> Lines(PaperlessPreview preview) => [.. preview.Items.Select(i => new PaperlessFindLine(i.Type, i.Title, i.Created, i.AlreadyHere))];

    /// <summary>The post of the card's switch or of the search form; a field that is not in it keeps what is saved.</summary>
    public static SavePaperlessSearchInput Search(FormData form) =>
        new(form.Get("kind"), form.Get("enabled") == "1", form.GetAll("pattern").Count > 0 ? form.Get("pattern") : null, form.GetAll("text").Count > 0 ? form.Get("text") : null);

    /// <summary>The post of the card's "try again".</summary>
    public static RetryPaperlessInput Retry(FormData form) => new(form.Get("kind"), long.TryParse(form.Get("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0);
}
