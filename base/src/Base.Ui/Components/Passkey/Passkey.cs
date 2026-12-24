using Base.Service;

namespace Base.Ui;

/// <summary>The doors of the passkey ceremony (AUTH-17), listed with their proofs in <c>RawDoors</c>; the part below and its script name the ones they use.</summary>
public static class PasskeyPaths
{
    public const string LoginBegin = "/api/passkey/login/begin", LoginFinish = "/api/passkey/login/finish";
    /// <summary>The options of the passkey that finishes an invitation (decision 788); its finish is the invitation page's own post, which shows the recovery codes once.</summary>
    public const string InviteBegin = "/api/passkey/invite/begin";
    public const string RegisterBegin = "/api/passkey/register/begin", RegisterFinish = "/api/passkey/register/finish";
    /// <summary>The options of the passkey that makes the first account (decision 802); its finish is the setup page's own post, which shows the recovery codes once.</summary>
    public const string SetupBegin = "/api/passkey/setup/begin";
}

/// <summary>What a <see cref="Passkey"/> part does: sign in with a passkey, add one to the account, create the account of an invitation with one (decision 788), or make the first account of an installation with one (decision 802). (A passkey no longer confirms a step: a press of a button does, decision 418.)</summary>
public enum PasskeyMode { SignIn, Add, Invite, Setup }

/// <summary>
/// The button of the passkey ceremony (AUTH-17). The browser's WebAuthn API is script, so the part is the one place where script is the way and not a help (the exception to PAGE-01 that RULES.md names): the page without script is the password way and
/// the rest of the page, and the part is NOT SHOWN (its button is <c>hidden</c>); with script (<c>&lt;b-passkey&gt;</c>, Passkey.js) the button appears in the room the stylesheet held, and a browser without WebAuthn leaves it away. The part is written only where passkeys can
/// work: the page asks <c>PasskeySite.Available</c> first. The script talks to the five doors (<see cref="PasskeyPaths"/>) with the own origin and <c>X-Base: 1</c>; every word it shows is a data- attribute written here (I18N-01).
/// <list type="bullet">
/// <item><see cref="PasskeyMode.SignIn"/>: the button, a line "or with a password" under it, and the autofill of the user name field (<c>autocomplete="username webauthn"</c>, written by the page) while the browser offers passkeys there. <see cref="Next"/> is where the person goes on.</item>
/// <item><see cref="PasskeyMode.Add"/>: a field for the name and a button. A plain press adds it (decision 762): nobody is asked to sign in again.</item>
/// <item><see cref="PasskeyMode.Invite"/>: the primary button of an invitation (decision 788). It stands inside the page's own form (hidden fields <c>step=passkey</c> and <c>credential</c>): the script asks the door for the options of the link (<see cref="Token"/>), makes the passkey, writes the answer into <c>credential</c> and posts the form, so the page itself finishes the invitation and shows the recovery codes once.</item>
/// <item><see cref="PasskeyMode.Setup"/>: no button of its own. It stands inside the form of the first account's step (hidden fields <c>code</c>, <c>credential</c>, the radio <c>way</c> and the field <c>user</c>): when the person chooses the passkey way and presses the form's own "Create account", the script asks the door for the options (the setup code and the name are the proof),
/// makes the passkey, writes the answer into <c>credential</c> and posts the form, so the page itself finishes the account and shows the recovery codes once. It also shows and hides the fields of the chosen way, and in a browser without passkeys it takes the passkey way out of the choice.</item>
/// </list>
/// </summary>
public sealed class Passkey(PasskeyMode mode) : IComponent
{
    private static readonly Attr DataMode = Attr.Data("mode"), DataBegin = Attr.Data("begin"), DataFinish = Attr.Data("finish"), DataNext = Attr.Data("next"),
        DataToken = Attr.Data("token"), DataFailed = Attr.Data("failed"), DataBusy = Attr.Data("busy"), DataLimit = Attr.Data("limit"), DataWait = Attr.Data("wait"), DataUnavailable = Attr.Data("unavailable");

