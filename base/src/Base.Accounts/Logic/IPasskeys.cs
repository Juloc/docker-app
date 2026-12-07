namespace Base.Accounts;

/// <summary>
/// The seam to a WebAuthn library (AUTH-17, CODE-02). Everything cryptographic and everything of the protocol (origin, RP id hash, challenge, flags, signature, counter, CBOR) stands behind it; the base writes none of it (CODE-03). Swapping the library
/// touches only <see cref="Fido2Passkeys"/>. Options and answers go to and fro as JSON text.
/// </summary>
public interface IPasskeys
{
    /// <summary>A new challenge (32 bytes) and the options of a registration: a resident key and user verification required, no attestation, the person's own passkeys excluded.</summary>
    (byte[] Challenge, string OptionsJson) RegistrationOptions(PasskeyWhere where, byte[] userHandle, string userName, IReadOnlyList<byte[]> exclude);

    /// <summary>A new challenge and the options of a sign-in or confirmation: user verification required; with an empty <paramref name="allow"/> any passkey of this address may answer.</summary>
    (byte[] Challenge, string OptionsJson) AssertionOptions(PasskeyWhere where, IReadOnlyList<byte[]> allow);

    Task<PasskeyNew> VerifyRegistrationAsync(PasskeyWhere where, string credentialJson, byte[] challenge, byte[] userHandle, string userName, Func<byte[], Task<bool>> isUnique, CancellationToken ct);

    /// <param name="ownerHandle">The user handle of the person the credential id belongs to; the answer must carry it.</param>
    Task<PasskeyProof> VerifyAssertionAsync(PasskeyWhere where, string credentialJson, byte[] challenge, byte[] publicKey, uint storedCounter, byte[] ownerHandle, CancellationToken ct);
}
