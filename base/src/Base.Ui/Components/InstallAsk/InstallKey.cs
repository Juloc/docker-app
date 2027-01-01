namespace Base.Ui;

/// <summary>
/// The key "Install" of the settings (decision 1174): the app as a window with its own picture, on the phone and on the computer. Unlike <see cref="InstallAsk"/> it asks nobody anything, it waits there. The browser's own question comes after the
/// press where the browser has one (Chrome and Edge); elsewhere, and where the app is on this device already, the press says how it is done. <see cref="Apple"/>: Safari has no question at all, so the way stands there at once and no key.
/// The installed window itself does not show it (the stylesheet, so nothing jumps); a frame (the hub's desk) is not given it by the page.
/// </summary>
public sealed class InstallKey(Func<string, string> nameIn) : IComponent
{
    public InstallKey(string name) : this(_ => name) { }

    /// <summary>The app's picture (a path of this server).</summary>
    public string? Image { get; init; }

    /// <summary>The browser is Safari, or any browser of an iPhone or iPad: <see cref="IsApple"/>.</summary>
    public bool Apple { get; init; }

    /// <summary>Whether a browser can only be told how: every one on an iPhone or iPad, and Safari on a Mac (an iPad calls itself one).</summary>
    public static bool IsApple(string? agent) => agent is not null && (agent.Contains("iPhone", StringComparison.Ordinal) || agent.Contains("iPad", StringComparison.Ordinal)
        || agent.Contains("Macintosh", StringComparison.Ordinal) && agent.Contains("Safari", StringComparison.Ordinal) && !agent.Contains("Chrome", StringComparison.Ordinal));

    public void Write(ref Html h)
    {
        var name = nameIn(h.Texts.Language);
        h.Use("c/InstallAsk.css");
        if (!Apple) h.Use("c/InstallKey.js");
        h.Open(Tag.BInstallkey);
        new Card("install.key", new RowList(new ListRow(new AppLead(name) { Image = Image }, new Text(name), new T(Apple ? "install.apple" : "install.sub"), Apple ? [] : [new Key()])), new How(!Apple)).Write(ref h);
        h.Close(Tag.BInstallkey);
    }

    private sealed class Key : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Outline, false, false); h.Set(Attr.Type, "button"); h.Flag(Attr.Data("install"));
            ButtonLook.Inside(ref h, "install.yes", Ic.Download, false, null); h.Close(Tag.Button);
        }
    }

    // what the press answers where the browser has no question of its own
    private sealed class How(bool written) : IComponent
    {
        public void Write(ref Html h)
        {
            if (!written) return;
            h.Open(Tag.Div); h.Flag(Attr.Data("install-how")); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden);
            Notice.Info("install.how").Write(ref h);
            h.Close(Tag.Div);
        }
    }
}
