using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Evaluates character activation entitlements:
/// - Free characters are always entitled.
/// - Premium characters require a matching record in ILicenseStore verified by ILicenseTokenVerifier.
/// </summary>
public sealed class LicenseAwareCharacterEntitlementService : ICharacterEntitlementService
{
    private readonly ILicenseStore _licenseStore;
    private readonly ILicenseTokenVerifier _tokenVerifier;
    private readonly TimeProvider _timeProvider;

    public LicenseAwareCharacterEntitlementService(
        ILicenseStore licenseStore,
        ILicenseTokenVerifier tokenVerifier,
        TimeProvider? timeProvider = null)
    {
        _licenseStore = licenseStore;
        _tokenVerifier = tokenVerifier;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<CharacterEntitlementResult> CheckEntitlementAsync(
        CharacterDefinition character,
        CancellationToken cancellationToken = default)
    {
        if (character.Tier == CharacterTier.Free)
        {
            return new CharacterEntitlementResult(
                character.Id,
                IsEntitled: true,
                CharacterLicenseStatus.Entitled);
        }

        if (!_tokenVerifier.IsConfigured)
        {
            return new CharacterEntitlementResult(
                character.Id,
                IsEntitled: false,
                CharacterLicenseStatus.VerificationUnavailable,
                "Premium pack verification is not configured yet.");
        }

        var requiredId = character.RequiredEntitlementId ?? character.PackId ?? character.Id;
        var records = await _licenseStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        var match = records.FirstOrDefault(r =>
            string.Equals(r.EntitlementId, requiredId, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            return new CharacterEntitlementResult(
                character.Id,
                IsEntitled: false,
                CharacterLicenseStatus.RequiresPurchase,
                $"No entitlement record found for '{requiredId}'.");
        }

        var verification = _tokenVerifier.Verify(match, _timeProvider.GetUtcNow());
        if (verification.IsExpired)
        {
            return new CharacterEntitlementResult(
                character.Id,
                IsEntitled: false,
                CharacterLicenseStatus.Expired,
                verification.Reason ?? "License entitlement has expired.");
        }

        if (!verification.IsValid)
        {
            return new CharacterEntitlementResult(
                character.Id,
                IsEntitled: false,
                CharacterLicenseStatus.RequiresPurchase,
                verification.Reason ?? "License entitlement could not be verified.");
        }

        return new CharacterEntitlementResult(
            character.Id,
            IsEntitled: true,
            CharacterLicenseStatus.Entitled);
    }
}
