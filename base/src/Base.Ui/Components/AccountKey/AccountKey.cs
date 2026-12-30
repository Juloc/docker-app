namespace Base.Ui;

/// <summary>
/// The key "Switch account" of an app with several accounts (decision 1156): a sign and words, a link that opens <c>/account-switch</c> as a dialog. It carries the mark of the person, which <c>Accounts.js</c> reads. Writes nothing for an app without the option.
/// </summary>
internal static class AccountKey
{
    public const string Address = "/account-switch";

    public static void Write(ref Html h, ReadOnlySpan<byte> look, ReadOnlySpan<byte> words = default)
    {
        if (h.AccountMark is not { } mark) return;
        h.Use("c/Accounts.js"); h.Use("kit.js"); h.Use("c/DialogHost.js");
        h.Open(Tag.A); h.Class(look); h.Set(Attr.Href, Address); h.Flag(Attr.DataDialog); h.Set(Attr.Data("account"), mark);
        Icon.WriteSmall(ref h, Ic.Users);
        h.Open(Tag.Span); if (!words.IsEmpty) h.Class(words); h.T("accounts.switch"); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}
