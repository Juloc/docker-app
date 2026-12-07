using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// The first setup, open only while no account exists (AUTH-09): else a visit leads to the sign-in and a post is refused. The two steps are those of <see cref="FirstAdminPage"/>, with the setup code of the server log.
/// </summary>
// Budget: the first account (hash of the password, the person, the codes, the session, the audit line) is Execute logic on its own connections (14 trips, once per installation), PERF-02.
[Budget(Calls = 3, Trips = 14)]
[Page("/setup", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SetupPage(ReadSetupState setupState, BeginSetup begin, FinishSetup finish, DoorBrand brand, TimeProvider clock) : FirstAdminPage(brand, clock)
{
    protected override string Address => "/setup";
    protected override string TitleKey => "setup.title";
    protected override string CodeKey => "setup.code";
    protected override string CodePlaceholderKey => "setup.code_placeholder";
    protected override IComponent Intro(string appName) => new SetupIntro(appName);
    protected override Error ClosedError => Error.Conflict("setup.done", "The setup is already finished.");

    // the setup is open while no account can sign in: the service says "needed" as true, so "open" is its answer as it stands
    protected override async ValueTask<Result<bool>> IsOpen(PageContext c) => await c.Run(setupState, default);

    protected override void ClosedVisit(PageContext c) => c.Redirect("/sign-in");

    protected override ValueTask<Result<SetupStart>> Begin(PageContext c, BeginSetupInput input) => c.Run(begin, input);

    protected override ValueTask<Result<SignedIn>> Finish(PageContext c, FinishSetupInput input) => c.Run(finish, input);
}

/// <summary>The line under the title of the first step: whose account this is.</summary>
internal sealed class SetupIntro(string appName) : IComponent
{
    public void Write(ref Html h) => h.T("setup.intro", "name", appName);
}

/// <summary>"I have saved the codes": a box that must be ticked before the form is sent (the 0.x page held the button back until then; the browser holds the form, the server checks it).</summary>
internal sealed class SavedBox(bool missing) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Label); h.Class("check"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "saved"); h.Set(Attr.Value, "1"); h.Flag(Attr.Required);
        if (missing) { h.Set(Attr.AriaInvalid, "true"); }
        h.Open(Tag.Span); h.T("setup.recovery_saved"); h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}
