using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Deterministic, timezone- and DST-aware schedule calculator for daily routine reminders.
/// </summary>
public static class ReminderScheduler
{
    public static readonly TimeSpan MissedGracePeriod = TimeSpan.FromMinutes(15);

    private static readonly DayOfWeek[] DefaultWeekdays =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday
    ];

    /// <summary>
    /// Computes the next UTC trigger instant strictly after <paramref name="fromUtc"/>.
    /// Returns null for disabled reminders or one-time reminders that have already completed.
    /// </summary>
    public static DateTimeOffset? CalculateNextTriggerUtc(
        Reminder reminder,
        DateTimeOffset fromUtc,
        TimeZoneInfo? timeZone = null,
        bool isAfterCompletion = false)
    {
        if (!reminder.IsEnabled)
        {
            return null;
        }

        var tz = timeZone ?? TimeZoneInfo.Local;

        return reminder.Recurrence switch
        {
            RecurrenceType.Once => isAfterCompletion
                ? null
                : CalculateNextDailyLocalUtc(reminder.ScheduledTime, fromUtc, tz),
            RecurrenceType.Daily => CalculateNextDailyLocalUtc(reminder.ScheduledTime, fromUtc, tz),
            RecurrenceType.Weekly => CalculateNextWeeklyLocalUtc(reminder.ScheduledTime, reminder.DaysOfWeek, fromUtc, tz),
            RecurrenceType.Interval => fromUtc.AddMinutes(Math.Clamp(reminder.IntervalMinutes, 1, 1440)),
            _ => CalculateNextDailyLocalUtc(reminder.ScheduledTime, fromUtc, tz)
        };
    }

    /// <summary>
    /// Reconciles persisted schedules after an application restart or system clock jump.
    /// Overdue snoozes and reminders within <see cref="MissedGracePeriod"/> remain due;
    /// older missed occurrences advance cleanly to the next future slot.
    /// </summary>
    public static Reminder ReconcileAfterRestart(
        Reminder reminder,
        DateTimeOffset nowUtc,
        TimeZoneInfo? timeZone = null)
    {
        if (!reminder.IsEnabled)
        {
            return reminder with { NextTriggerTimeUtc = null, SnoozedUntilUtc = null };
        }

        var tz = timeZone ?? TimeZoneInfo.Local;

        // Snoozed reminders are explicit user requests — preserve them so they trigger promptly.
        if (reminder.SnoozedUntilUtc.HasValue)
        {
            return reminder;
        }

        if (!reminder.NextTriggerTimeUtc.HasValue)
        {
            return reminder with
            {
                NextTriggerTimeUtc = CalculateNextTriggerUtc(reminder, nowUtc, tz)
            };
        }

        var overdueBy = nowUtc - reminder.NextTriggerTimeUtc.Value;
        if (overdueBy > MissedGracePeriod)
        {
            return reminder with
            {
                NextTriggerTimeUtc = CalculateNextTriggerUtc(reminder, nowUtc, tz)
            };
        }

        return reminder;
    }

    public static bool IsDue(Reminder reminder, DateTimeOffset nowUtc)
    {
        if (!reminder.IsEnabled)
        {
            return false;
        }

        var trigger = reminder.EffectiveTriggerTimeUtc;
        return trigger.HasValue && trigger.Value <= nowUtc;
    }

    private static DateTimeOffset CalculateNextDailyLocalUtc(
        TimeOnly scheduledTime,
        DateTimeOffset fromUtc,
        TimeZoneInfo tz)
    {
        var localNow = TimeZoneInfo.ConvertTime(fromUtc, tz);
        var today = DateOnly.FromDateTime(localNow.DateTime);

        var candidateToday = ToUtcSafe(today, scheduledTime, tz);
        if (candidateToday > fromUtc)
        {
            return candidateToday;
        }

        return ToUtcSafe(today.AddDays(1), scheduledTime, tz);
    }

    private static DateTimeOffset CalculateNextWeeklyLocalUtc(
        TimeOnly scheduledTime,
        IReadOnlyList<DayOfWeek> daysOfWeek,
        DateTimeOffset fromUtc,
        TimeZoneInfo tz)
    {
        var activeDays = daysOfWeek.Count > 0 ? daysOfWeek : DefaultWeekdays;
        var localNow = TimeZoneInfo.ConvertTime(fromUtc, tz);
        var today = DateOnly.FromDateTime(localNow.DateTime);

        for (var offset = 0; offset <= 7; offset++)
        {
            var date = today.AddDays(offset);
            if (!activeDays.Contains(date.DayOfWeek))
            {
                continue;
            }

            var candidateUtc = ToUtcSafe(date, scheduledTime, tz);
            if (candidateUtc > fromUtc)
            {
                return candidateUtc;
            }
        }

        return ToUtcSafe(today.AddDays(7), scheduledTime, tz);
    }

    private static DateTimeOffset ToUtcSafe(DateOnly date, TimeOnly time, TimeZoneInfo tz)
    {
        var unspecified = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);

        // Shift forward over spring-forward DST gaps so scheduled times never throw.
        if (tz.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        var offset = tz.GetUtcOffset(unspecified);
        return new DateTimeOffset(unspecified, offset).ToUniversalTime();
    }
}
