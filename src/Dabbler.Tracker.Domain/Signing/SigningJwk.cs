namespace Dabbler.Tracker.Domain.Signing;

/// <summary>
/// JWK (RFC 7517) representation of an ECDSA P-256 signing public key.
/// Coordinates are base64url-encoded (no padding) per RFC 7518 §6.2.1.
/// </summary>
public sealed record SigningJwk(
    string Kty,
    string Crv,
    string X,
    string Y,
    string Kid,
    string Use,
    string Alg);
