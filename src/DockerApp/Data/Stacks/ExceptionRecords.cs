using System.Text.RegularExpressions;
using Base.Core;

namespace DockerApp.Stacks;

/// <summary>
/// One thing a stack may do although the check refuses it (decision 71). The same record says what a refusal NEEDS (<see cref="Below"/> false) and what the owner GRANTED. <see cref="Value"/> is, by <see cref="Kind"/>: the host path of a
/// <c>bind_mount</c> (with <see cref="Target"/>, the path in the container, and <see cref="ReadOnly"/>), the name of a <c>cap_add</c> (upper case, without <c>CAP_</c>), the path of a <c>device</c>, the value of a <c>security_opt</c>, the host
/// <c>port</c>, the <c>network_mode</c> <c>host</c>, the path of the Docker <c>socket</c>, a fixed <c>container_name</c> (decision 80), or the name of an existing external <c>network</c> the stack joins (decision 118).
/// </summary>
public sealed record StackException(string Kind, string Value, string? Target = null, bool ReadOnly = false, bool Below = false, string? Image = null)
{
    public static readonly string[] Kinds = ["bind_mount", "cap_add", "device", "security_opt", "port", "network_mode", "socket", "container_name", "network"];

    /// <summary>The words of the kind, for a text key and for the history.</summary>
    public string Short => Kind + " " + Value + (Target is null ? "" : " -> " + Target) + (ReadOnly ? " ro" : Kind == "bind_mount" ? " rw" : "") + (Below ? " and below" : "");

    /// <summary><see cref="Short"/> and the image repository the exception is for (decision 180).</summary>
    public string WithImage => Short + (Image is null ? "" : " for " + Image);

    /// <summary>The same exception for each of these repositories (what a catalog entry names has no service: it is given for every image of the file it belongs to).</summary>
    public IEnumerable<StackException> For(IEnumerable<string> repositories) => repositories.Distinct(StringComparer.Ordinal).Select(r => this with { Image = r }) is { } each && each.Any() ? each : [this];
}

/// <summary>The repository of an image: its name without tag and without digest (decision 180). <c>ghcr.io/example/app:1.2@sha256:...</c> is <c>ghcr.io/example/app</c>; a registry's port is not a tag.</summary>
public static partial class ImageRepo
{
    [GeneratedRegex(@"^[ \t-]*image:[ \t]*[""']?([^ \t""'#\r\n]+)", RegexOptions.Multiline)] private static partial Regex ImageLine();

    public static string Of(string image)
    {
        var at = image.IndexOf('@', StringComparison.Ordinal);
        var plain = at >= 0 ? image[..at] : image;
        var colon = plain.LastIndexOf(':');
        return colon > plain.LastIndexOf('/') ? plain[..colon] : plain;
    }

    /// <summary>The repositories of the <c>image:</c> lines of a Compose text as it is written (for what is not rendered: a catalog entry's file).</summary>
    public static IReadOnlyList<string> OfCompose(string compose) =>
        [.. ImageLine().Matches(compose).Select(m => Of(m.Groups[1].Value)).Where(r => r.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}

/// <summary>An exception as the table holds it.</summary>
public sealed record StackExceptionRow(Guid Id, string Stack, StackException Grant, string GrantedBy, DateTimeOffset GrantedAt, string Note);

/// <summary>What the page of a stack shows: its exceptions.</summary>
public sealed record ExceptionList(string Stack, IReadOnlyList<StackExceptionRow> Rows);

/// <summary>An exception to grant. Checks itself: every wrong field at once (FORM-02); <see cref="Grant"/> is the normalised form that is stored.</summary>
public sealed partial record NewException(string Stack, string Kind, string Value, string Target, bool ReadOnly, bool Below, string Note, string? Image = null)
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/@+-]{0,299}\z")] private static partial Regex RepositoryText();

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{0,40}\z")] private static partial Regex CapName();
    [GeneratedRegex(@"^[A-Za-z0-9_.=:/,@-]{1,200}\z")] private static partial Regex OptionText();

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}\z")] private static partial Regex ContainerName();

    /// <summary>Folders that hold the Docker socket (or the whole machine): never granted as a bind source, below or not, or a plain bind of one of them would be a way to the socket (GUARD-5).</summary>
    private static readonly HashSet<string> BroadHosts = ["/", "/var", "/run", "/var/run"];

    private static bool Absolute(string path) => path.Length is > 0 and <= 500 && path[0] == '/' && !path.Contains('\0') && !path.Any(char.IsControl);

    public Error? Check()
    {
        var v = new Validator();
        if (!StackNames.IsValid(Stack)) v.Fail("stack", Validator.NotValid);
        v.OneOf("kind", Kind, StackException.Kinds);
        v.OptionalText("note", Note, 500);
        if (!string.IsNullOrEmpty(Image) && !RepositoryText().IsMatch(Image)) v.Fail("image", Validator.NotValid);
        if (!StackException.Kinds.Contains(Kind)) return v.Error;
        var value = Value ?? "";
        switch (Kind)
        {
            case "bind_mount":
                if (!Absolute(value) || HostPath.Normalise(value) is not { } host || BroadHosts.Contains(host)) v.Fail("value", Validator.NotValid);
                if (!Absolute(Target ?? "") || HostPath.Normalise(Target!) is not { } inside || inside == "/") v.Fail("target", Validator.NotValid);
                break;
            case "socket":
            case "device":
                if (!Absolute(value) || HostPath.Normalise(value) is null) v.Fail("value", Validator.NotValid);
                break;
            case "cap_add":
                if (!CapName().IsMatch(value)) v.Fail("value", Validator.NotValid);
                break;
            case "security_opt":
                if (!OptionText().IsMatch(value)) v.Fail("value", Validator.NotValid);
                break;
            case "port":
                if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535) v.Fail("value", Validator.NotValid);
                break;
            case "container_name":
                if (!ContainerName().IsMatch(value)) v.Fail("value", Validator.NotValid);
                break;
            case "network":
                if (!ContainerName().IsMatch(value) || !ComposeCheck.NetworkGrantable(value)) v.Fail("value", Validator.NotValid);
                break;
            case "network_mode":
                if (value != "host") v.Fail("value", Validator.NotValid);
                break;
        }
        if (Kind != "bind_mount" && (ReadOnly || Below)) v.Fail("kind", Validator.NotValid);
        return v.Error;
    }

    /// <summary>What is stored: paths made plain (no <c>..</c>, no double slash, no trailing slash), a capability without <c>CAP_</c>. Call only after <see cref="Check"/> passed.</summary>
    public StackException Grant() => (Kind switch
    {
        "bind_mount" => new(Kind, HostPath.Normalise(Value)!, HostPath.Lexical(Target)!, ReadOnly, Below),
        "socket" or "device" => new(Kind, HostPath.Normalise(Value)!),
        _ => new StackException(Kind, Value),
    }) with { Image = string.IsNullOrEmpty(Image) ? null : ImageRepo.Of(Image) };
}

/// <summary>The id of an exception to remove.</summary>
public sealed record ExceptionId(Guid Id, string? Stack = null);
