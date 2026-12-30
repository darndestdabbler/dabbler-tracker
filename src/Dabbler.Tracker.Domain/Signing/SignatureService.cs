using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Domain.Signing;

/// <summary>
/// File-backed ECDSA P-256 signature service. On construction the service
/// loads the active PKCS#8 private key from the configured path
/// (generating one if the file is absent) and, optionally, any previously
/// active key files listed in <see cref="SigningOptions.PreviousKeyFiles"/>.
/// Every loaded key is indexed by its <c>keyId</c> (the lowercase hex of
/// the first 8 bytes of <c>SHA-256(SubjectPublicKeyInfo)</c>, stable across
/// restarts), so <see cref="Verify"/> can validate signatures produced
/// before a rotation while <see cref="Sign"/> always uses the active key.
///
/// Signatures are emitted in IEEE P-1363 r||s fixed-field concatenation
/// (64 bytes for P-256), base64-encoded — directly consumable by the
/// browser-side <c>crypto.subtle.verify("ECDSA", ...)</c> in the offline
/// verifier without DER unwrapping.
/// </summary>
public sealed class SignatureService : ISignatureService, IDisposable
{
    private readonly LoadedKey _active;
    private readonly IReadOnlyList<LoadedKey> _previous;
    private readonly Dictionary<string, LoadedKey> _byKeyId;
    private readonly object _cryptoLock = new();
    private bool _disposed;

