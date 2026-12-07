using System.Security.Cryptography;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Exceptions;
using Fido2NetLib.Objects;
using Fido2NetLib.Serialization;

namespace Base.Accounts;

/// <summary>
/// <see cref="IPasskeys"/> with the library Fido2 (MIT, 4.x; AUTH-17). It checks origin, RP id hash, challenge, flags (user verification), signature and counter and reads CBOR and COSE keys; this file only calls it and translates its failures.
/// The configuration is made per call from the address, so a changed address holds at once.
/// </summary>
public sealed class Fido2Passkeys(AccountOptions options) : IPasskeys
{
    private IFido2 Lib(PasskeyWhere where) => new Fido2(new Fido2Configuration
    {
        RPID = where.RpId,
        RPName = options.Issuer,
        Origins = new HashSet<string>([where.Origin], StringComparer.Ordinal),
        ChallengeSize = PasskeyRules.ChallengeBytes,
        // the time window and the counter are ours: a challenge lives 5 minutes and works once, the counter is compared in the database
        TimestampDriftTolerance = 300_000,
    });

    /// <summary>
    /// The algorithms we offer when registering and allow when checking, named on purpose and not the library's default (which also knows ES384/512, PS* and RS384/512): ES256 (most devices), EdDSA and RS256 (Windows Hello with a TPM).
    /// No RS1, no weak hashes. The order is the preference.
    /// </summary>
    private static readonly PubKeyCredParam[] Algorithms = [PubKeyCredParam.ES256, PubKeyCredParam.Ed25519, PubKeyCredParam.RS256];

    private static AuthenticatorSelection Selection => new() { ResidentKey = ResidentKeyRequirement.Required, UserVerification = UserVerificationRequirement.Required };

    public (byte[] Challenge, string OptionsJson) RegistrationOptions(PasskeyWhere where, byte[] userHandle, string userName, IReadOnlyList<byte[]> exclude)
    {
        var made = Lib(where).RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = userHandle, Name = userName, DisplayName = userName },
            ExcludeCredentials = [.. exclude.Select(id => new PublicKeyCredentialDescriptor(id))],
            PubKeyCredParams = [.. Algorithms],
            AuthenticatorSelection = Selection,
            AttestationPreference = AttestationConveyancePreference.None,
        });
        return (made.Challenge, made.ToJson());
    }

    public (byte[] Challenge, string OptionsJson) AssertionOptions(PasskeyWhere where, IReadOnlyList<byte[]> allow)
    {
        var made = Lib(where).GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [.. allow.Select(id => new PublicKeyCredentialDescriptor(id))],
            UserVerification = UserVerificationRequirement.Required,
        });
        return (made.Challenge, made.ToJson());
    }

    public async Task<PasskeyNew> VerifyRegistrationAsync(PasskeyWhere where, string credentialJson, byte[] challenge, byte[] userHandle, string userName, Func<byte[], Task<bool>> isUnique, CancellationToken ct)
    {
        try
        {
            var response = JsonSerializer.Deserialize(credentialJson, PasskeyJson.Default.AuthenticatorAttestationRawResponse) ?? throw new PasskeyRejectedException("empty answer");
            // the options as we gave them out (the challenge is the stored one, not the browser's)
            var original = new CredentialCreateOptions
            {
                Challenge = challenge,
                Rp = new PublicKeyCredentialRpEntity(where.RpId, options.Issuer, null),
                User = new Fido2User { Id = userHandle, Name = userName, DisplayName = userName },
                PubKeyCredParams = [.. Algorithms],
                AuthenticatorSelection = Selection,
                Attestation = AttestationConveyancePreference.None,
                ExcludeCredentials = [],
            };
            var made = await Lib(where).MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = response,
                OriginalOptions = original,
                IsCredentialIdUniqueToUserCallback = async (args, _) => await isUnique(args.CredentialId),
            }, ct);
            return new PasskeyNew(made.Id, made.PublicKey, made.SignCount, made.AaGuid, made.IsBackupEligible, made.IsBackedUp);
        }
        catch (Fido2VerificationException e) { throw new PasskeyRejectedException(e.Message); }
        catch (JsonException e) { throw new PasskeyRejectedException("answer not readable: " + e.Message); }
    }

    public async Task<PasskeyProof> VerifyAssertionAsync(PasskeyWhere where, string credentialJson, byte[] challenge, byte[] publicKey, uint storedCounter, byte[] ownerHandle, CancellationToken ct)
    {
        try
        {
            var response = JsonSerializer.Deserialize(credentialJson, FidoModelSerializerContext.Default.AuthenticatorAssertionRawResponse) ?? throw new PasskeyRejectedException("empty answer");
            var original = new AssertionOptions { Challenge = challenge, RpId = where.RpId, UserVerification = UserVerificationRequirement.Required, AllowCredentials = [] };
            var result = await Lib(where).MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = response,
                OriginalOptions = original,
                StoredPublicKey = publicKey,
                StoredSignatureCounter = storedCounter,
                IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(CryptographicOperations.FixedTimeEquals(args.UserHandle, ownerHandle)),
            }, ct);
            return new PasskeyProof(result.CredentialId, result.SignCount, result.IsBackedUp);
        }
        catch (Fido2VerificationException e) { throw new PasskeyRejectedException(e.Message, clone: e.Code == Fido2ErrorCode.InvalidSignCount); }
        catch (JsonException e) { throw new PasskeyRejectedException("answer not readable: " + e.Message); }
    }
}

/// <summary>JSON of the registration answer without reflection (the host may run without it): the library brings no context of its own for it.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(AuthenticatorAttestationRawResponse))]
internal sealed partial class PasskeyJson : System.Text.Json.Serialization.JsonSerializerContext;
