using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Represents an active or queued reminder occurrence presented inside the speech bubble.
/// </summary>
public sealed record ActiveReminderOccurrence(
    Reminder Reminder,
    string DisplayIcon,
    string DisplayTitle,
    string DisplayMessage,
    string? RequestedAnimationKey,
    string AnimationFallbackNote,
    bool IsTestPreview,
    DateTimeOffset TriggeredAtUtc);

/// <summary>
/// FIFO queue ensuring simultaneous reminders appear one at a time without overlapping bubbles.
/// </summary>
public interface IReminderQueueService
{
    ActiveReminderOccurrence? Current { get; }

    int PendingCount { get; }

    event EventHandler? QueueChanged;

    bool Enqueue(ActiveReminderOccurrence occurrence);

    ActiveReminderOccurrence? CompleteCurrentAndAdvance();

    void Clear();
}
