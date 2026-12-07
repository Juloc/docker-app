using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// The emergency access (decision 384, AUTH-16): public like the setup, but there only while its window is open (opened at the start by a file in the data folder, 30 minutes, <see cref="EmergencyAccess"/>); outside it the page is a plain 404 for a
/// visit and for a post. It makes a NEW local administrator (never linked to the hub) with the emergency code of the server's log, in the two steps of <see cref="FirstAdminPage"/>.
/// </summary>
// Budget: like the setup, the new account (hash of the password, the person, the codes, the session, the audit line) is Execute logic on its own connections, PERF-02; the page makes no trip to ask whether it is open (memory).
[Budget(Calls = 3, Trips = 14)]
[Page("/emergency", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class EmergencyPage(ReadEmergencyOpen emergencyOpen, BeginEmergency begin, FinishEmergency finish, DoorBrand brand, TimeProvider clock) : FirstAdminPage(brand, clock)
{
    protected override string Address => "/emergency";
    protected override string TitleKey => "emergency.title";
    protected override string CodeKey => "emergency.code";
    protected override string CodePlaceholderKey => "emergency.code_placeholder";
    protected override IComponent Intro(string appName) => new EmergencyIntro(appName);
    protected override Error ClosedError => Error.NotFound();

    protected override async ValueTask<Result<bool>> IsOpen(PageContext c) => await c.Run(emergencyOpen, default);

    protected override void ClosedVisit(PageContext c) => c.Fail(Error.NotFound());

    protected override ValueTask<Result<SetupStart>> Begin(PageContext c, BeginSetupInput input) => c.Run(begin, input);

    protected override ValueTask<Result<SignedIn>> Finish(PageContext c, FinishSetupInput input) => c.Run(finish, input);
}

/// <summary>The line under the title of the first step: what this page makes, and for whom.</summary>
internal sealed class EmergencyIntro(string appName) : IComponent
{
    public void Write(ref Html h) => h.T("emergency.intro", "name", appName);
}
