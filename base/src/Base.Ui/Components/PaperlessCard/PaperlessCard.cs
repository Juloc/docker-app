using System.Globalization;

namespace Base.Ui;

/// <summary>A document the reader gave up on, as the card shows it: its title and the code of why (its words are <c>err.&lt;code&gt;</c>).</summary>
public sealed record PaperlessFailureLine(long DocumentId, string Title, string Code);

/// <summary>
/// The card of one search of the optional Paperless reader (decision 916, <c>Base.Paperless</c>): a lead, "Paperless", one line of what it fetches, the switch, the last fetch with what it took, how many of how many, and a warning with
/// the failures in words. Not connected: a sentence and the way to connect. It holds only values, so an app (or the catalogue) makes it from the state it read.
/// The switch is a submit button (<c>role="switch"</c>) of its own form, so it works without script: it posts <c>kind</c> and <c>enabled</c> (<c>1</c> or <c>0</c>) to <see cref="SwitchAction"/>.
/// </summary>
public sealed class PaperlessCard(string kind, string whatKey) : IComponent
{
    /// <summary>Whether an administrator set the address of a Paperless.</summary>
    public bool AddressSet { get; init; } = true;

    public bool Connected { get; init; }

    /// <summary>The address changed since the token was saved: the token has to be entered again.</summary>
    public bool TokenNeeded { get; init; }

    public bool Enabled { get; init; }
    public int IntervalMinutes { get; init; } = 60;
    public DateTimeOffset? LastRunAt { get; init; }
    public int LastNew { get; init; }
    public int Seen { get; init; }
    public int Taken { get; init; }

    /// <summary>A run is going on: the next one shows more.</summary>
    public bool Running { get; init; }

    public string? LastError { get; init; }
    public IReadOnlyList<PaperlessFailureLine> Failures { get; init; } = [];

    /// <summary>Where the switch posts.</summary>
    public required string SwitchAction { get; init; }

    /// <summary>Where "try again" of a failure posts <c>kind</c> and <c>id</c>.</summary>
    public required string RetryAction { get; init; }

    /// <summary>The page with the connect form.</summary>
    public required string ConnectHref { get; init; }

    public void Write(ref Html h)
    {
        var ready = AddressSet && Connected && !TokenNeeded;
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Set(Attr.Id, "paperless-" + kind);
        h.Open(Tag.Ul); h.Class("list"u8);
        h.Open(Tag.Li); h.Open(Tag.Div); h.Class("row"u8);
        new Lead(Ic.Archive).Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.H2); h.Class("rn"u8); h.T("paperless.name"); h.Close(Tag.H2);
        h.Open(Tag.Span); h.Class("rm"u8); Line(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);
        if (ready) Switch(ref h);
        h.Close(Tag.Div); h.Close(Tag.Li);
        h.Close(Tag.Ul);

        if (!ready)
        {
            h.Open(Tag.P);
            h.T(!AddressSet ? "paperless.card.no_address" : TokenNeeded ? "paperless.card.token_needed" : "paperless.card.not_connected");
            h.Close(Tag.P);
            if (AddressSet)
            {
                h.Open(Tag.Div); h.Class("form-actions"u8);
                new LinkButton(ConnectHref, "paperless.card.connect", ButtonKind.Primary) { IconName = Ic.Link }.Write(ref h);
                h.Close(Tag.Div);
            }
        }
        else
        {
            Facts(ref h);
            Warning(ref h);
        }
        h.Close(Tag.Section);
    }

    private void Line(ref Html h)
    {
        var what = h.Plain(whatKey);
        var minutes = IntervalMinutes;
        if (minutes == 60) h.T("paperless.card.line_hour", "what", what);
        else if (minutes % 60 == 0) h.T("paperless.card.line_hours", ("what", what), ("n", (minutes / 60).ToString(CultureInfo.InvariantCulture)));
        else h.T("paperless.card.line_minutes", ("what", what), ("n", minutes.ToString(CultureInfo.InvariantCulture)));
    }

    private void Switch(ref Html h)
    {
        Form.Begin(ref h, SwitchAction, "");
        Hidden(ref h, "kind", kind);
        h.Open(Tag.Button); h.Class("switch"u8); h.Class("t-switch"u8); h.Class("t-switch-btn"u8);
        h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "enabled"); h.Set(Attr.Value, Enabled ? "0" : "1"); h.Set(Attr.Role, "switch"); h.Set(Attr.AriaChecked, Enabled ? "true" : "false");
        h.AttrT(Attr.AriaLabel, "paperless.card.switch");
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }

    private void Facts(ref Html h)
    {
        h.Open(Tag.Dl); h.Class("facts"u8);
        h.Open(Tag.Dt); h.T("paperless.card.last"); h.Close(Tag.Dt);
        h.Open(Tag.Dd);
        if (LastRunAt is not { } at) h.T(Running ? "paperless.card.running" : "paperless.card.never");
        else
        {
            var key = "paperless.card.last_new";
            if (LastNew == 0) key = "paperless.card.last_none";
            if (LastNew == 1) key = "paperless.card.last_one";
            h.T(key, ("when", h.When(at)), ("n", LastNew.ToString(CultureInfo.InvariantCulture)));
        }
        h.Close(Tag.Dd);
        h.Open(Tag.Dt); h.T("paperless.card.have"); h.Close(Tag.Dt);
        h.Open(Tag.Dd); h.T("paperless.card.of", ("have", Taken.ToString(CultureInfo.InvariantCulture)), ("total", Seen.ToString(CultureInfo.InvariantCulture))); h.Close(Tag.Dd);
        h.Close(Tag.Dl);
    }

    private void Warning(ref Html h)
    {
        if (LastError is { } error)
            Notice.Warn(new Words(error)).Write(ref h);
        if (Failures.Count == 0) return;
        h.Open(Tag.Div); h.Class("notice"u8); h.Class("warn"u8); h.Set(Attr.Role, "note");
        Icon.Write(ref h, Ic.Alert);
        h.Open(Tag.Div); h.Class("notice-text"u8);
        h.Open(Tag.B); h.Plural("paperless.card.failed", Failures.Count); h.Close(Tag.B);
        h.Open(Tag.Ul); h.Class("list"u8);
        foreach (var f in Failures)
        {
            h.Open(Tag.Li); h.Open(Tag.Div); h.Class("row"u8); h.Class("wrap"u8);
            h.Open(Tag.Div); h.Class("g"u8);
            h.Open(Tag.Span); h.Class("rn"u8); h.Text(f.Title); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("rm"u8); new Words(f.Code).Write(ref h); h.Close(Tag.Span);
            h.Close(Tag.Div);
            PostButton.Write(ref h, RetryAction, "paperless.card.retry", ButtonKind.Tonal, Ic.Refresh, false, ("kind", kind), ("id", f.DocumentId.ToString(CultureInfo.InvariantCulture)));
            h.Close(Tag.Div); h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    /// <summary>The words of a code; a code without a text says that it did not work.</summary>
    private sealed class Words(string code) : IComponent
    {
        public void Write(ref Html h)
        {
            if (!h.TryT("err." + code)) h.T("err.failed");
        }
    }
}
