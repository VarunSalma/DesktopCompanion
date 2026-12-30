using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Default entitlement policy for the foundation phase:
/// free built-in characters are always entitled; premium character packs require a future licensing provider.
/// </summary>
public sealed class DefaultCharacterEntitlementService : ICharacterEntitlementService
{
    public Task<CharacterEntitlementResult> CheckEntitlementAsync(
        CharacterDefinition character,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (character.Tier == CharacterTier.Free)
        {
            return Task.FromResult(new CharacterEntitlementResult(
                character.Id,
                IsEntitled: true,
                CharacterLicenseStatus.Entitled));
        }

        return Task.FromResult(new CharacterEntitlementResult(
            character.Id,
            IsEntitled: false,
            CharacterLicenseStatus.RequiresPurchase,
            "Premium character pack licensing is not configured in this foundation build."));
    }
}
