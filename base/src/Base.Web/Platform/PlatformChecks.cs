using System.Text.RegularExpressions;
using Base.Service;
using Base.Web.Settings;
using Microsoft.Extensions.Configuration;

namespace Base.Web;

/// <summary>Stops the start when what an app declares for the platform is wrong (decision 782): a mistake in the code is found at the start, never by the first call of the platform.</summary>
internal static partial class PlatformChecks
{
    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9._-]{0,63}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,63}$")]
    private static partial Regex EnvPattern();

    /// <summary>The key a secret is stored under: no rule of the settings knows it, so the plain settings API can neither read nor write it (OPS-03).</summary>
    public static string SecretRow(string key) => "platform.secret." + key;

    /// <summary>Checks the declaration of <see cref="BaseAppOptions.Platform"/> against the services and the settings the app really has.</summary>
    public static void Check(BaseAppOptions options, IServiceProvider services, SettingRules rules, IConfiguration cfg)
    {
        if (options.Platform is not { } p) return;
        if (p.State.Count > PlatformOptions.Max || p.Actions.Count > PlatformOptions.Max || p.Configure.Count > 2 * PlatformOptions.Max) throw new InvalidOperationException($"Platform: at most {PlatformOptions.Max} states, {PlatformOptions.Max} actions and {2 * PlatformOptions.Max} settings.");
        Unique(p.State.Select(s => s.Key), "state");
        Unique(p.Actions.Select(a => a.Id), "action");
        Unique(p.Configure.Select(f => f.Key), "setting");
        foreach (var s in p.State)
        {
            if (!KeyPattern().IsMatch(s.Key)) throw new InvalidOperationException($"Platform state '{s.Key}': a key of letters, digits, dot, dash and underscore.");
            if (!PlatformOptions.Widgets.Contains(s.Widget)) throw new InvalidOperationException($"Platform state '{s.Key}': the widget is one of {string.Join(", ", PlatformOptions.Widgets)}.");
            if (string.IsNullOrWhiteSpace(s.Label.En) || s.Read is null) throw new InvalidOperationException($"Platform state '{s.Key}' needs a label and a Read.");
            if (s.Widget == "meter" && s.Max is null or <= 0) throw new InvalidOperationException($"Platform state '{s.Key}': a meter needs Max.");
        }
        foreach (var a in p.Actions)
        {
            if (!IdPattern().IsMatch(a.Id)) throw new InvalidOperationException($"Platform action '{a.Id}': an id of a-z, 0-9 and dash.");
            if (string.IsNullOrWhiteSpace(a.Label.En)) throw new InvalidOperationException($"Platform action '{a.Id}' needs a label.");
            if ((a.Url is null) == (a.Service is null)) throw new InvalidOperationException($"Platform action '{a.Id}' is either a link (Url) or a service (Service), not both and not none.");
            if (a.Url is { } url && (!url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\') || url.Any(char.IsControl))) throw new InvalidOperationException($"Platform action '{a.Id}': Url is a path of the app (one slash at the start).");
            if (a.Service is not { } type) continue;
            if (services.GetService(type) is not IService service) throw new InvalidOperationException($"Platform action '{a.Id}': {type.Name} is not a service of the app.");
            var info = service.Info;
            // a critical service (a step-up is one) hands out or changes what reaches beyond the app: a button of the platform can never press it (TOOL-03, AUTH-15)
            if (info.StepUp is not null || info.Danger == Danger.Critical) throw new InvalidOperationException($"Platform action '{a.Id}': {type.Name} is Critical or has a step-up, so it can never be an action.");
            if (info.Area == Area.Door) throw new InvalidOperationException($"Platform action '{a.Id}': {type.Name} is a Door service (it needs the check of an own door).");
            if (!TakesNone(type)) throw new InvalidOperationException($"Platform action '{a.Id}': {type.Name} must take None as its input (the body of the call is empty).");
            if (info.Danger == Danger.Dangerous && a.Confirm is null) throw new InvalidOperationException($"Platform action '{a.Id}': {type.Name} is Dangerous, so the action needs a Confirm text.");
        }
        foreach (var f in p.Configure)
        {
            if (!KeyPattern().IsMatch(f.Key)) throw new InvalidOperationException($"Platform setting '{f.Key}': a key of letters, digits, dot, dash and underscore.");
            if (!PlatformOptions.Types.Contains(f.Type)) throw new InvalidOperationException($"Platform setting '{f.Key}': the type is one of {string.Join(", ", PlatformOptions.Types)}.");
            if (string.IsNullOrWhiteSpace(f.Label.En)) throw new InvalidOperationException($"Platform setting '{f.Key}' needs a label.");
            if (f.Type == "select" && (f.Options.Count == 0 || f.Options.Select(o => o.Value).Distinct().Count() != f.Options.Count)) throw new InvalidOperationException($"Platform setting '{f.Key}': a select needs options, none twice.");
            if (f.Min > f.Max) throw new InvalidOperationException($"Platform setting '{f.Key}': Min is larger than Max.");
            if (f.Env is { } own && ForbiddenEnv.Any(prefix => own.StartsWith(prefix, StringComparison.Ordinal))) throw new InvalidOperationException($"Platform setting '{f.Key}': Env names a variable of the platform or the base ({string.Join(", ", ForbiddenEnv)}), which must never be shown as a setting.");
            if (f.Env is { } env && !EnvPattern().IsMatch(env)) throw new InvalidOperationException($"Platform setting '{f.Key}': Env is the name of an environment variable (capitals, digits, underscore).");
            if (f.Pattern is { } pattern) { try { _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250)); } catch (ArgumentException) { throw new InvalidOperationException($"Platform setting '{f.Key}': Pattern is not a regular expression."); } }
            if (f.Type == "secret")
            {
                if (rules.Find(SettingScope.Instance, f.Key) is not null || rules.Find(SettingScope.Person, f.Key) is not null) throw new InvalidOperationException($"Platform setting '{f.Key}': a secret is kept sealed and must not be a setting of the app (the plain settings could show it).");
            }
            else if (BaseOwned(options, f.Key)) throw new InvalidOperationException($"Platform setting '{f.Key}' belongs to the base (registration, address, trusted proxies, the AI, files, the desk): only a setting of the app's own (BaseAppOptions.Settings) can be changed by the platform.");
            else if (rules.Find(SettingScope.Instance, f.Key) is null || !options.Settings.Any(r => r.Scope == SettingScope.Instance && r.Key == f.Key)) throw new InvalidOperationException($"Platform setting '{f.Key}' is not an installation setting of the app (BaseAppOptions.Settings): the platform changes only settings the app knows (OPS-03).");
        }
    }

    /// <summary>Variables an app may never show as a setting: the platform's own and the base's (the key of the base is among them).</summary>
    private static readonly string[] ForbiddenEnv = ["MAT_", "MATOS_", "MATAI_", "BASE_"];

    /// <summary>The key prefixes of the base's own settings: a setting of the app by such a name is refused as well, so no app can put one of the base in the platform's hands by a look-alike.</summary>
    private static readonly string[] BasePrefixes = ["people.", "site.address", "proxy.", "hub.", "ai.", "connect.", "outside.", "files.", "desk.", "platform."];

    /// <summary>Whether the key is one of the base's: a rule the base itself adds (the language, the address, the proxies, the registration, the AI, the files, the desk) or a name in its namespaces.</summary>
    private static bool BaseOwned(BaseAppOptions options, string key)
    {
        if (BasePrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))) return true;
        IEnumerable<SettingRule> theirs = [.. SettingRules.OfTheBaseFor(options.Languages), .. SettingRules.OfFiles, .. SettingRules.OfRegistration, .. Base.Web.Desk.DeskRules.All];
        return theirs.Any(r => r.Scope == SettingScope.Instance && r.Key == key);
    }

    private static void Unique(IEnumerable<string> keys, string what)
    {
        var list = keys.ToList();
        if (list.Distinct(StringComparer.Ordinal).Count() != list.Count) throw new InvalidOperationException($"Platform: a {what} is declared twice.");
    }

    /// <summary>Whether the service has <see cref="None"/> as its input (<c>Service&lt;None, TOut&gt;</c>).</summary>
    internal static bool TakesNone(Type service) => OutputOf(service, out _);

    /// <summary>Finds <c>Service&lt;None, TOut&gt;</c> among the base types: true with its <paramref name="output"/> type.</summary>
    internal static bool OutputOf(Type service, out Type output)
    {
        for (var b = service.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Service<,>))
            {
                var args = b.GetGenericArguments();
                output = args[1];
                return args[0] == typeof(None);
            }
        output = typeof(None);
        return false;
    }
}
