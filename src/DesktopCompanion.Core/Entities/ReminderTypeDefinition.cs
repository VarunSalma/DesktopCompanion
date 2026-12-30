using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Entities;

/// <summary>
/// Metadata describing a built-in daily routine reminder type, its default copy,
/// logical animation key, icon, and suggested schedule.
/// </summary>
public sealed record ReminderTypeDefinition(
    ReminderType Type,
    string DefaultTitle,
    string DefaultMessage,
    string Icon,
    string? DefaultAnimationKey,
    TimeOnly DefaultScheduledTime,
    RecurrenceType DefaultRecurrence,
    int DefaultIntervalMinutes,
    bool DefaultEnabled)
{
    public const string GenericNotificationAnimationKey = "Notification";

    public static IReadOnlyList<ReminderTypeDefinition> All { get; } =
    [
        new(
            ReminderType.CoffeeTime,
            "Coffee Time",
            "Coffee time! Let's recharge! ☕",
            "☕",
            "DrinkCoffee",
            new TimeOnly(10, 30),
            RecurrenceType.Daily,
            60,
            DefaultEnabled: true),
        new(
            ReminderType.LunchTime,
            "Lunch Time",
            "It's lunchtime! Don't skip your meal! 🍱",
            "🍱",
            "EatLunch",
            new TimeOnly(13, 0),
            RecurrenceType.Daily,
            60,
            DefaultEnabled: true),
        new(
            ReminderType.BreakTime,
            "Break Time",
            "Take a little break. You deserve it! 😌",
            "😌",
            "Stretch",
            new TimeOnly(15, 30),
            RecurrenceType.Daily,
            60,
            DefaultEnabled: true),
        new(
            ReminderType.WaterTime,
            "Water Time",
            "Stay hydrated! Drink some water. 💧",
            "💧",
            "DrinkWater",
            new TimeOnly(10, 0),
            RecurrenceType.Interval,
            60,
            DefaultEnabled: true),
        new(
            ReminderType.MeetingTime,
            "Meeting Time",
            "Your meeting is about to start! 📅",
            "📅",
            "CheckClock",
            new TimeOnly(11, 0),
            RecurrenceType.Daily,
            60,
            DefaultEnabled: false),
        new(
            ReminderType.EyeRest,
            "Eye Rest",
            "Give your eyes a little rest. 👀",
            "👀",
            "EyeRest",
            new TimeOnly(14, 0),
            RecurrenceType.Interval,
            20,
            DefaultEnabled: false),
        new(
            ReminderType.EndOfWork,
            "End of Work",
            "Great work today! Time to relax! 🏠",
            "🏠",
            "Wave",
            new TimeOnly(18, 0),
            RecurrenceType.Daily,
            60,
            DefaultEnabled: true),
        new(
            ReminderType.Custom,
            "Custom Reminder",
            "Reminder!",
            "🔔",
            GenericNotificationAnimationKey,
            new TimeOnly(9, 0),
            RecurrenceType.Daily,
            60,
            DefaultEnabled: false)
    ];

    public static ReminderTypeDefinition Get(ReminderType type) =>
        All.FirstOrDefault(d => d.Type == type) ?? All[^1];

    public static IReadOnlyList<Reminder> CreateDefaultReminders(DateTimeOffset nowUtc, TimeZoneInfo? timeZone = null)
    {
        var tz = timeZone ?? TimeZoneInfo.Local;
        var result = new List<Reminder>();

        foreach (var def in All)
        {
            if (def.Type == ReminderType.Custom)
            {
                continue;
            }

            var reminder = new Reminder
            {
                Id = $"builtin.{def.Type.ToString().ToLowerInvariant()}",
                Type = def.Type,
                Title = def.DefaultTitle,
                Message = def.DefaultMessage,
                ScheduledTime = def.DefaultScheduledTime,
                Recurrence = def.DefaultRecurrence,
                IntervalMinutes = def.DefaultIntervalMinutes,
                IsEnabled = def.DefaultEnabled,
                IsCustom = false
            };

            if (reminder.IsEnabled)
            {
                reminder = reminder with
                {
                    NextTriggerTimeUtc = Services.ReminderScheduler.CalculateNextTriggerUtc(reminder, nowUtc, tz)
                };
            }

            result.Add(reminder);
        }

        return result;
    }
}
