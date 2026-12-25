namespace Dabbler.Tracker.Domain.Signing;

/// <summary>
/// Server-side signing of canonical payloads (see <see cref="CanonicalJson"/>).
/// The active key id is stored beside each signature, so a verifier can pick
/// the matching public key from <see cref="GetPublishedPublicKeyJwks"/>.
/// </summary>
public interface ISignatureService
{
    /// <summary>
    /// Stable identifier for the active key; first 8 bytes of the SHA-256
    /// digest of the X.509 SubjectPublicKeyInfo, lowercase hex-encoded.
    /// </summary>
    string ActiveKeyId { get; }

    /// <summary>
    /// Sign the supplied canonical payload bytes with ECDSA P-256
    /// (SHA-256 hash, IEEE P-1363 r||s fixed-field concatenation). The
    /// returned string is the base64-encoded 64-byte signature, suitable
    /// for direct verification via <c>crypto.subtle.verify("ECDSA", ...)</c>.
    /// </summary>
    string Sign(ReadOnlySpan<byte> canonicalPayload);

    /// <summary>
    /// Verify a previously produced signature against the supplied
    /// canonical payload. Returns <c>false</c> for any of: unknown
    /// <paramref name="keyId"/>, malformed base64, signature mismatch.
    /// </summary>
    bool Verify(ReadOnlySpan<byte> canonicalPayload, string signatureBase64, string keyId);

    /// <summary>
    /// The active public key as a JWK; suitable for callers that only
    /// need the current key.
    /// </summary>
    SigningJwk GetActivePublicKeyJwk();

    /// <summary>
    /// All published public keys as JWKs — the active key first, then any
    /// previously active keys in declared order, so a verifier can still
    /// check signatures made before a rotation.
    /// </summary>
    IReadOnlyList<SigningJwk> GetPublishedPublicKeyJwks();
}
