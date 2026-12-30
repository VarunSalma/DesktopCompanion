namespace DesktopCompanion.Contracts.Reminders;

/// <summary>
/// Persisted contract for a single daily routine reminder stored in reminders.json.
/// </summary>
public sealed record ReminderDto
{
    public required string Id { get; init; }

    public string Type { get; init; } = "Custom";

    public required string Title { get; init; }

    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Local time of day in HH:mm format (used for Once, Daily, and Weekly reminders).
    /// </summary>
    public string ScheduledTime { get; init; } = "09:00";

    /// <summary>
    /// Expected values: "Once", "Daily", "Weekly", "Interval".
    /// </summary>
    public string Recurrence { get; init; } = "Daily";

    /// <summary>
    /// Days of week for Weekly reminders (e.g. ["Monday", "Wednesday"]).
    /// </summary>
    public List<string>? DaysOfWeek { get; init; }

    /// <summary>
    /// Interval length in minutes for Interval reminders (minimum 1).
    /// </summary>
    public int IntervalMinutes { get; init; } = 60;

    public bool IsEnabled { get; init; }

    public bool IsCustom { get; init; }

    public string? CustomAnimationKey { get; init; }

    public DateTimeOffset? NextTriggerTimeUtc { get; init; }

    public DateTimeOffset? SnoozedUntilUtc { get; init; }

    public DateTimeOffset? LastTriggeredUtc { get; init; }
}

/// <summary>
/// Root container document written to %LOCALAPPDATA%\DesktopCompanion\reminders.json.
/// </summary>
public sealed record ReminderStoreDto
{
    public int SchemaVersion { get; init; } = 1;

    public DateTimeOffset LastUpdatedUtc { get; init; } = DateTimeOffset.UtcNow;

    public List<ReminderDto> Reminders { get; init; } = [];
}
