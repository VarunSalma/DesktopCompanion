using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Fail-closed default verifier used before a production licensing backend or public key is configured.
/// Never fakes entitlement approval for paid character packs.
/// </summary>
public sealed class UnconfiguredLicenseTokenVerifier : ILicenseTokenVerifier
{
    public bool IsConfigured => false;

    public LicenseVerificationResult Verify(EntitlementRecordDto record, DateTimeOffset utcNow) =>
        new(
            IsValid: false,
            IsExpired: false,
            Reason: "No commercial license verifier is configured in this build.");
}
