namespace Base.Ui;

/// <summary>The three doors of the phone push the script of <see cref="PushSwitch"/> reaches (decision 403), listed with their proofs in <c>RawDoors</c>: the public key of the app, subscribe, unsubscribe.</summary>
public static class PushPaths
{
    public const string Key = "/api/push/key", Subscribe = "/api/push/subscribe", Unsubscribe = "/api/push/unsubscribe";
}

/// <summary>
/// The switch "Push on this device" (decision 403, SHELL-05). The browser's <c>PushManager</c> is script, so this is, like the passkey button, a part whose control exists only with script (the exception to PAGE-01 that RULES.md names): the page without
/// script is the list of the person's devices with a form to remove each, and the switch is NOT SHOWN (the stylesheet, <c>scripting: none</c>); with script it is there from the first paint (decision 878), <c>&lt;b-push&gt;</c> (Push.js) wires it, and a browser without
/// service workers, push or notifications keeps it and says so when it is pressed. The script asks for the permission, makes the subscription with the public key of the app and posts it to the doors of <see cref="PushPaths"/> (the own origin, <c>X-Base: 1</c>); it never
/// holds a key of its own and sends nothing else. Every word it shows is a data- attribute written here (I18N-01). The page writes the part only where push can work: the app has the address (<c>PasskeySite.Available</c>) and a worker made by the base.
/// </summary>
public sealed class PushSwitch : IComponent
{
    private static readonly Attr DataKey = Attr.Data("key"), DataSubscribe = Attr.Data("subscribe"), DataUnsubscribe = Attr.Data("unsubscribe"), DataFailed = Attr.Data("failed"), DataBusy = Attr.Data("busy"),
        DataDenied = Attr.Data("denied"), DataLimit = Attr.Data("limit"), DataTaken = Attr.Data("taken"), DataUnavailable = Attr.Data("unavailable"), DataWait = Attr.Data("wait"),
        DataOffer = Attr.Data("offer"), DataOn = Attr.Data("on");

    /// <summary>An offer (decision 1079), for the panel of the notices: it shows only on a device that can and has no push yet, and goes away once it is on.</summary>
    public bool Offer { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Push.js");
        h.Open(Tag.BPush); h.Class("push"u8); if (Offer) { h.Set(DataOffer, ""); h.AttrT(DataOn, "push.on"); h.Flag(Attr.Hidden); }
        h.Set(DataKey, PushPaths.Key); h.Set(DataSubscribe, PushPaths.Subscribe); h.Set(DataUnsubscribe, PushPaths.Unsubscribe);
        h.AttrT(DataFailed, "push.failed"); h.AttrT(DataBusy, "push.busy"); h.AttrT(DataDenied, "push.denied"); h.AttrT(DataLimit, "push.limit"); h.AttrT(DataTaken, "push.taken"); h.AttrT(DataUnavailable, "push.unavailable"); h.AttrT(DataWait, "push.wait");
        h.Open(Tag.Label); h.Class("switch"u8); h.Class("reverse"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, "push"); h.Class("push-go"u8);
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("switch-text"u8);
        h.Open(Tag.Span); h.T(Offer ? "push.offer" : "push.switch"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("field-hint"u8); h.T(Offer ? "push.offer_hint" : "push.switch_hint"); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Label);
        h.Open(Tag.P); h.Class("push-msg"u8); h.Class("hint"u8); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden); h.Close(Tag.P);
        h.Close(Tag.BPush);
    }
}
