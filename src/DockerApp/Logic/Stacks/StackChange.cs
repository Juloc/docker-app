using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>
/// One change of a stack's settings, as a window asks for it. <see cref="What"/>: <c>var.add</c>, <c>var.set</c>, <c>var.remove</c>, <c>var.reach</c>, <c>storage.add</c>, <c>storage.remove</c>, <c>port.set</c> (no index: a new one),
/// <c>port.remove</c>, <c>program</c>. <see cref="Service"/> is null for a variable of no service and <c>*</c> for every service.
/// </summary>
public sealed record SettingChange(string What, string? Service = null, string? Name = null, string? Value = null, int? Index = null, string? Source = null, string? Target = null, bool ReadOnly = false,
    string? Host = null, string? Container = null, bool OwnOnly = false, string? Image = null, string? Restart = null);

/// <summary>The file and the .env after the change, or why nothing is changed (a code of <c>err.</c>, with the field of the window it belongs to).</summary>
public sealed record ChangedStack(string? Compose, string? Env, string? Problem = null, string? Field = null);

/// <summary>
/// The changes of the settings page, PURE: where a value is stored is the app's business, not the person's. A value that stands in .env is written there, one in the file stays in the file, a new secret goes into .env and the file refers to it
/// (decision 258); only the line that is changed is touched.
/// </summary>
public static partial class StackChanger
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z")] private static partial Regex PlaceName();

    private static ChangedStack No(string problem, string? field = null) => new(null, null, problem, field);

    public static ChangedStack Apply(string compose, string env, SettingChange change)
    {
        if (EnvFile.Parse(env).Why is not null && change.What.StartsWith("var.", StringComparison.Ordinal)) return No("env_text_only");
        var made = change.What switch
        {
            "var.add" => Add(compose, env, change),
            "var.set" => Set(compose, env, change),
            "var.remove" => Remove(compose, env, change),
            "var.reach" => Reach(compose, env, change),
            "storage.add" => AddStorage(compose, env, change),
            "storage.set" => SetStorage(compose, env, change),
            "storage.remove" => Line(compose, env, change.Service, ListField.Volumes, change.Index, null),
            "port.set" => Port(compose, env, change),
            "port.remove" => Line(compose, env, change.Service, ListField.Ports, change.Index, null),
            "program" => Program(compose, env, change),
            _ => No("invalid"),
        };
        return made.Problem is null && made.Compose == compose && made.Env == env ? No("env_unchanged") : made;
    }

    private static ChangedStack Line(string compose, string env, string? service, ListField field, int? index, string? value) =>
        ComposeModel.Parse(compose).Model is not { } model ? No("text_only")
        : service is not null && index is not null && model.WithItem(service, field, index, value) is { } text ? new(text, env) : No("not_editable");

    private static string? Written(string env, string name, string value) => EnvFile.Set(EnvFile.IsBlank(env) ? EnvFile.Header : env, name, value);

    private static ChangedStack Add(string compose, string env, SettingChange c)
    {
        if (!EnvFile.ValidName(c.Name)) return No("invalid", "name");
        if (!EnvFile.ValidValue(c.Value ?? "")) return No("invalid", "value");
        var model = ComposeModel.Parse(compose).Model;
        if (EnvFile.Parse(env).Vars.Any(v => v.Name == c.Name) || model is not null && model.Services.Any(s => (c.Service is null or "*" || s.Name == c.Service) && s.Environment.Value.Any(e => e.Name == c.Name)))
            return No("env_name_taken", "name");
        var referred = ComposeModel.Refer(compose, c.Name!, c.Service);
        if (referred.Problem is { } problem) return No(problem, "service");
        return Written(env, c.Name!, c.Value ?? "") is { } next ? new(referred.Text, next) : No("invalid", "value");
    }

    private static ChangedStack Set(string compose, string env, SettingChange c)
    {
        var value = c.Value ?? "";
        if (c.Name is not { Length: > 0 and <= 128 } name || !EnvFile.ValidValue(value)) return No("invalid", "value");
        var model = ComposeModel.Parse(compose).Model;
        var service = model?.Services.FirstOrDefault(s => s.Name == c.Service);
        var values = StackSettingsReader.Env(env);
        if (service?.Environment.Value.FirstOrDefault(e => e.Name == name) is not { } entry)
        {
            // a variable of .env that no service lists
            if (!values.ContainsKey(name)) return No("not_found");
            return Written(env, name, value) is { } only ? new(compose, only) : No("invalid", "value");
        }
        var raw = entry.Value;
        var from = raw is null ? (values.ContainsKey(name) ? name : null) : StackSettingsReader.ReferredName(raw);
        if (from is not null) return Written(env, from, value) is { } set ? new(compose, set) : No("invalid", "value");
        if (raw is not null && value == ComposeModel.Shown(raw)) return new(compose, env);
        var typed = model!.Typed([new ServiceEdit(service.Name, Environment: [new(name, value)])], env);
        if (typed.Edits[0].Environment![0].Value is not { } written || model.WithItem(service.Name, ListField.Environment, null, written, name) is not { } text) return No("not_editable", "value");
        var next = env;
        foreach (var setting in typed.Settings)
            if (Written(next, setting.Name, setting.Value) is { } added) next = added;
            else return No("invalid", "value");
        return new(text, next);
    }

    private static ChangedStack Remove(string compose, string env, SettingChange c)
    {
        if (c.Name is not { } name) return No("invalid");
        var model = ComposeModel.Parse(compose).Model;
        var entry = model?.Services.FirstOrDefault(s => s.Name == c.Service)?.Environment.Value.FirstOrDefault(e => e.Name == name);
        if (entry is null)
        {
            if (!StackSettingsReader.Env(env).ContainsKey(name)) return No("not_found");
            var without = ComposeModel.Unrefer(compose, name);
            return EnvFile.Remove(env, name) is { } gone ? new(without, gone) : No("invalid");
        }
        var from = entry.Value is null ? name : StackSettingsReader.ReferredName(entry.Value);
        if (model!.WithItem(c.Service!, ListField.Environment, null, null, name) is not { } text) return No("not_editable");
        // the value in .env goes with the last line that names it
        if (from is null || !StackSettingsReader.Env(env).ContainsKey(from) || ComposeModel.Naming(text, from).Count > 0) return new(text, env);
        return EnvFile.Remove(env, from) is { } rest ? new(text, rest) : No("invalid");
    }

    private static ChangedStack Reach(string compose, string env, SettingChange c)
    {
        if (c.Name is not { } name || !StackSettingsReader.Env(env).ContainsKey(name)) return No("not_found");
        var referred = ComposeModel.Refer(compose, name, c.Service);
        return referred.Problem is { } problem ? No(problem, "service") : new(referred.Text, env);
    }

    private static ChangedStack AddStorage(string compose, string env, SettingChange c)
    {
        var source = (c.Source ?? "").Trim();
        var target = (c.Target ?? "").Trim();
        var folder = source.StartsWith('/');
        if (!folder && !PlaceName().IsMatch(source) || source.Contains(':') || source.Contains('$')) return No("invalid", folder ? "path" : "name");
        if (!target.StartsWith('/') || target.Length < 2 || target.Contains(':') || target.Contains('$')) return No("invalid", "target");
        if (ComposeModel.Parse(compose).Model is not { } model) return No("text_only");
        if (model.Services.FirstOrDefault(s => s.Name == c.Service) is not { } service || !service.Volumes.Editable) return No("not_editable", "service");
        if (service.Volumes.Value.Any(v => StackSettingsReader.Split(v) is { Count: > 1 } p && p[1] == target)) return No("target_taken", "target");
        if (model.WithItem(service.Name, ListField.Volumes, null, source + ":" + target + (c.ReadOnly ? ":ro" : "")) is not { } text) return No("not_editable", "service");
        if (!folder) text = ComposeModel.Parse(text).Model?.Declare(source);
        return text is null ? No("volumes_not_editable") : new(text, env);
    }

    // the place in the container and "read only" of a mount that is there; where it comes from and its other options stay
    private static ChangedStack SetStorage(string compose, string env, SettingChange c)
    {
        var target = (c.Target ?? "").Trim();
        if (!target.StartsWith('/') || target.Length < 2 || target.Contains(':') || target.Contains('$')) return No("invalid", "target");
        if (ComposeModel.Parse(compose).Model is not { } model) return No("text_only");
        if (model.Services.FirstOrDefault(s => s.Name == c.Service) is not { } service || !service.Volumes.Editable || c.Index is not { } at || at < 0 || at >= service.Volumes.Value.Count) return No("not_found");
        var parts = StackSettingsReader.Split(service.Volumes.Value[at]);
        if (parts.Count < 2) return No("not_editable");
        if (service.Volumes.Value.Where((_, i) => i != at).Any(v => StackSettingsReader.Split(v) is { Count: > 1 } p && p[1] == target)) return No("target_taken", "target");
        var was = parts.Count > 2 ? parts[2].Split(',').ToList() : [];
        if (c.ReadOnly == was.Contains("ro") && target == parts[1]) return new(compose, env);
        var options = was.Where(o => o is not ("ro" or "rw")).ToList();
        if (c.ReadOnly) options.Insert(0, "ro");
        var item = parts[0] + ":" + target + (options.Count > 0 ? ":" + string.Join(',', options) : "");
        return model.WithItem(service.Name, ListField.Volumes, at, item) is { } text ? new(text, env) : No("not_editable");
    }

    private static ChangedStack Port(string compose, string env, SettingChange c)
    {
        var host = (c.Host ?? "").Trim();
        var container = (c.Container ?? "").Trim();
        if (host.Length > 0 && !StackSettingsReader.PortNumber(host)) return No("invalid", "host");
        if (!StackSettingsReader.PortNumber(container)) return No("invalid", "container");
        if (ComposeModel.Parse(compose).Model is not { } model) return No("text_only");
        if (model.Services.FirstOrDefault(s => s.Name == c.Service) is not { } service || !service.Ports.Editable) return No("not_editable", "service");
        (string Address, string Host, string Container, string Protocol) was = ("", "", "", "");
        if (c.Index is { } at)
        {
            if (at < 0 || at >= service.Ports.Value.Count || StackSettingsReader.Port(service.Ports.Value[at]) is not { } p) return No("not_found");
            was = p;
        }
        var values = StackSettingsReader.Env(env);
        var next = env;
        // a number that stands in .env is changed there
        string Part(string typed, string old)
        {
            if (StackSettingsReader.ReferredName(old) is not { } name || typed.Length == 0) return typed;
            if (typed != StackSettingsReader.Resolve(old, values)) next = Written(next, name, typed) ?? next;
            return old;
        }
        var own = was.Address is "127.0.0.1" or "[::1]";
        var address = c.Index is not null && c.OwnOnly == own ? was.Address : c.OwnOnly ? "127.0.0.1" : "";
        if (address.Length > 0 && host.Length == 0) return No("invalid", "host");
        var (machine, inside) = (Part(host, was.Host), Part(container, was.Container));
        var item = (address.Length > 0 ? address + ":" : "") + (machine.Length > 0 ? machine + ":" : "") + inside + (was.Protocol.Length > 0 ? "/" + was.Protocol : "");
        if (c.Index is not null && item == service.Ports.Value[c.Index.Value]) return new(compose, next);
        return model.WithItem(service.Name, ListField.Ports, c.Index, item) is { } text ? new(text, next) : No("not_editable", "service");
    }

    private static ChangedStack Program(string compose, string env, SettingChange c)
    {
        if (ComposeModel.Parse(compose).Model is not { } model) return No("text_only");
        if (model.Services.FirstOrDefault(s => s.Name == c.Service) is not { } service) return No("not_found");
        var values = StackSettingsReader.Env(env);
        var next = env;
        var image = c.Image?.Trim();
        // an image written with a reference (a version in .env) keeps it while nothing was changed
        if (image == StackSettingsReader.Resolve(service.Image.Value, values)) image = null;
        var restart = c.Restart == service.Restart.Value ? null : c.Restart;
        var made = model.Apply([new ServiceEdit(service.Name, Image: image, Restart: restart)]);
        return made.Text is { } text ? new(text, next) : No(made.Code == "required" ? "required" : "invalid", made.Field);
    }

    /// <summary>Whether the second image is an older version than the first one: the same repository, both tags read as versions.</summary>
    public static bool Older(string from, string to)
    {
        static (string Repo, int[] Version)? Read(string image)
        {
            var at = image.IndexOf('@');
            if (at >= 0) image = image[..at];
            var colon = image.LastIndexOf(':');
            if (colon < 0 || image.IndexOf('/', colon) >= 0) return null;
            var m = VersionTag().Match(image[(colon + 1)..]);
            return m.Success && m.Groups["n"].Value.Split('.') is var n && n.All(p => p.Length < 9) ? (image[..colon], [.. n.Select(p => int.Parse(p, System.Globalization.CultureInfo.InvariantCulture))]) : null;
        }
        if (Read(from) is not { } a || Read(to) is not { } b || a.Repo != b.Repo) return false;
        for (var i = 0; i < Math.Max(a.Version.Length, b.Version.Length); i++)
        {
            var (x, y) = (i < a.Version.Length ? a.Version[i] : 0, i < b.Version.Length ? b.Version[i] : 0);
            if (x != y) return y < x;
        }
        return false;
    }

    [GeneratedRegex(@"^v?(?<n>[0-9]+(?:\.[0-9]+)*)(?:[-+_].*)?\z")] private static partial Regex VersionTag();
}
