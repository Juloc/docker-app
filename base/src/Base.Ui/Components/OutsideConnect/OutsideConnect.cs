namespace Base.Ui;

/// <summary>
/// A form that leads to the outside provider (Google), in a window of its own where the page cannot go there itself (<c>&lt;b-outwindow&gt;</c>, OutsideConnect.js, decision 1054): in a frame (a provider is never framed) and in an installed app a
/// press opens a window, adds the field <c>window=1</c> and sends the form there; a blocked window becomes <c>target=_blank</c>. That window ends on <see cref="DonePath"/>, which says one fixed word on a channel of this origin; this page then goes to
/// <see cref="Go"/>, an address the server wrote, with that word. In a browser tab and without script the form posts as ever (PAGE-01).
/// </summary>
public sealed class OutsideWindow(string provider, IComponent form) : IComponent
{
    /// <summary>The page a window's flow ends on (<see cref="OutsideWindowDone"/>); with <c>go=1</c> it only sends on to the app's landing page.</summary>
    public const string DonePath = "/outside/window";

    /// <summary>Where a waiting page goes; the script adds <c>&amp;result=&lt;word&gt;</c> from its own fixed list.</summary>
    public static string Go(string provider) => DonePath + "?outside=" + Uri.EscapeDataString(provider) + "&go=1";

    private static readonly Attr DataOutside = Attr.Data("outside"), DataGo = Attr.Data("go");

    public void Write(ref Html h)
    {
        h.Use("c/OutsideConnect.js");
        var part = new El(Tag.BOutWindow, form);
        part.Set(DataOutside, provider).Set(DataGo, Go(provider));
        part.Write(ref h);
    }
}

/// <summary>
/// The button that connects an outside account: the form of <c>POST /outside/{provider}/connect</c> inside an <see cref="OutsideWindow"/>, so one press works also inside a frame of a desk and in an installed app.
/// </summary>
public sealed class OutsideConnectForm(string provider, string wordKey) : IComponent
{
    /// <summary>One more account (the field <c>add</c>).</summary>
    public bool Add { get; init; }

    /// <summary>Connect exactly this account again (the field <c>account</c>).</summary>
    public Guid? Account { get; init; }

    /// <summary>With <see cref="Account"/>: the larger set of permissions of this name (the field <c>more</c>).</summary>
    public string? More { get; init; }

    public ButtonKind Kind { get; init; } = ButtonKind.Primary;

    public string? IconName { get; init; }

    public bool Wide { get; init; }

    /// <summary>Words of the page for the places of the button's text (<c>{name}</c>).</summary>
    public (string Name, string Value)[]? Words { get; init; }

    public void Write(ref Html h)
    {
        var parts = new List<IComponent>();
        if (Add) parts.Add(new HiddenField("add", "1"));
        if (Account is { } account) parts.Add(new HiddenField("account", account.ToString()));
        if (More is { } more) parts.Add(new HiddenField("more", more));
        parts.Add(new Button(wordKey, Kind) { IconName = IconName, Wide = Wide, Words = Words });
        new OutsideWindow(provider, new Form("/outside/" + Uri.EscapeDataString(provider) + "/connect", [.. parts]) { Layout = "" }).Write(ref h);
    }
}

/// <summary>
/// The part of the page a window's flow ends on (<c>&lt;b-outdone&gt;</c>): it says the fixed word <paramref name="result"/> on the channel of the provider and closes the window once a waiting page has taken it. When none answers, the window stays and
/// the page around it links on.
/// </summary>
public sealed class OutsideWindowDone(string provider, string result) : IComponent
{
    private static readonly Attr DataOutside = Attr.Data("outside"), DataResult = Attr.Data("result");

    public void Write(ref Html h)
    {
        h.Use("c/OutsideConnect.js");
        h.Open(Tag.BOutDone); h.Set(DataOutside, provider); h.Set(DataResult, result);
        h.Close(Tag.BOutDone);
    }
}
