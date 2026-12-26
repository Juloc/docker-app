using Base.Accounts;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// The second step of setting up an authenticator, one card for every way in (the invitation link, and the sign-in of an imported person, decision 757): the key as text and as a QR code and the recovery codes shown once (AUTH-07), then the field for the first code and the box
/// "I have kept the codes". After a wrong code the card comes again with the field only (the key and the codes are not shown twice). What differs is the address the form posts to and the hidden fields it carries.
/// </summary>
internal static class SecondFactorSetup
{
    public static void Add(PageBody page, DoorBrand brand, TimeProvider clock, FormState form, string address, SetupStart? started, params IComponent[] hidden) =>
        Build(page, brand, clock, form, address, started, later: false, hidden);

    /// <summary>
    /// The same card for an invitation while the second factor is optional (<c>BaseAppOptions.SecondFactor</c>, decision 789): under the form stands a second form with one button "Later", which finishes the invitation without an authenticator (<c>step=2</c> and <c>later=1</c>, no code,
    /// no box of kept codes). It works without script like the rest.
    /// </summary>
    public static void AddLeavable(PageBody page, DoorBrand brand, TimeProvider clock, FormState form, string address, SetupStart? started) =>
        Build(page, brand, clock, form, address, started, later: true, []);

    private static void Build(PageBody page, DoorBrand brand, TimeProvider clock, FormState form, string address, SetupStart? started, bool later, IComponent[] hidden)
    {
        var saved = form.Value("saved") == "1";
        var parts = new List<IComponent> { new HiddenField("step", "2") };
        parts.AddRange(hidden);
        if (started is { } s)
        {
            parts.Add(new El(Tag.Div,
                new QrCode(s.Uri, "setup.qr_label"),
                new El(Tag.P, new T("setup.secret_hint")).Class("field-hint").Class("center"),
                new El(Tag.Div, new El(Tag.Code, new Text(Groups.OfFour(s.Secret))).Class("secret").Class("grow")).Class("line")).Class("stack").Class("s"));
            // the same key shown again in a setup that is still open has no codes to show: they were shown once (decision 757)
            if (s.Recovery.Length > 0) parts.Add(new El(Tag.Div,
                new El(Tag.H2, new T("setup.recovery_title")).Class("section-title"),
                new El(Tag.P, new T("setup.recovery_intro")).Class("field-hint"),
                new RecoveryCodesBox(brand.NameFor, RecoveryCodesBox.Today(clock), s.Recovery)).Class("stack").Class("s"));
        }
        else parts.Add(new El(Tag.P, new T("setup.totp_retry")).Class("field-hint"));
        parts.Add(new FormControl("totp", "setup.totp_code", form).LabelHidden().Code().Required().NoEcho().Autofocus());
        if (started is not null || !saved) parts.Add(new SavedBox(form.Error("saved") is not null));
        else parts.Add(new HiddenField("saved", "1"));
        parts.Add(new Button("setup.finish", ButtonKind.Primary) { Wide = true });
        var card = new List<IComponent> { new Form(address, [.. parts]) { Layout = "auth-form" } };
        if (later)
        {
            card.Add(new El(Tag.P, new T("setup.later_hint")).Class("field-hint").Class("center"));
            card.Add(new Form(address, new HiddenField("step", "2"), new HiddenField("later", "1"), new Button("setup.later", ButtonKind.Quiet) { Wide = true }) { Layout = "auth-form" });
        }
        page.Add(new AuthCard(brand.Mark, "setup.totp_title", new T("setup.totp_intro"), form.Problem, 2, 2, [.. card]));
    }
}
