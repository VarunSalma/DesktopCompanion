using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Determines whether the user may activate a free or future paid premium character pack.
/// Replace the default implementation with a store/licensing adapter in commercial releases.
/// </summary>
public interface ICharacterEntitlementService
{
    Task<CharacterEntitlementResult> CheckEntitlementAsync(
        CharacterDefinition character,
        CancellationToken cancellationToken = default);
}

public sealed record CharacterEntitlementResult(
    string CharacterId,
    bool IsEntitled,
    CharacterLicenseStatus Status,
    string? Reason = null);
