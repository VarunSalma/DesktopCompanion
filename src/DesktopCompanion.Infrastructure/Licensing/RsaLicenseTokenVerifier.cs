using System.Security.Cryptography;
using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Options;

namespace DesktopCompanion.Infrastructure.Licensing;

/// <summary>
/// Verifies commercial pack entitlement tokens formatted as:
///   &lt;base64url(utf8-json-payload)&gt;.&lt;base64url(rsa-pss-sha256-signature)&gt;
/// Fails closed when no PEM public key is configured.
/// </summary>
public sealed class RsaLicenseTokenVerifier : ILicenseTokenVerifier
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string? _publicKeyPem;

    public RsaLicenseTokenVerifier(IOptions<LicenseVerifierOptions> options)
    {
        _publicKeyPem = options.Value.PublicKeyPem;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_publicKeyPem);

    public LicenseVerificationResult Verify(EntitlementRecordDto record, DateTimeOffset utcNow)
    {
        if (!IsConfigured)
        {
            return new LicenseVerificationResult(
                IsValid: false,
                IsExpired: false,
                Reason: "No RSA public key is configured for license verification.");
        }

        if (string.IsNullOrWhiteSpace(record.SignedToken))
        {
            return new LicenseVerificationResult(false, false, "Signed entitlement token is missing.");
        }

        var parts = record.SignedToken.Split('.');
        if (parts.Length != 2)
        {
            return new LicenseVerificationResult(false, false, "Malformed entitlement token format.");
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = DecodeBase64Url(parts[0]);
            signatureBytes = DecodeBase64Url(parts[1]);
        }
        catch (FormatException)
        {
            return new LicenseVerificationResult(false, false, "Entitlement token contains invalid Base64Url data.");
        }

        bool signatureValid;
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(_publicKeyPem);
            signatureValid = rsa.VerifyData(
                payloadBytes,
                signatureBytes,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pss);
        }
        catch (CryptographicException ex)
        {
            return new LicenseVerificationResult(false, false, $"Invalid verifier public key or signature: {ex.Message}");
        }

        if (!signatureValid)
        {
            return new LicenseVerificationResult(false, false, "Entitlement token signature verification failed.");
        }

        SignedEntitlementPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SignedEntitlementPayload>(payloadBytes, SerializerOptions);
        }
        catch (JsonException)
        {
            return new LicenseVerificationResult(false, false, "Entitlement token payload is not valid JSON.");
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.EntitlementId))
        {
            return new LicenseVerificationResult(false, false, "Entitlement token payload is incomplete.");
        }

        if (!string.Equals(payload.EntitlementId, record.EntitlementId, StringComparison.OrdinalIgnoreCase))
        {
            return new LicenseVerificationResult(false, false, "Entitlement token does not match the requested entitlement ID.");
        }

        if (payload.ExpiresAtUtc.HasValue && payload.ExpiresAtUtc.Value <= utcNow)
        {
            return new LicenseVerificationResult(false, IsExpired: true, "Entitlement token has expired.");
        }

        return new LicenseVerificationResult(IsValid: true, IsExpired: false);
    }

    public static string EncodeBase64Url(ReadOnlySpan<byte> bytes)
    {
        var base64 = Convert.ToBase64String(bytes);
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static byte[] DecodeBase64Url(string input)
    {
        var normalized = input.Replace('-', '+').Replace('_', '/');
        var padding = (4 - (normalized.Length % 4)) % 4;
        if (padding > 0)
        {
            normalized = normalized.PadRight(normalized.Length + padding, '=');
        }

        return Convert.FromBase64String(normalized);
    }

    public sealed record SignedEntitlementPayload
    {
        public required string EntitlementId { get; init; }

        public string? PackId { get; init; }

        public DateTimeOffset IssuedAtUtc { get; init; }

        public DateTimeOffset? ExpiresAtUtc { get; init; }
    }
}
