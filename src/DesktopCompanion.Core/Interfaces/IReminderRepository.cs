using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Persists daily routine reminders locally outside compiled binaries.
/// </summary>
public interface IReminderRepository
{
    Task<IReadOnlyList<Reminder>> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(IReadOnlyList<Reminder> reminders, CancellationToken cancellationToken = default);
}
