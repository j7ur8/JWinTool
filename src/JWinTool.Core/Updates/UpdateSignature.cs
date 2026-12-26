using System.Security.Cryptography;

namespace JWinTool.Core.Updates;

/// <summary>
/// Verifies the signature over <c>latest.json</c> with the update public key
/// compiled into the application.
/// </summary>
/// <remarks>
/// The signature is what makes an update tamper-proof without Authenticode
/// signing the installer: the manifest names the download URL and its SHA-256,
/// so a manifest accepted without checking who wrote it could point anywhere.
/// The release workflow signs the raw bytes of <c>latest.json</c> with the
/// matching private key held as a repository secret.
/// ECDSA P-256 / SHA-256, IEEE P1363 fixed-field concatenation (64 bytes),
/// encoded as Base64 in <c>latest.json.sig</c>.
/// </remarks>
public static class UpdateSignature
{
    /// <summary>
    /// SubjectPublicKeyInfo (DER) of the update signing key, Base64. The
    /// private half never leaves the repository secret.
    /// </summary>
    public const string PublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEyoMEN9r1PEru0lDyxDFgt9KaDr/odWBMs00WPQeAoyeU8+dKBT8H4+cwZmiXA8qqMg7N+TwAWPu9Gvo82zCQOw==";

    public static bool Verify(ReadOnlySpan<byte> data, string? signatureBase64) =>
        Verify(data, signatureBase64, PublicKeyBase64);

    public static bool Verify(ReadOnlySpan<byte> data, string? signatureBase64, string publicKeyBase64)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyBase64))
        {
            return false;
        }

        byte[] signature;
        byte[] publicKey;
        try
        {
            signature = Convert.FromBase64String(signatureBase64.Trim());
            publicKey = Convert.FromBase64String(publicKeyBase64.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        if (signature.Length != 64)
        {
            return false;
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out _);
            return key.VerifyData(
                data,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
