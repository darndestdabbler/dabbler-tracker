using System.Buffers.Text;
using System.Security.Cryptography;
using Dabbler.Tracker.Domain.Signing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class SignatureServiceTests : IDisposable
{
    private static readonly byte[] Payload = CanonicalJson.Canonicalize("""{"answer":"yes","score":5}""");

    private readonly string _keyDirectory = Directory.CreateTempSubdirectory("tracker-signing-").FullName;

    public void Dispose() => Directory.Delete(_keyDirectory, recursive: true);

    private SignatureService Create(string keyFile = "active.pkcs8.bin", params string[] previousKeyFiles) =>
        new(
            Options.Create(new SigningOptions
            {
                KeyDirectory = _keyDirectory,
                KeyFileName = keyFile,
                PreviousKeyFiles = previousKeyFiles,
            }),
            NullLogger<SignatureService>.Instance);

    [Fact]
    public void Verify_SameJsonLaidOutDifferently_IsTrue()
    {
        using var service = Create();
        var signature = service.Sign(Payload);

        var sameContent = CanonicalJson.Canonicalize("""{ "score": 5, "answer": "yes" }""");

        Assert.True(service.Verify(sameContent, signature, service.ActiveKeyId));
    }

    [Theory]
    [InlineData("""{"answer":"no","score":5}""")]
    [InlineData("""{"answer":"yes","score":5.0}""")]
    [InlineData("""{"answer":"yes","score":5,"extra":null}""")]
    public void Verify_ChangedJson_IsFalse(string changed)
    {
        using var service = Create();
        var signature = service.Sign(Payload);

        Assert.False(service.Verify(CanonicalJson.Canonicalize(changed), signature, service.ActiveKeyId));
    }

    [Fact]
    public void Verify_BytesThatAreNotTheCanonicalForm_IsFalse()
    {
        using var service = Create();
        var signature = service.Sign(Payload);

        Assert.False(service.Verify("""{ "answer": "yes", "score": 5 }"""u8, signature, service.ActiveKeyId));
    }

    [Fact]
    public void Verify_UnknownKeyId_IsFalse()
    {
        using var service = Create();

        Assert.False(service.Verify(Payload, service.Sign(Payload), "0000000000000000"));
    }

    [Theory]
    [InlineData("not base64!")]
    [InlineData("")]
    [InlineData("AAAA")]
    public void Verify_MalformedSignature_IsFalse(string signature)
    {
        using var service = Create();

        Assert.False(service.Verify(Payload, signature, service.ActiveKeyId));
    }

    [Fact]
    public void Verify_AllZeroSignature_IsFalse()
    {
        using var service = Create();

        Assert.False(service.Verify(Payload, Convert.ToBase64String(new byte[64]), service.ActiveKeyId));
    }

    [Fact]
    public void ActiveKeyId_AfterRestart_IsTheSameKey()
    {
        string keyId, signature;
        using (var first = Create())
        {
            keyId = first.ActiveKeyId;
            signature = first.Sign(Payload);
        }

        using var second = Create();

        Assert.Equal(keyId, second.ActiveKeyId);
        Assert.True(second.Verify(Payload, signature, keyId));
    }

    [Fact]
    public void Verify_SignatureFromBeforeARotation_IsTrue()
    {
        string oldKeyId, signature;
        using (var before = Create("old.pkcs8.bin"))
        {
            oldKeyId = before.ActiveKeyId;
            signature = before.Sign(Payload);
        }

        using var after = Create("new.pkcs8.bin", "old.pkcs8.bin");

        Assert.NotEqual(oldKeyId, after.ActiveKeyId);
        Assert.True(after.Verify(Payload, signature, oldKeyId));
        Assert.False(after.Verify(Payload, signature, after.ActiveKeyId));
    }

    [Fact]
    public void GetPublishedPublicKeyJwks_ListsTheActiveKeyThenPreviousOnes()
    {
        string oldKeyId;
        using (var before = Create("old.pkcs8.bin"))
        {
            oldKeyId = before.ActiveKeyId;
        }

        // A missing file and a second listing of a loaded key are skipped.
        using var after = Create("new.pkcs8.bin", "missing.pkcs8.bin", "old.pkcs8.bin", "old.pkcs8.bin", "new.pkcs8.bin");

        Assert.Equal([after.ActiveKeyId, oldKeyId], after.GetPublishedPublicKeyJwks().Select(jwk => jwk.Kid));
    }

    [Fact]
    public void GetActivePublicKeyJwk_VerifiesASignatureOnItsOwn()
    {
        using var service = Create();
        var signature = Convert.FromBase64String(service.Sign(Payload));

        var jwk = service.GetActivePublicKeyJwk();

        Assert.Equal(("EC", "P-256", "sig", "ES256", service.ActiveKeyId), (jwk.Kty, jwk.Crv, jwk.Use, jwk.Alg, jwk.Kid));
        using var publicKey = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = Base64Url.DecodeFromChars(jwk.X), Y = Base64Url.DecodeFromChars(jwk.Y) },
        });
        Assert.True(publicKey.VerifyData(
            Payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Theory]
    [InlineData("bad.pkcs8.bin", null)]
    [InlineData("active.pkcs8.bin", "bad.pkcs8.bin")]
    public void Constructor_UnreadableKeyFile_IsRefused(string keyFile, string? previousKeyFile)
    {
        File.WriteAllText(Path.Combine(_keyDirectory, "bad.pkcs8.bin"), "not a key");

        var ex = Assert.Throws<InvalidOperationException>(
            () => Create(keyFile, previousKeyFile is null ? [] : [previousKeyFile]));

        Assert.Contains("bad.pkcs8.bin", ex.Message);
    }
}
