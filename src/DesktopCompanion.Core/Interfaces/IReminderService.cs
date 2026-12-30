using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Orchestrates daily routine reminder persistence, scheduling, duplicate-free triggering,
/// test previews, and Done / Snooze / Dismiss actions.
/// </summary>
public interface IReminderService : IAsyncDisposable
{
    IReadOnlyList<Reminder> Reminders { get; }

    event EventHandler<IReadOnlyList<Reminder>>? RemindersChanged;

    event EventHandler<ActiveReminderOccurrence>? ReminderTriggered;

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    Task<Reminder> SaveReminderAsync(Reminder reminder, CancellationToken cancellationToken = default);

    Task DeleteCustomReminderAsync(string reminderId, CancellationToken cancellationToken = default);

    Task SetEnabledAsync(string reminderId, bool isEnabled, CancellationToken cancellationToken = default);

    Task TestReminderAsync(string reminderId, CancellationToken cancellationToken = default);

    Task CompleteCurrentAsync(CancellationToken cancellationToken = default);

    Task SnoozeCurrentAsync(int minutes, CancellationToken cancellationToken = default);

    Task DismissCurrentAsync(CancellationToken cancellationToken = default);
}
