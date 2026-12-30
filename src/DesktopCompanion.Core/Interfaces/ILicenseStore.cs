using DesktopCompanion.Contracts.Characters;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Persists signed license/entitlement records for paid character packs.
/// </summary>
public interface ILicenseStore
{
    Task<IReadOnlyList<EntitlementRecordDto>> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(IReadOnlyList<EntitlementRecordDto> records, CancellationToken cancellationToken = default);
}
