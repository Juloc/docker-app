using System.Net;
using Base.Core;
using Base.Web.Net;

namespace Base.Paperless;

/// <summary>
/// Where a call goes and who it speaks for: the address of the Paperless (as <see cref="PaperlessAddress.Parse"/> gives it) and the API token. <paramref name="OwnExceptions"/> are networks an administrator allows although
/// they are networks of this server. The token is plain here and is never written anywhere: <see cref="ToString"/> hides it.
/// </summary>
public sealed record PaperlessTarget(Uri Address, string Token, string? OwnExceptions = null)
{
    public override string ToString() => $"PaperlessTarget {{ Address = {Address.GetLeftPart(UriPartial.Authority)}, Token = *** }}";
}

/// <summary>
/// The address rules of the reader, all of base's <see cref="Outbound"/>: a Paperless may be in the own network (plain http only there) but never this server, its own networks (unless an administrator allows them),
/// link-local or cloud metadata. Checked when the address is typed and again on what the name resolves to when the socket connects.
/// </summary>
public static class PaperlessAddress
{
    public const int MaxLength = 300;

    public static OutboundRules Rules(string? ownExceptions = null) =>
        new(AllowPrivate: true, AllowLiterals: true, AllowLocalNames: true, BlockOwn: true,
            OwnExceptions: Outbound.ParseNetworks(ownExceptions) is { Ok: true } networks ? networks.Value : null);

    /// <summary>The address as it is kept: http or https, no user, no query, no fragment, the path ending in a slash (a Paperless may sit under a sub-path); else why not.</summary>
    public static Result<Uri> Parse(string? text, string? ownExceptions = null) => Shape(text, Rules(ownExceptions));

    /// <summary>The form of a typed address, for a setting: the same, but the own networks are judged later (where their exceptions are known).</summary>
    internal static Result<Uri> Form(string? text) => Shape(text, Rules() with { BlockOwn = false });

    private static Result<Uri> Shape(string? text, OutboundRules rules)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) return Error.Invalid(PaperlessCodes.Address, "This address is not allowed.");
        var checkedAddress = Outbound.CheckAddress(text, rules);
        if (!checkedAddress.Ok) return checkedAddress.Error!;
        var uri = checkedAddress.Value;
        var host = uri.DnsSafeHost;
        // this machine, whatever it is written as
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)))
            return Error.Invalid(PaperlessCodes.Address, "This address is not allowed.");
        var builder = new UriBuilder(uri) { Query = "", Fragment = "" };
        if (!builder.Path.EndsWith('/')) builder.Path += "/";
        return builder.Uri;
    }
}
