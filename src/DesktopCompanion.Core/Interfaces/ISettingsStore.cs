using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Persists and retrieves user configuration independently of storage format.
/// </summary>
public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
