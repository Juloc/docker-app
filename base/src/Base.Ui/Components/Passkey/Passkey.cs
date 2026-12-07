using Base.Service;

namespace Base.Ui;

/// <summary>The six doors of the passkey ceremony (AUTH-17), listed with their proofs in <c>RawDoors</c>; the part below and its script name the ones they use.</summary>
public static class PasskeyPaths
{
    public const string LoginBegin = "/api/passkey/login/begin", LoginFinish = "/api/passkey/login/finish";
    public const string RegisterBegin = "/api/passkey/register/begin", RegisterFinish = "/api/passkey/register/finish";
    public const string ConfirmBegin = "/api/passkey/confirm/begin", ConfirmFinish = "/api/passkey/confirm/finish";
}

/// <summary>What a <see cref="Passkey"/> part does: sign in with a passkey, add one to the account, or confirm a step with one instead of the password.</summary>
public enum PasskeyMode { SignIn, Add, Confirm }

/// <summary>
/// The button of the passkey ceremony (AUTH-17). The browser's WebAuthn API is script, so the part is the one place where script is the way and not a help (the exception to PAGE-01 that RULES.md names): the page without script is the password way and
/// the rest of the page, and the part is NOT SHOWN (its button is <c>hidden</c>); with script (<c>&lt;b-passkey&gt;</c>, Passkey.js) the button appears in the room the stylesheet held, and a browser without WebAuthn leaves it away. The part is written only where passkeys can
/// work: the page asks <c>PasskeySite.Available</c> first. The script talks to the six doors (<see cref="PasskeyPaths"/>) with the own origin and <c>X-Base: 1</c>; every word it shows is a data- attribute written here (I18N-01).
/// <list type="bullet">
/// <item><see cref="PasskeyMode.SignIn"/>: the button, a line "or with a password" under it, and the autofill of the user name field (<c>autocomplete="username webauthn"</c>, written by the page) while the browser offers passkeys there. <see cref="Next"/> is where the person goes on.</item>
/// <item><see cref="PasskeyMode.Add"/>: a field for the name and a button. A door that wants a proof first is answered by a way to <see cref="ConfirmUrl"/>, which comes back to this page.</item>
/// <item><see cref="PasskeyMode.Confirm"/>: the button. Afterwards the script sends the kept post of the page on (<see cref="FormId"/>, the form of the page; the proof field stays empty) or goes to <see cref="Next"/>.</item>
/// </list>
/// </summary>
public sealed class Passkey(PasskeyMode mode) : IComponent
{
    private static readonly Attr DataMode = Attr.Data("mode"), DataBegin = Attr.Data("begin"), DataFinish = Attr.Data("finish"), DataNext = Attr.Data("next"), DataConfirm = Attr.Data("confirm"), DataForm = Attr.Data("form"),
        DataFailed = Attr.Data("failed"), DataBusy = Attr.Data("busy"), DataLimit = Attr.Data("limit"), DataWait = Attr.Data("wait"), DataUnavailable = Attr.Data("unavailable");

    /// <summary>A path of this server: where the person goes on after a sign-in, or after a confirmation when no post was kept.</summary>
    public string? Next { get; init; }

    /// <summary>The confirm page to lead to when adding needs a fresh proof (with the purpose and the way back in it).</summary>
    public string? ConfirmUrl { get; init; }

    /// <summary>The id of the page's form that carries the kept post (the confirm page); the script sends it on after the proof.</summary>
    public string? FormId { get; init; }

    /// <summary>The line under a sign-in button: a text key (<c>passkey.or_password</c>, or the plain <c>auth.or</c> when another way follows). Null: none.</summary>
    public string? DividerKey { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Passkey.js");
        h.Open(Tag.BPasskey); h.Class("passkey"u8);
        h.Set(DataMode, mode switch { PasskeyMode.SignIn => "signin", PasskeyMode.Add => "add", _ => "confirm" });
        h.Set(DataBegin, mode switch { PasskeyMode.SignIn => PasskeyPaths.LoginBegin, PasskeyMode.Add => PasskeyPaths.RegisterBegin, _ => PasskeyPaths.ConfirmBegin });
        h.Set(DataFinish, mode switch { PasskeyMode.SignIn => PasskeyPaths.LoginFinish, PasskeyMode.Add => PasskeyPaths.RegisterFinish, _ => PasskeyPaths.ConfirmFinish });
        if (RequestChecks.LocalOrNull(Next) is { } next) h.Set(DataNext, next);
        if (RequestChecks.LocalOrNull(ConfirmUrl) is { } confirm) h.Set(DataConfirm, confirm);
        if (FormId is not null) h.Set(DataForm, FormId);
        h.AttrT(DataFailed, "passkey.failed"); h.AttrT(DataBusy, "passkey.busy"); h.AttrT(DataLimit, "passkey.limit"); h.AttrT(DataWait, "passkey.wait"); h.AttrT(DataUnavailable, "passkey.unavailable");

        if (mode == PasskeyMode.Add)
        {
            // the name of the new passkey: the person may keep the suggestion; it can be renamed on its own page later
            h.Open(Tag.Input); h.Class("input"u8); h.Class("passkey-name"u8); h.Set(Attr.Type, "text"); h.Set(Attr.NameOf, "name"); h.Set(Attr.Maxlength, "60");
            h.AttrT(Attr.Value, "passkey.default_name"); h.AttrT(Attr.AriaLabel, "passkey.name"); h.Set(Attr.Autocomplete, "off"); h.Flag(Attr.Hidden);
        }
        h.Open(Tag.Button); ButtonLook.Classes(ref h, mode == PasskeyMode.SignIn ? ButtonKind.Neutral : mode == PasskeyMode.Add ? ButtonKind.Tonal : ButtonKind.Quiet, iconOnly: false, wide: mode == PasskeyMode.SignIn);
        h.Class("passkey-go"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Hidden);
        Icon.Write(ref h, mode == PasskeyMode.Add ? Ic.Plus : Ic.Key);
        h.T(mode switch { PasskeyMode.SignIn => "passkey.sign_in", PasskeyMode.Add => "passkey.add", _ => "passkey.confirm" });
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
