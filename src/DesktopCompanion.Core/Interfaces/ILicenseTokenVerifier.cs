using DesktopCompanion.Contracts.Characters;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Cryptographically verifies a signed entitlement token issued by a commercial store or backend.
/// Replace UnconfiguredLicenseTokenVerifier when integrating your production licensing provider.
/// </summary>
public interface ILicenseTokenVerifier
{
    bool IsConfigured { get; }

    LicenseVerificationResult Verify(EntitlementRecordDto record, DateTimeOffset utcNow);
}

public sealed record LicenseVerificationResult(bool IsValid, bool IsExpired = false, string? Reason = null);
