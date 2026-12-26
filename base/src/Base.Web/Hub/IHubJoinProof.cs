namespace Base.Web;

/// <summary>
/// For a host that brings its older accounts along (Jularr): it names the person of the base that a session of the HOST'S OWN, which the host has just checked itself, belongs to. That is a proof of the account: a sign-in through the hub in the same
/// browser can then be joined to it with one press (docs/SIGN-IN-WITH-HUB.md). Register one: <c>services.AddSingleton&lt;IHubJoinProof, MyProof&gt;()</c>.
/// <para>
/// The answer is the whole proof, so check the session completely before you answer: there, not run out, not revoked, its account enabled and mapped to that person. NEVER answer from a name, a mail address, a parameter of the address or a form,
/// or anything else the browser merely says. Null: no proof. It is asked on requests of the app's own pages (the cookie may be <c>SameSite=Strict</c>), may be asked several times for one flow, and writes nothing.
/// </para>
/// </summary>
public interface IHubJoinProof
{
    ValueTask<Guid?> PersonAsync(HttpContext context, CancellationToken ct);
}

/// <summary>The one place that asks the host (none registered: no proof).</summary>
internal sealed class HubProof(IEnumerable<IHubJoinProof> proofs)
{
    private readonly IHubJoinProof? _proof = proofs.LastOrDefault();

    public async ValueTask<Guid?> HostAsync(HttpContext context) => _proof is null ? null : await _proof.PersonAsync(context, context.RequestAborted);
}
