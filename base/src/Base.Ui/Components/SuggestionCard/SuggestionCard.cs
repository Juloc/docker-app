namespace Base.Ui;

/// <summary>How well a <see cref="Candidate"/> fits what is asked: <c>None</c> shows no tag, <c>Good</c> "Good match", <c>Maybe</c> "Maybe".</summary>
public enum SuggestFit { None, Good, Maybe }

/// <summary>
/// A candidate of a <see cref="SuggestionCard"/>: <paramref name="Id"/> is what the post carries to name it, <paramref name="Title"/> and <paramref name="Sub"/> are words of the data, <paramref name="End"/> an amount or a value
/// the app has formatted (shown as <see cref="Money"/>), <paramref name="Tone"/> its tone, <paramref name="Icon"/> the lead (default a link).
/// </summary>
public readonly record struct Candidate(string Id, string Title, string? Sub = null, string? End = null, string? Icon = null, SuggestFit Fit = SuggestFit.None, MoneyTone Tone = MoneyTone.Plain);

/// <summary>A quiet extra step of a <see cref="SuggestionCard"/> ("Paid in cash"): a post of its own to <paramref name="Action"/>, its own hidden <paramref name="Fields"/>, and the token like every post.</summary>
public readonly record struct SuggestExtra(string Action, string LabelKey, (string Name, string Value)[]? Fields = null);

/// <summary>
/// The other app proposes a match for what the page shows (a booking for a receipt): a question line, the best candidate as a highlighted row, under it the main button "Yes, that is it" (a POST with the session's token
/// (SEC-04) and the app's hidden values, plus <see cref="CandidateField"/> naming the candidate), "Find another" (a link to the app's pick dialog, <see cref="SearchHref"/>) and an optional quiet extra step; further
/// candidates are rows with a small "This one" button that posts the same way for that candidate. States: no candidate (a sentence and the search link, no button), and the other app not connected
/// (<see cref="Connected"/> false: a muted sentence, nothing to press). Works without script. The question and the texts of the buttons are the app's words when it passes keys; the base has neutral ones (<c>suggest.*</c>).
/// </summary>
public sealed class SuggestionCard(string questionKey, string postAction) : IComponent
{
    /// <summary>The best candidate, null for none.</summary>
    public Candidate? Best { get; init; }

    /// <summary>More candidates, each with its own small button.</summary>
    public IReadOnlyList<Candidate> Others { get; init; } = [];

    /// <summary>The name that carries the id of the chosen candidate in the post (default <c>candidate</c>).</summary>
    public string CandidateField { get; init; } = "candidate";

    /// <summary>Hidden values every post of the card carries (which receipt, where to go back to).</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The address of the app's pick dialog; null writes no search link. With script it opens as a dialog (<see cref="LinkButton.Dialog"/>).</summary>
    public string? SearchHref { get; init; }

    /// <summary>An optional quiet extra step beside the buttons.</summary>
    public SuggestExtra? Extra { get; init; }

    /// <summary>False when the other app is not connected: the card says so in a muted sentence and writes no button, no form and no link.</summary>
    public bool Connected { get; init; } = true;

    /// <summary>Text keys of the main button, the search link and the "none" sentence, for an app whose subject has better words.</summary>
    public string YesKey { get; init; } = "suggest.yes";
    public string SearchKey { get; init; } = "suggest.search";
    public string NoneKey { get; init; } = "suggest.none";
    public string NotConnectedKey { get; init; } = "suggest.not_connected";
    public string PickKey { get; init; } = "suggest.pick";

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("sugg"u8);
        if (!Connected)
        {
            h.Open(Tag.P); h.Class("muted"u8); h.T(NotConnectedKey); h.Close(Tag.P);
            h.Close(Tag.Div);
            return;
        }
        if (Best is not { } best)
        {
            h.Open(Tag.P); h.Class("muted"u8); h.T(NoneKey); h.Close(Tag.P);
            if (SearchHref is not null) { h.Open(Tag.Div); h.Class("cluster"u8); WriteSearch(ref h); h.Close(Tag.Div); }
            h.Close(Tag.Div);
            return;
        }
        h.Open(Tag.P); h.Class("muted"u8); h.T(questionKey); h.Close(Tag.P);
        WriteRow(ref h, best, true);
        h.Open(Tag.Div); h.Class("cluster"u8);
        new PostButton(postAction, YesKey) { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Check, Fields = WithCandidate(best.Id) }.Write(ref h);
        if (SearchHref is not null) WriteSearch(ref h);
        if (Extra is { } extra) new PostButton(extra.Action, extra.LabelKey) { Kind = ButtonKind.Quiet, Mini = false, Fields = extra.Fields ?? [] }.Write(ref h);
        h.Close(Tag.Div);
        foreach (var other in Others) WriteRow(ref h, other, false);
        h.Close(Tag.Div);
    }

    private (string Name, string Value)[] WithCandidate(string id)
    {
        var all = new (string Name, string Value)[Fields.Length + 1];
        Fields.CopyTo(all, 0);
        all[^1] = (CandidateField, id);
        return all;
    }

    private void WriteSearch(ref Html h) => new LinkButton(SearchHref!, SearchKey, ButtonKind.Tonal) { Dialog = true }.Write(ref h);

    private void WriteRow(ref Html h, in Candidate c, bool best)
    {
        h.Open(Tag.Div); h.Class("sugg-row"u8); if (best) h.Class("best"u8);
        h.Open(Tag.Span); h.Class("dot"u8); Icon.WriteSmall(ref h, c.Icon ?? Ic.Link); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); h.Text(c.Title); h.Close(Tag.Span);
        if (c.Sub is not null) { h.Open(Tag.Span); h.Class("rm"u8); h.Text(c.Sub); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sugg-end"u8);
        if (c.End is not null) Money.Write(ref h, c.End, c.Tone);
        if (c.Fit == SuggestFit.Good) new Badge("suggest.fit_good", BadgeKind.Ok) { Fixed = true }.Write(ref h);
        else if (c.Fit == SuggestFit.Maybe) new Badge("suggest.fit_maybe", BadgeKind.Neutral) { Fixed = true }.Write(ref h);
        if (!best) new PostButton(postAction, PickKey) { Kind = ButtonKind.Tonal, Mini = true, Fields = WithCandidate(c.Id) }.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
