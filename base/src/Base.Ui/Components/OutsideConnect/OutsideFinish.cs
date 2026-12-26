namespace Base.Ui;

/// <summary>
/// The last step of a connect, without a hidden press (decision 1054): the landing page of an app writes it for <c>?outside=…&amp;result=ready</c>. It presses its own button (<see cref="AutoStart"/>) and says from then on that the account is being connected; while it
/// waits for a press (a visit from outside, no script; decision 1058) it says "almost done". The button is a POST
/// with the session's form token like any form; without script it is one big button. The page finishes with <c>FinishOutsideConnect</c> when the field <c>do</c> is <see cref="Step"/>. On a page that is written again after a post (a finish that failed) nothing
/// starts by itself: the form stands there with the error and waits for a press.
/// </summary>
public sealed class OutsideFinish(string postPath) : IComponent
{
    private static readonly Attr DataBusy = Attr.Data("busy");

    /// <summary>The name of the provider, for the words.</summary>
    public string Name { get; init; } = "Google";

    /// <summary>The value of the field <c>do</c> the page's post reads.</summary>
    public string Step { get; init; } = "finish";

    /// <summary>The form waits for a press even with script (the catalogue's example).</summary>
    public bool Paused { get; init; }

    public void Write(ref Html h)
    {
        var again = h.Posted is { Entered: true };          // written after a post: never a second try by itself
        IComponent form = new Form(postPath, new HiddenField("do", Step), new Button("outside.finish", ButtonKind.Primary) { Wide = true, Words = [("name", Name)] });
        if (again) { form.Write(ref h); return; }
        // the server says what holds while nothing has started; AutoStart puts the other words in only when it really presses
        var busy = h.Texts.TryGet("outside.finishing", out var words) ? System.Text.Encoding.UTF8.GetString(words).Replace("{name}", Name, StringComparison.Ordinal) : "";
        var line = new El(Tag.P, new T("outside.almost_done")).Class("muted");
        line.Set(DataBusy, busy);
        new AutoStart(new El(Tag.Div, line, form).Class("stack")) { Paused = Paused }.Write(ref h);
    }
}
