using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Entities;

/// <summary>
/// Domain entity representing a scheduled daily routine reminder.
/// </summary>
public sealed record Reminder
{
    public required string Id { get; init; }

    public ReminderType Type { get; init; } = ReminderType.Custom;

    public required string Title { get; init; }

    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Local time of day for Once, Daily, and Weekly schedules.
    /// </summary>
    public TimeOnly ScheduledTime { get; init; } = new(9, 0);

    public RecurrenceType Recurrence { get; init; } = RecurrenceType.Daily;

    /// <summary>
    /// Active days for Weekly reminders. When empty on a Weekly reminder, defaults to weekdays (Mon-Fri).
    /// </summary>
    public IReadOnlyList<DayOfWeek> DaysOfWeek { get; init; } = [];

    /// <summary>
    /// Repeat interval in minutes for Interval reminders.
    /// </summary>
    public int IntervalMinutes { get; init; } = 60;

    public bool IsEnabled { get; init; }

    public bool IsCustom { get; init; }

    public string? CustomAnimationKey { get; init; }

    public DateTimeOffset? NextTriggerTimeUtc { get; init; }

    public DateTimeOffset? SnoozedUntilUtc { get; init; }

    public DateTimeOffset? LastTriggeredUtc { get; init; }

    /// <summary>
    /// Returns the active effective trigger instant (snooze overrides regular next trigger when set).
    /// </summary>
    public DateTimeOffset? EffectiveTriggerTimeUtc => SnoozedUntilUtc ?? NextTriggerTimeUtc;
}