    public SignatureService(
        IOptions<SigningOptions> options,
        ILogger<SignatureService> logger)
    {
        var opts = options.Value;

        // Relative paths resolve against the current process directory.
        var keyDir = Path.IsPathRooted(opts.KeyDirectory)
            ? opts.KeyDirectory
            : Path.GetFullPath(opts.KeyDirectory);
        Directory.CreateDirectory(keyDir);

        _active = LoadOrGenerate(Path.Combine(keyDir, opts.KeyFileName), logger);

        var previous = new List<LoadedKey>(opts.PreviousKeyFiles.Count);
        foreach (var name in opts.PreviousKeyFiles)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }
            var path = Path.Combine(keyDir, name);
            if (!File.Exists(path))
            {
                // Skip missing previous keys with a warning rather than
                // failing startup. A missing entry in the config is an
                // operator error, but failing-fast here would prevent
                // the service from coming up at all, masking the larger
                // problem and breaking new submissions too. The cost of
                // skip is that signatures bound to the missing kid will
                // not verify until the file is restored — which is
                // surfaced clearly via the warning and the published
                // JWK set omitting that kid.
                logger.LogWarning(
                    "Previous signing key '{Path}' is configured but missing; signatures bound to it will not verify until restored.",
                    path);
                continue;
            }
            previous.Add(Load(path, logger));
        }
        _previous = previous;

        _byKeyId = new Dictionary<string, LoadedKey>(StringComparer.Ordinal)
        {
            [_active.KeyId] = _active,
        };
        foreach (var k in _previous)
        {
            // A previous-key file whose kid collides with the active key
            // (operator listed the same file twice, or the same key was
            // re-rolled in) would silently shadow the active entry; keep
            // the active entry and warn. Two previous entries with the
            // same kid is also a misconfig — first wins, warn the rest.
            if (!_byKeyId.TryAdd(k.KeyId, k))
            {
                logger.LogWarning(
                    "Previous signing key '{Path}' has kid '{Kid}' that duplicates an existing entry; this file is ignored.",
                    k.FilePath, k.KeyId);
            }
        }
    }

    public string ActiveKeyId => _active.KeyId;

    public string Sign(ReadOnlySpan<byte> canonicalPayload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte[] sig;
        // ECDsa is documented as thread-safe for SignData/VerifyData in
        // .NET 8+, but RFC-tests have surfaced races on some providers in
        // the past. Keep the cheap lock; submissions are far below any
        // measurable contention threshold.
        lock (_cryptoLock)
        {
            sig = _active.Ecdsa.SignData(
                canonicalPayload,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        return Convert.ToBase64String(sig);
    }

    public bool Verify(ReadOnlySpan<byte> canonicalPayload, string signatureBase64, string keyId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_byKeyId.TryGetValue(keyId, out var loaded))
        {
            return false;
        }
        byte[] sig;
        try
        {
            sig = Convert.FromBase64String(signatureBase64);
        }
        catch (FormatException)
        {
            return false;
        }
        // P-256 IEEE P-1363 signatures are exactly 64 bytes (32-byte r ||
        // 32-byte s). Reject anything else before handing it to the
        // crypto provider — some providers raise CryptographicException
        // on short/long input rather than returning false, which
        // contradicts this method's contract of "false for any
        // malformed signature".
        if (sig.Length != 64)
        {
            return false;
        }
        try
        {
            lock (_cryptoLock)
            {
                return loaded.Ecdsa.VerifyData(
                    canonicalPayload,
                    sig,
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            }
        }
        catch (CryptographicException)
        {
            // Defense in depth: even a length-checked signature can be
            // rejected at lower layers if the encoded scalar is outside
            // [1, n-1]. Surface that as a clean false instead of an
            // exception so callers don't need to wrap every Verify call.
            return false;
        }
    }

    public SigningJwk GetActivePublicKeyJwk()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ExportJwk(_active);
    }

    public IReadOnlyList<SigningJwk> GetPublishedPublicKeyJwks()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var jwks = new List<SigningJwk>(1 + _previous.Count)
        {
            ExportJwk(_active),
        };
        foreach (var k in _previous)
        {
            // Skip duplicates that were dropped at construction so the
            // published JWK set matches the verify map (a kid that
            // appears here but cannot be used to Verify would mislead
            // the offline verifier).
            if (!_byKeyId.TryGetValue(k.KeyId, out var registered) || !ReferenceEquals(registered, k))
            {
                continue;
            }
            jwks.Add(ExportJwk(k));
        }
        return jwks;
    }

    private SigningJwk ExportJwk(LoadedKey key)
    {
        ECParameters parameters;
        lock (_cryptoLock)
        {
            parameters = key.Ecdsa.ExportParameters(includePrivateParameters: false);
        }
        // P-256 coordinates are exactly 32 bytes each (big-endian). .NET
        // exports them already left-padded to the curve size, so direct
        // base64url encoding is correct.
        var x = Base64Url(parameters.Q.X
            ?? throw new InvalidOperationException("ECDsa public X coordinate missing."));
        var y = Base64Url(parameters.Q.Y
            ?? throw new InvalidOperationException("ECDsa public Y coordinate missing."));
        return new SigningJwk(
            Kty: "EC",
            Crv: "P-256",
            X: x,
            Y: y,
            Kid: key.KeyId,
            Use: "sig",
            Alg: "ES256");
    }

    private static LoadedKey LoadOrGenerate(string keyFilePath, ILogger logger)
    {
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(keyFilePath))
        {
            var pkcs8 = File.ReadAllBytes(keyFilePath);
            try
            {
                ecdsa.ImportPkcs8PrivateKey(pkcs8, out _);
            }
            catch (CryptographicException ex)
            {
                ecdsa.Dispose();
                throw new InvalidOperationException(
                    $"Persisted signing key at '{keyFilePath}' is unreadable. " +
                    "Delete the file to generate a fresh key (this rotates the " +
                    "key id and invalidates prior signatures).", ex);
            }
            logger.LogInformation(
                "Loaded ECDSA P-256 signing key from {Path}.",
                keyFilePath);
        }
        else
        {
            // The file takes the permissions of its directory, which is
            // sufficient for dev. Operators are expected to mount the
            // KeyDirectory from a secret store in prod.
            var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
            File.WriteAllBytes(keyFilePath, pkcs8);
            logger.LogInformation(
                "Generated new ECDSA P-256 signing key at {Path}.",
                keyFilePath);
        }
        return new LoadedKey(ecdsa, ComputeKeyId(ecdsa), keyFilePath);
    }

    private static LoadedKey Load(string keyFilePath, ILogger logger)
    {
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pkcs8 = File.ReadAllBytes(keyFilePath);
        try
        {
            ecdsa.ImportPkcs8PrivateKey(pkcs8, out _);
        }
        catch (CryptographicException ex)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException(
                $"Previous signing key at '{keyFilePath}' is unreadable.", ex);
        }
        logger.LogInformation(
            "Loaded previous ECDSA P-256 signing key from {Path}.",
            keyFilePath);
        return new LoadedKey(ecdsa, ComputeKeyId(ecdsa), keyFilePath);
    }

    private static string ComputeKeyId(ECDsa ecdsa)
    {
        var spki = ecdsa.ExportSubjectPublicKeyInfo();
        var digest = SHA256.HashData(spki);
        return Convert.ToHexString(digest.AsSpan(0, 8)).ToLowerInvariant();
    }

    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _active.Ecdsa.Dispose();
        foreach (var k in _previous)
        {
            k.Ecdsa.Dispose();
        }
    }

    private sealed record LoadedKey(ECDsa Ecdsa, string KeyId, string FilePath);
}
