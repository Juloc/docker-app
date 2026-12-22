namespace Base.Ui;

/// <summary>
/// A live terminal (<c>b-terminal</c>, <c>LiveTerminal.js</c>, decision 841): the frame of a terminal (<see cref="TerminalScreen"/>: the title bar with the state in words, the screen, the bar of the extra keys) inside an element that the script takes over. The server writes it
/// hidden, so without script the page shows its first state (<c>WorkspaceStart</c> with <see cref="Workspace.Terminal"/>, PAGE-01). The script is a screen emulator and a client of the app's own server; the exec, the sessions and every permission check stay in the app.
/// Every word the script shows is a text of the base (<c>liveterm.*</c>, <c>screen.*</c>), de and en, written as a <c>data-w-*</c> attribute. The app may give <see cref="ErrorTexts"/>: a map from the error codes of its open address to the text keys of its own words.
/// <para>
/// The three addresses are paths of this server and nothing else: they start with <c>/</c> and not <c>//</c> or <c>/\</c>, hold no control character, space, backslash, <c>?</c> or <c>#</c>, and the API and live base end with <c>/</c> (the script adds the session's id);
/// anything else throws here and the script checks again. The wire contract, as the app's server speaks it (the script depends on exactly this):
/// </para>
/// <list type="bullet">
/// <item><description><c>POST</c> <see cref="OpenAddress"/> <c>{"name": TargetName}</c> answers <c>{"id", "container", "resumed"}</c> (the session of this person for the target, taken up again when there is one); a refusal answers <c>{"error": code}</c> with a status over 399. The <c>id</c> must be 1 to 64 of letters, digits, <c>_</c> and <c>-</c>.</description></item>
/// <item><description><c>GET</c> <see cref="ApiBase"/> + id + <c>/output?from=N&amp;format=raw</c> answers <c>{"data": base64, "next": N, "lost": bool, "ended": bool, "reason": text}</c>: the bytes from offset <c>from</c>; <c>lost</c> says the oldest part was dropped.</description></item>
/// <item><description>The live stream (<see cref="LiveBase"/> + id, server-sent events, one connection per address through <c>stream.js</c>): event <c>out</c> with <c>offset:base64</c> (the bytes that start at that offset), event <c>end</c> with the reason.</description></item>
/// <item><description><c>POST</c> <see cref="ApiBase"/> + id + <c>/input</c> <c>{"data": text}</c> (at most 4000 characters, in order, one at a time), <c>/size</c> <c>{"rows", "cols"}</c>, <c>/close</c>. Every request carries <c>X-Base: 1</c> and the session's cookie; none is logged or stored by the script.</description></item>
/// </list>
/// The output is hostile and only ever shown as text: OSC and the other string controls are dropped, nothing can set a title, open a link or write the clipboard. A paste loses every control character but tab and line feed (so it cannot end a bracket, begin a sequence or act as a key), line breaks go out as Enter, and with bracketed paste off a paste of several lines asks first. Output that was already shown before a session was taken up again is not answered a second time. The input box is the one tab stop; the keyboard leaves the terminal with Shift+Tab (the label of the input says so).
/// </summary>
public sealed class LiveTerminal : IComponent
{
    private static readonly Attr DataName = Attr.Data("name"), DataOpen = Attr.Data("open"), DataApi = Attr.Data("api"), DataLive = Attr.Data("live");

    private static readonly (Attr Attr, string Key)[] Words =
    [
        (Attr.Data("w-connecting"), "screen.connecting"), (Attr.Data("w-lost"), "screen.lost"), (Attr.Data("w-live"), "liveterm.live"), (Attr.Data("w-resumed"), "liveterm.resumed"), (Attr.Data("w-ended"), "liveterm.ended"),
        (Attr.Data("w-failed"), "liveterm.failed"), (Attr.Data("w-close"), "liveterm.close"), (Attr.Data("w-new"), "liveterm.new"), (Attr.Data("w-input"), "liveterm.input"), (Attr.Data("w-screen"), "liveterm.screen"),
        (Attr.Data("w-paste"), "liveterm.paste"), (Attr.Data("w-cancel"), "liveterm.cancel"), (Attr.Data("w-paste-ask"), "liveterm.pasteask"), (Attr.Data("w-input-full"), "liveterm.inputfull"), (Attr.Data("w-input-lost"), "liveterm.inputlost"),
    ];

