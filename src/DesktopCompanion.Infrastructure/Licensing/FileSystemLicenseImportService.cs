using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Licensing;

/// <summary>
/// Reads a signed entitlement file (.dclic / .json), validates it against ILicenseTokenVerifier,
/// and persists it atomically into ILicenseStore only if verification succeeds.
/// </summary>
public sealed class FileSystemLicenseImportService : ILicenseImportService
{
    private const long MaxLicenseFileBytes = 64 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ILicenseStore _licenseStore;
    private readonly ILicenseTokenVerifier _tokenVerifier;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FileSystemLicenseImportService> _logger;

    public FileSystemLicenseImportService(
        ILicenseStore licenseStore,
        ILicenseTokenVerifier tokenVerifier,
        TimeProvider timeProvider,
        ILogger<FileSystemLicenseImportService> logger)
    {
        _licenseStore = licenseStore;
        _tokenVerifier = tokenVerifier;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<LicenseImportResult> ImportFromFileAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new LicenseImportResult(false, "License file was not found.");
        }

        if (!_tokenVerifier.IsConfigured)
        {
            return new LicenseImportResult(
                false,
                "Cannot verify license file because no public key PEM is configured in this build.");
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length == 0 || fileInfo.Length > MaxLicenseFileBytes)
        {
            return new LicenseImportResult(false, "License file size is invalid.");
        }

        EntitlementRecordDto? record;
        try
        {
            await using var stream = File.OpenRead(filePath);
            record = await JsonSerializer
                .DeserializeAsync<EntitlementRecordDto>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Failed to read license file '{Path}'.", filePath);
            return new LicenseImportResult(false, $"Invalid license file: {ex.Message}");
        }

        if (record is null || string.IsNullOrWhiteSpace(record.EntitlementId))
        {
            return new LicenseImportResult(false, "License file is missing a required entitlementId.");
        }

        var verification = _tokenVerifier.Verify(record, _timeProvider.GetUtcNow());
        if (!verification.IsValid)
        {
            _logger.LogWarning(
                "Rejected license import for '{EntitlementId}': {Reason}",
                record.EntitlementId,
                verification.Reason);
            return new LicenseImportResult(false, verification.Reason ?? "License verification failed.");
        }

        var existing = await _licenseStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        var updated = existing
            .Where(r => !string.Equals(r.EntitlementId, record.EntitlementId, StringComparison.OrdinalIgnoreCase))
            .Append(record)
            .OrderBy(r => r.EntitlementId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        await _licenseStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Imported verified license entitlement '{EntitlementId}'.", record.EntitlementId);

        return new LicenseImportResult(true, ErrorMessage: null, ImportedRecord: record);
    }
}
