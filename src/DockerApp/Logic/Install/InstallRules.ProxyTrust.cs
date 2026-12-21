namespace DockerApp.Install;

/// <summary>
/// The line a base app behind the proxy needs (decision 198): the base believes <c>X-Forwarded-*</c> only from a named proxy, and Caddy's alias on the external network <c>proxy</c> is <c>caddy</c>. Pure text work on a Compose file, line by line like
/// <see cref="StoreEntryRules.Compose"/>.
/// </summary>
public static partial class InstallRules
{
    public const string ProxyTrustedName = "BASE_PROXY_TRUSTED";
    public const string ProxyTrustedValue = "caddy";

    /// <summary>
    /// Adds <c>BASE_PROXY_TRUSTED: caddy</c> (<c>- BASE_PROXY_TRUSTED=caddy</c> in a list) to the environment of <paramref name="service"/>. A value the file already has stays (whatever it is), a missing <c>environment</c> block is made, and the text comes back
    /// as it is when the service is not there, has a tab, or its <c>environment</c> is not a block (flow style).
    /// </summary>
    public static string WithProxyTrusted(string compose, string service)
    {
        if (compose.Contains('\t', StringComparison.Ordinal)) return compose;
        var eol = compose.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = compose.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var servicesAt = lines.FindIndex(l => l.TrimEnd() == "services:");
        if (servicesAt < 0) return compose;
        var svc = StoreExport.Services(lines).FirstOrDefault(s => s.Name == service);
        if (svc.Name is null) return compose;
        var unit = Math.Max(StoreExport.ChildIndent(lines, servicesAt) - StoreExport.Indent(lines[servicesAt]), 2);
        var inner = Math.Max(StoreExport.ChildIndent(lines, svc.Start), 1);
        var envAt = StoreExport.FindKey(lines, svc.Start, svc.End, inner, "environment");
        if (envAt < 0)
        {
            lines.InsertRange(svc.Start + 1, [new string(' ', inner) + "environment:", new string(' ', inner + unit) + ProxyTrustedName + ": " + ProxyTrustedValue]);
            return string.Join(eol, lines);
        }
        if (lines[envAt].Trim() != "environment:") return compose;
        var end = StoreExport.BlockEnd(lines, envAt);
        var body = Enumerable.Range(envAt + 1, Math.Max(end - envAt - 1, 0)).Select(i => lines[i]).Where(l => !StoreExport.Blank(l)).ToList();
        if (body.Any(l => EnvKey(l) == ProxyTrustedName)) return compose;
        var list = body.Count > 0 && body[0].TrimStart().StartsWith('-');
        var pad = new string(' ', body.Count > 0 ? StoreExport.Indent(body[0]) : inner + unit);
        lines.Insert(envAt + 1, list ? pad + "- " + ProxyTrustedName + "=" + ProxyTrustedValue : pad + ProxyTrustedName + ": " + ProxyTrustedValue);
        return string.Join(eol, lines);
    }

    /// <summary>The name of an environment line (<c>NAME: v</c>, <c>- NAME=v</c>, quoted or not).</summary>
    private static string EnvKey(string line) => line.Trim().TrimStart('-').Trim().Trim('"', '\'').Split('=', ':')[0].Trim();

    /// <summary>Whether <paramref name="service"/> has <paramref name="name"/> in its <c>environment</c> block (map or list).</summary>
    public static bool ServiceHasEnv(string compose, string service, string name)
    {
        var lines = compose.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var svc = StoreExport.Services(lines).FirstOrDefault(s => s.Name == service);
        if (svc.Name is null) return false;
        var at = StoreExport.FindKey(lines, svc.Start, svc.End, Math.Max(StoreExport.ChildIndent(lines, svc.Start), 1), "environment");
        if (at < 0 || lines[at].Trim() != "environment:") return false;
        return Enumerable.Range(at + 1, Math.Max(StoreExport.BlockEnd(lines, at) - at - 1, 0)).Any(i => !StoreExport.Blank(lines[i]) && EnvKey(lines[i]) == name);
    }

    /// <summary>Whether <paramref name="service"/> joins the network <c>proxy</c> (a list or a map under its <c>networks</c>): the service that sits behind the proxy.</summary>
    public static bool JoinsProxy(string compose, string service)
    {
        var lines = compose.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var svc = StoreExport.Services(lines).FirstOrDefault(s => s.Name == service);
        if (svc.Name is null) return false;
        var at = StoreExport.FindKey(lines, svc.Start, svc.End, Math.Max(StoreExport.ChildIndent(lines, svc.Start), 1), "networks");
        if (at < 0 || lines[at].Trim() != "networks:") return false;
        return Enumerable.Range(at + 1, Math.Max(StoreExport.BlockEnd(lines, at) - at - 1, 0)).Any(i => lines[i].Trim().TrimStart('-').Trim().TrimEnd(':') == "proxy");
    }
}
