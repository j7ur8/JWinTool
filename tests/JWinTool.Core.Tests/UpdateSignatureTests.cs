using System.Security.Cryptography;
using System.Text;

using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

/// <summary>
/// The manifest signature: ECDSA P-256 / SHA-256 over the raw <c>latest.json</c>
/// bytes, IEEE P1363 64-byte form, Base64 in <c>latest.json.sig</c>. The tests
/// sign with a throwaway pair so they pin the exact encoding the release script
/// has to produce, not the production key's contents.
/// </summary>
public class UpdateSignatureTests
{
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("""{"version":"1.0.1","platforms":{}}""");

    private static (string PublicKeyBase64, string SignatureBase64) Sign(byte[] payload)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = key.SignData(
            payload,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(signature));
    }

    [Fact]
    public void AcceptsASignatureMadeWithTheMatchingKey()
    {
        var (publicKey, signature) = Sign(Payload);

        Assert.True(UpdateSignature.Verify(Payload, signature, publicKey));
    }

    [Fact]
    public void AChangedByteInvalidatesTheSignature()
    {
        var (publicKey, signature) = Sign(Payload);
        var tampered = (byte[])Payload.Clone();
        tampered[0] ^= 0x01;

        Assert.False(UpdateSignature.Verify(tampered, signature, publicKey));
    }

    [Fact]
    public void AnotherKeyDoesNotVerifyTheSignature()
    {
        var (_, signature) = Sign(Payload);
        var (otherPublicKey, _) = Sign(Payload);

        Assert.False(UpdateSignature.Verify(Payload, signature, otherPublicKey));
    }

    [Fact]
    public void TheAsn1DerEncodingIsNotAccepted()
    {
        // The contract is the fixed 64-byte IEEE P1363 form; a DER-encoded
        // signature from another tool must not slip through as valid.
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var der = key.SignData(Payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

        Assert.False(UpdateSignature.Verify(Payload, Convert.ToBase64String(der), publicKey));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not base64 !!!")]
    [InlineData("AAAA")]
    public void RejectsAMissingOrMalformedSignature(string? signature)
    {
        var (publicKey, _) = Sign(Payload);

        Assert.False(UpdateSignature.Verify(Payload, signature, publicKey));
    }

    [Fact]
    public void RejectsAMissingOrMalformedPublicKey()
    {
        var (_, signature) = Sign(Payload);

        Assert.False(UpdateSignature.Verify(Payload, signature, ""));
        Assert.False(UpdateSignature.Verify(Payload, signature, "AAAA"));
    }

    [Fact]
    public void TheProductionKeyIsAValidP256PublicKey()
    {
        // The key compiled into the application has to import and be able to
        // verify a signature made with its matching private key. The private
        // half is only in the repository secret, so this only pins the shape.
        var bytes = Convert.FromBase64String(UpdateSignature.PublicKeyBase64);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(bytes, out var read);
        Assert.Equal(bytes.Length, read);
        Assert.Equal(256, key.KeySize);
    }
}
