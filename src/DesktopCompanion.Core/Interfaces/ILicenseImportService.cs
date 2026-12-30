using DesktopCompanion.Contracts.Characters;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Imports a signed entitlement record file (.dclic / .json) into ILicenseStore.
/// Must verify the cryptographic signature via ILicenseTokenVerifier before persisting.
/// </summary>
public interface ILicenseImportService
{
    Task<LicenseImportResult> ImportFromFileAsync(
        string filePath,
        CancellationToken cancellationToken = default);
}

public sealed record LicenseImportResult(
    bool Succeeded,
    string? ErrorMessage = null,
    EntitlementRecordDto? ImportedRecord = null);