    /// <summary>The token of the invitation link (<see cref="PasskeyMode.Invite"/> only): the script sends it to the door that makes the options.</summary>
    public string? Token { get; init; }

    /// <summary>The line the passkey way shows (<see cref="PasskeyMode.Setup"/> only): what the device will ask. A text key.</summary>
    public string? HintKey { get; init; }

    /// <summary>A path of this server: where the person goes on after a sign-in.</summary>
    public string? Next { get; init; }

    /// <summary>The line under a sign-in button: a text key (<c>passkey.or_password</c>, or the plain <c>auth.or</c> when another way follows). Null: none.</summary>
    public string? DividerKey { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Passkey.js");
        h.Open(Tag.BPasskey); h.Class("passkey"u8);
        h.Set(DataMode, mode switch { PasskeyMode.SignIn => "signin", PasskeyMode.Invite => "invite", PasskeyMode.Setup => "setup", _ => "add" });
        h.Set(DataBegin, mode switch { PasskeyMode.SignIn => PasskeyPaths.LoginBegin, PasskeyMode.Invite => PasskeyPaths.InviteBegin, PasskeyMode.Setup => PasskeyPaths.SetupBegin, _ => PasskeyPaths.RegisterBegin });
        if (mode is not (PasskeyMode.Invite or PasskeyMode.Setup)) h.Set(DataFinish, mode == PasskeyMode.SignIn ? PasskeyPaths.LoginFinish : PasskeyPaths.RegisterFinish);
        if (mode == PasskeyMode.Invite && Token is { Length: > 0 } token) h.Set(DataToken, token);
        if (RequestChecks.LocalOrNull(Next) is { } next) h.Set(DataNext, next);
        h.AttrT(DataFailed, "passkey.failed"); h.AttrT(DataBusy, "passkey.busy"); h.AttrT(DataLimit, "passkey.limit"); h.AttrT(DataWait, "passkey.wait"); h.AttrT(DataUnavailable, "passkey.unavailable");

        if (mode == PasskeyMode.Setup)
        {
            if (HintKey is { } hint) { h.Open(Tag.P); h.Class("field-hint"u8); h.T(hint); h.Close(Tag.P); }
            h.Open(Tag.P); h.Class("passkey-msg"u8); h.Class("hint"u8); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
            h.Close(Tag.BPasskey);
            return;
        }
        if (mode == PasskeyMode.Add)
        {
            // the name of the new passkey: the person may keep the suggestion; it can be renamed on its own page later
            h.Open(Tag.Input); h.Class("input"u8); h.Class("passkey-name"u8); h.Set(Attr.Type, "text"); h.Set(Attr.NameOf, "name"); h.Set(Attr.Maxlength, "60");
            h.AttrT(Attr.Value, "passkey.default_name"); h.AttrT(Attr.AriaLabel, "passkey.name"); h.Set(Attr.Autocomplete, "off"); h.Flag(Attr.Hidden);
        }
        h.Open(Tag.Button); ButtonLook.Classes(ref h, mode switch { PasskeyMode.SignIn => ButtonKind.Neutral, PasskeyMode.Invite => ButtonKind.Primary, _ => ButtonKind.Tonal }, iconOnly: false, wide: mode != PasskeyMode.Add);
        h.Class("passkey-go"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Hidden);
        Icon.WriteSmall(ref h, mode == PasskeyMode.Add ? Ic.Plus : Ic.Key);
        h.T(mode switch { PasskeyMode.SignIn => "passkey.sign_in", PasskeyMode.Invite => "passkey.create", _ => "passkey.add" });
        h.Close(Tag.Button);
        if (DividerKey is { } divider)
        {
            h.Open(Tag.Div); h.Class("auth-or"u8); h.Class("passkey-or"u8); h.Set(Attr.Role, "separator"); h.Flag(Attr.Hidden);
            h.Open(Tag.Span); h.T(divider); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Open(Tag.P); h.Class("passkey-msg"u8); h.Class("hint"u8); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
        h.Close(Tag.BPasskey);
    }
}
