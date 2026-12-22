using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>
/// What an app tells a hosting platform beyond what the base already knows (<see cref="BaseAppOptions.Platform"/>, decision 782, CONTRACT-05): the numbers it shows (<see cref="State"/>), the buttons it offers (<see cref="Actions"/>) and the settings the platform may change
/// (<see cref="Configure"/>). Everything else of <c>GET /api</c> (the app, the pages, the roles, the permissions) the base writes from the options the app already has. Null or empty: <c>/api</c> still answers, with empty lists.
/// </summary>
public sealed record PlatformOptions
{
    /// <summary>The numbers and words the platform shows on the app's tile, at most <see cref="Max"/>.</summary>
    public IReadOnlyList<PlatformState> State { get; init; } = [];

    /// <summary>The buttons of the app: a link to one of its pages, or a service the platform may run.</summary>
    public IReadOnlyList<PlatformAction> Actions { get; init; } = [];

    /// <summary>The settings the platform may read and change. When this is empty <c>/api/configure</c> is not there.</summary>
    public IReadOnlyList<PlatformField> Configure { get; init; } = [];

    /// <summary>What the app gives to other apps (names of its own, beside the scopes of <see cref="BaseAppOptions.Connect"/>).</summary>
    public IReadOnlyList<string> Provides { get; init; } = [];

    /// <summary>What the app takes from other apps (names of its own, beside the rights of the hub it asks for).</summary>
    public IReadOnlyList<string> Consumes { get; init; } = [];

    /// <summary>What the app adds to others, by name (for example <c>search</c>), each a short list of words. Fixed text, no values.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Contributes { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    public const int Max = 50;

    /// <summary>The kinds of tile a state shows.</summary>
    public static readonly IReadOnlyList<string> Widgets = ["number", "text", "bool", "time", "meter", "status"];

    /// <summary>The kinds of input a setting has.</summary>
    public static readonly IReadOnlyList<string> Types = ["text", "number", "bool", "select", "url", "email", "secret"];
}

/// <summary>What a state reads: the value (a number, text, bool, a time as <see cref="DateTimeOffset"/>, or null for none), a level (<c>ok</c>, <c>warn</c> or <c>error</c>; the base sets it from the limits of the entry when the app leaves it out) and an optional text.</summary>
public sealed record PlatformValue(object? Value, string? Level = null, string? Text = null);

/// <summary>
/// One number or word the platform shows. <paramref name="Read"/> runs in a scope of the services as a system caller (<see cref="PlatformCall"/>): it reads through the app's own read services and answers quickly; one that throws or takes too long shows as <c>error</c> and never fails
/// the answer for the others. <see cref="Widget"/> is one of <see cref="PlatformOptions.Widgets"/>; <see cref="WarnAbove"/> and <see cref="ErrorAbove"/> make a number or meter <c>warn</c> or <c>error</c>; <see cref="Max"/> is the full scale of a meter.
/// </summary>
public sealed record PlatformState(string Key, Localized Label, Func<PlatformCall, ValueTask<PlatformValue>> Read)
{
    public string Widget { get; init; } = "number";
    public string? Icon { get; init; }
    public string? Unit { get; init; }
    public int? Decimals { get; init; }
    public double? WarnAbove { get; init; }
    public double? ErrorAbove { get; init; }
    public double? Max { get; init; }
}

/// <summary>
/// One button. A <see cref="Link"/> leads to a page of the app (<c>kind link</c>, <see cref="Url"/> a path of the app's own address). A <see cref="Post"/> runs a service of the base (<c>kind post</c>, <c>POST /api/actions/{id}</c> with an empty body) as a system caller:
/// the service takes <see cref="None"/>, its permission and its danger mark apply, and one that is <see cref="Danger.Critical"/> (a step-up is one) can never be an action: the start stops. A <see cref="Danger.Dangerous"/> service and one that goes out (<see cref="ServiceInfo.GoesOut"/>) need a <see cref="Confirm"/> text and show as <c>danger</c>.
/// </summary>
public sealed record PlatformAction(string Id, Localized Label)
{
    public string Icon { get; init; } = "play";

    /// <summary>A path of the app (it begins with one slash): the button is a link.</summary>
    public string? Url { get; init; }

    /// <summary>The service the button runs (<see cref="Service{TIn, TOut}"/> of <see cref="None"/> as input), found in the services of the app.</summary>
    public Type? Service { get; init; }

    /// <summary>The question the platform asks before it posts.</summary>
    public Localized? Confirm { get; init; }

    public static PlatformAction Link(string id, Localized label, string path, string icon = "arrow-right") => new(id, label) { Url = path, Icon = icon };

    public static PlatformAction Post<TService>(string id, Localized label, string icon = "play", Localized? confirm = null) where TService : IService => new(id, label) { Service = typeof(TService), Icon = icon, Confirm = confirm };
}

/// <summary>One choice of a <c>select</c> setting.</summary>
public sealed record PlatformOption(string Value, Localized Label);

/// <summary>
/// One setting the platform may read and change. <see cref="Key"/> of every type but <c>secret</c> is the key of an INSTALLATION setting of the app (<see cref="BaseAppOptions.Settings"/>): its rule checks and stores the value, so the platform and the app's own page share one place (OPS-03).
/// A <c>secret</c> is stored sealed under a key no rule knows; the platform sees only whether it is set (<c>isSet</c>), an empty text clears it, and the app reads it with <see cref="PlatformConfig"/>. <see cref="Env"/> names an environment variable: while it is set the
/// value is fixed by it (<c>fixed</c>), a change is refused, and the app's page shows it read-only. <see cref="Restart"/> says the app reads the value only at start.
/// </summary>
public sealed record PlatformField(string Key, Localized Label, string Type = "text")
{
    public bool Required { get; init; }
    public IReadOnlyList<PlatformOption> Options { get; init; } = [];
    public double? Min { get; init; }
    public double? Max { get; init; }
    public string? Pattern { get; init; }
    public Localized? Placeholder { get; init; }
    public Localized? Hint { get; init; }
    public bool Restart { get; init; }
    public string? Env { get; init; }
}
