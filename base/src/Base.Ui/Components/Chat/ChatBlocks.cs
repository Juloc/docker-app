namespace Base.Ui;

/// <summary>One figure inside an answer: a sign, the figure large and a line of words, one row high. With <see cref="Href"/> the row is one link to where the figure comes from.</summary>
public sealed class ChatFigure(string icon, string figure, string words) : IComponent
{
    /// <summary>A path of this server or an https address.</summary>
    public string? Href { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chat-block"u8); h.Class("chat-figure"u8);
        if (Href is not null) { h.Open(Tag.A); h.Class("chat-figure-row"u8); h.Set(Attr.Href, Href); }
        else { h.Open(Tag.Div); h.Class("chat-figure-row"u8); }
        h.Open(Tag.Span); h.Class("chat-sign"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, icon); h.Close(Tag.Span);
        h.Open(Tag.Strong); h.Text(figure); h.Close(Tag.Strong);
        h.Open(Tag.Span); h.Class("chat-figure-words"u8); h.Text(words); h.Close(Tag.Span);
        h.Close(Href is null ? Tag.Div : Tag.A);
        h.Close(Tag.Div);
    }
}

/// <summary>A few rows inside an answer (the base's <see cref="ListRow"/>, so a thing looks the same as everywhere): at most <see cref="Shown"/> are seen, the rest fold open in place without script.</summary>
public sealed class ChatRows(params ListRow[] rows) : IComponent
{
    public const int Shown = 3;

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chat-block"u8); h.Class("chat-rows"u8);
        new RowList(rows.Length > Shown ? rows[..Shown] : rows).Write(ref h);
        if (rows.Length > Shown)
        {
            h.Open(Tag.Details); h.Class("chat-more"u8);
            h.Open(Tag.Summary); h.T("chatpart.more", ("n", rows.Length - Shown)); Icon.WriteSmall(ref h, Ic.Down); h.Close(Tag.Summary);
            new RowList(rows[Shown..]).Write(ref h);
            h.Close(Tag.Details);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The base's <see cref="Chart"/> at the size of an answer: the plot is 100 to 140 px high, no head. The id is unique on the page.</summary>
public sealed class ChatChart(string id, IReadOnlyList<ChartSeries> series, IReadOnlyList<ChartPoint> points) : IComponent
{
    public const int MaxHeight = 140;

    public ChartKind Kind { get; init; } = ChartKind.Bars;

    /// <summary>The plot's height: a multiple of 10 from 100 to <see cref="MaxHeight"/>.</summary>
    public int Height { get; init; } = 120;

    public Func<double, string>? Format { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chat-block"u8); h.Class("chat-chart"u8);
        new Chart(id, series, points) { Kind = Kind, Height = Math.Min(Height, MaxHeight), Format = Format }.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>A quiet link to where an answer comes from: a path of this server, or an <c>https</c> address (which opens apart).</summary>
public sealed class ChatSource(string words, string href) : IComponent
{
    public void Write(ref Html h)
    {
        var away = ChatMarkdown.SafeUrl(href);
        if (!away && !Base.Service.RequestChecks.IsLocalPath(href)) throw new ArgumentException("A source is a path of this server or an https address.", nameof(href));
        h.Open(Tag.Div); h.Class("chat-block"u8); h.Class("chat-source"u8);
        h.Open(Tag.A); h.Set(Attr.Href, href); if (away) h.NewTab();
        Icon.WriteSmall(ref h, away ? Ic.External : Ic.Link); h.Open(Tag.Span); h.Text(words); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Close(Tag.Div);
    }
}

/// <summary>Where a step of an answer stands (a tool that runs, waits for a yes, is done or failed).</summary>
public enum ChatStepState { Running, Waiting, Done, Failed }

/// <summary>A step of an answer as one quiet line, in the app's words ("Looks up your bookings"), never a tool's technical name.</summary>
public sealed class ChatStep(string words, ChatStepState state = ChatStepState.Done) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chat-step"u8); h.Class(state switch { ChatStepState.Running => "st-run"u8, ChatStepState.Waiting => "st-wait"u8, ChatStepState.Failed => "st-bad"u8, _ => "st-ok"u8 });
        Icon.WriteSmall(ref h, state switch { ChatStepState.Done => Ic.Check, ChatStepState.Failed => Ic.Alert, _ => Ic.Clock });
        h.Open(Tag.Span); h.Text(words); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}

/// <summary>A quiet note inside an answer (the tools are off, a write waits for a yes: <see cref="Waits"/>), in the app's words.</summary>
public sealed class ChatNote(string words) : IComponent
{
    public bool Waits { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chat-note"u8); if (Waits) h.Class("waits"u8);
        h.Text(words);
        h.Close(Tag.Div);
    }
}