    private readonly string _title, _name, _open, _api, _live;

    /// <param name="titleText">The title in the bar (the app's own text, encoded).</param>
    /// <param name="targetName">What the open address is asked to open a terminal in (sent as <c>name</c>).</param>
    /// <param name="openAddress">The path of the open service.</param>
    /// <param name="apiBase">The path of the session services, ending with <c>/</c>.</param>
    /// <param name="liveBase">The path of the live stream, ending with <c>/</c>.</param>
    public LiveTerminal(string titleText, string targetName, string openAddress, string apiBase, string liveBase)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        _title = titleText ?? throw new ArgumentNullException(nameof(titleText));
        _name = targetName;
        _open = CheckAddress(openAddress, nameof(openAddress), false);
        _api = CheckAddress(apiBase, nameof(apiBase), true);
        _live = CheckAddress(liveBase, nameof(liveBase), true);
    }

    /// <summary>The app's words for the error codes of the open address: code (lower case letters, digits and <c>_</c>) to the text key of the app. The script shows the word of the code it was answered, else the base's "could not open".</summary>
    public IReadOnlyDictionary<string, string>? ErrorTexts { get; init; }

    /// <summary>Lines for a still picture (the catalogue): the frame is written visible, in the connected state, with these lines and no script and no connection. Null for the live part.</summary>
    public IReadOnlyList<string>? SampleLines { get; init; }

    /// <summary>The paths the part accepts (also for an app that wants to check its own before it builds a part): a <c>/</c> first, then no <c>/</c> or <c>\</c>, and no control character, space, backslash, <c>?</c> or <c>#</c>.</summary>
    public static bool IsSafeAddress(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 512 || value[0] != '/') return false;
        if (value.Length > 1 && (value[1] == '/' || value[1] == '\\')) return false;
        foreach (var c in value) if (c <= ' ' || c == 0x7f || c == '\\' || c == '?' || c == '#') return false;
        return true;
    }

    private static string CheckAddress(string? value, string name, bool endsWithSlash)
    {
        if (!IsSafeAddress(value)) throw new ArgumentException("A terminal address is a path of this server: it starts with one '/' and has no '//', '\\', '?', '#' or space.", name);
        if (endsWithSlash && value![^1] != '/') throw new ArgumentException("This address ends with '/': the script adds the id of the session.", name);
        return value!;
    }

    public void Write(ref Html h)
    {
        if (SampleLines is not null) { new TerminalScreen(_title, ConnectionState.Connected, SampleLines).Write(ref h); return; }
        h.Use("c/LiveTerminal.js");
        h.Open(Tag.BTerminal); h.Flag(Attr.Hidden);
        h.Set(DataName, _name); h.Set(DataOpen, _open); h.Set(DataApi, _api); h.Set(DataLive, _live);
        foreach (var (attr, key) in Words) h.AttrT(attr, key);
        if (ErrorTexts is not null)
            foreach (var (code, key) in ErrorTexts.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                if (code.Length is < 1 or > 40 || code.Any(c => c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))) throw new ArgumentException($"The error code '{code}' is lower case letters, digits and '_' (1 to 40).", nameof(ErrorTexts));
                h.AttrT(Attr.Data("e-" + code.Replace('_', '-')), key);
            }
        new TerminalScreen(_title, ConnectionState.Connecting, []).Write(ref h);
        h.Close(Tag.BTerminal);
    }
}
