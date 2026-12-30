using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Core.Services;
using DesktopCompanion.Infrastructure.Reminders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class ReminderSystemTests
{
    [Fact]
    public void CreateDefaultReminders_ContainsExpectedBuiltInTypesAndSchedules()
    {
        var nowUtc = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var defaults = ReminderTypeDefinition.CreateDefaultReminders(nowUtc, TimeZoneInfo.Utc);

        Assert.Equal(7, defaults.Count);

        var coffee = Assert.Single(defaults, r => r.Type == ReminderType.CoffeeTime);
        Assert.Equal(new TimeOnly(10, 30), coffee.ScheduledTime);
        Assert.Equal(RecurrenceType.Daily, coffee.Recurrence);
        Assert.True(coffee.IsEnabled);

        var lunch = Assert.Single(defaults, r => r.Type == ReminderType.LunchTime);
        Assert.Equal(new TimeOnly(13, 0), lunch.ScheduledTime);
        Assert.True(lunch.IsEnabled);

        var brk = Assert.Single(defaults, r => r.Type == ReminderType.BreakTime);
        Assert.Equal(new TimeOnly(15, 30), brk.ScheduledTime);
        Assert.True(brk.IsEnabled);

        var water = Assert.Single(defaults, r => r.Type == ReminderType.WaterTime);
        Assert.Equal(RecurrenceType.Interval, water.Recurrence);
        Assert.Equal(60, water.IntervalMinutes);
        Assert.True(water.IsEnabled);

        var endOfWork = Assert.Single(defaults, r => r.Type == ReminderType.EndOfWork);
        Assert.Equal(new TimeOnly(18, 0), endOfWork.ScheduledTime);
        Assert.True(endOfWork.IsEnabled);

        var meeting = Assert.Single(defaults, r => r.Type == ReminderType.MeetingTime);
        Assert.False(meeting.IsEnabled);

        var eyeRest = Assert.Single(defaults, r => r.Type == ReminderType.EyeRest);
        Assert.False(eyeRest.IsEnabled);
    }

    [Fact]
    public void ReminderScheduler_DailyAndWeeklyAndIntervalAndOnce_CalculateCorrectly()
    {
        // Monday 2026-06-01 10:00 UTC
        var nowUtc = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

        var dailyLater = new Reminder
        {
            Id = "d1",
            Title = "Daily Later",
            ScheduledTime = new TimeOnly(10, 30),
            Recurrence = RecurrenceType.Daily,
            IsEnabled = true
        };
        Assert.Equal(
            new DateTimeOffset(2026, 6, 1, 10, 30, 0, TimeSpan.Zero),
            ReminderScheduler.CalculateNextTriggerUtc(dailyLater, nowUtc, TimeZoneInfo.Utc));

        var dailyPassed = dailyLater with { ScheduledTime = new TimeOnly(9, 0) };
        Assert.Equal(
            new DateTimeOffset(2026, 6, 2, 9, 0, 0, TimeSpan.Zero),
            ReminderScheduler.CalculateNextTriggerUtc(dailyPassed, nowUtc, TimeZoneInfo.Utc));

        var weekly = new Reminder
        {
            Id = "w1",
            Title = "Weekly Wed",
            ScheduledTime = new TimeOnly(14, 0),
            Recurrence = RecurrenceType.Weekly,
            DaysOfWeek = [DayOfWeek.Wednesday],
            IsEnabled = true
        };
        Assert.Equal(
            new DateTimeOffset(2026, 6, 3, 14, 0, 0, TimeSpan.Zero),
            ReminderScheduler.CalculateNextTriggerUtc(weekly, nowUtc, TimeZoneInfo.Utc));

        var interval = new Reminder
        {
            Id = "i1",
            Title = "Water",
            Recurrence = RecurrenceType.Interval,
            IntervalMinutes = 45,
            IsEnabled = true
        };
        Assert.Equal(
            nowUtc.AddMinutes(45),
            ReminderScheduler.CalculateNextTriggerUtc(interval, nowUtc, TimeZoneInfo.Utc));

        var once = new Reminder
        {
            Id = "o1",
            Title = "One-time",
            ScheduledTime = new TimeOnly(11, 0),
            Recurrence = RecurrenceType.Once,
            IsEnabled = true
        };
        Assert.Equal(
            new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.Zero),
            ReminderScheduler.CalculateNextTriggerUtc(once, nowUtc, TimeZoneInfo.Utc));
        Assert.Null(ReminderScheduler.CalculateNextTriggerUtc(once, nowUtc, TimeZoneInfo.Utc, isAfterCompletion: true));
    }

    [Fact]
    public void ReminderScheduler_ReconcileAfterRestart_PreservesSnoozeAndSkipsStaleMissed()
    {
        var nowUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        var snoozed = new Reminder
        {
            Id = "s1",
            Title = "Snoozed",
            ScheduledTime = new TimeOnly(10, 0),
            Recurrence = RecurrenceType.Daily,
            IsEnabled = true,
            NextTriggerTimeUtc = nowUtc.AddHours(-2),
            SnoozedUntilUtc = nowUtc.AddMinutes(-1)
        };
        var reconciledSnooze = ReminderScheduler.ReconcileAfterRestart(snoozed, nowUtc, TimeZoneInfo.Utc);
        Assert.Equal(snoozed.SnoozedUntilUtc, reconciledSnooze.SnoozedUntilUtc);
        Assert.True(ReminderScheduler.IsDue(reconciledSnooze, nowUtc));

        var withinGrace = snoozed with { SnoozedUntilUtc = null, NextTriggerTimeUtc = nowUtc.AddMinutes(-5) };
        var reconciledGrace = ReminderScheduler.ReconcileAfterRestart(withinGrace, nowUtc, TimeZoneInfo.Utc);
        Assert.Equal(withinGrace.NextTriggerTimeUtc, reconciledGrace.NextTriggerTimeUtc);

        var staleMissed = snoozed with { SnoozedUntilUtc = null, NextTriggerTimeUtc = nowUtc.AddHours(-2) };
        var reconciledStale = ReminderScheduler.ReconcileAfterRestart(staleMissed, nowUtc, TimeZoneInfo.Utc);
        Assert.Equal(new DateTimeOffset(2026, 6, 2, 10, 0, 0, TimeSpan.Zero), reconciledStale.NextTriggerTimeUtc);
    }

    [Fact]
    public void ReminderQueueService_EnqueuesFifoAndDeduplicatesById()
    {
        var queue = new ReminderQueueService();
        var r1 = new Reminder { Id = "r1", Title = "One" };
        var r2 = new Reminder { Id = "r2", Title = "Two" };

        var o1 = new ActiveReminderOccurrence(r1, "☕", "One", "Msg1", "DrinkCoffee", string.Empty, false, DateTimeOffset.UtcNow);
        var o1Dup = o1 with { DisplayMessage = "Duplicate" };
        var o2 = new ActiveReminderOccurrence(r2, "💧", "Two", "Msg2", "DrinkWater", string.Empty, false, DateTimeOffset.UtcNow);

        Assert.True(queue.Enqueue(o1));
        Assert.False(queue.Enqueue(o1Dup));
        Assert.True(queue.Enqueue(o2));
        Assert.False(queue.Enqueue(o2));

        Assert.Equal("r1", queue.Current?.Reminder.Id);
        Assert.Equal(1, queue.PendingCount);

        var next = queue.CompleteCurrentAndAdvance();
        Assert.Equal("r2", next?.Reminder.Id);
        Assert.Equal(0, queue.PendingCount);

        Assert.Null(queue.CompleteCurrentAndAdvance());
        Assert.Null(queue.Current);
    }

    [Fact]
    public async Task ReminderAnimationService_ResolvesManifestOverrideAndFallsBackSafely()
    {
        var character = new CharacterDefinition
        {
            Id = "test.char",
            DisplayName = "Test",
            RootDirectory = Path.GetTempPath(),
            ModelEntryFile = "model.model3.json",
            ReminderAnimations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CoffeeTime"] = "CustomSipCoffee"
            }
        };

        var coffee = new Reminder { Id = "c1", Type = ReminderType.CoffeeTime, Title = "Coffee" };
        var water = new Reminder { Id = "w1", Type = ReminderType.WaterTime, Title = "Water" };
        var customWithKey = new Reminder { Id = "k1", Type = ReminderType.Custom, Title = "Stretch", CustomAnimationKey = "MyStretch" };

        var serviceWithoutPlayer = new ReminderAnimationService(NullLogger<ReminderAnimationService>.Instance);
        Assert.Equal("CustomSipCoffee", serviceWithoutPlayer.ResolveAnimationKey(coffee, character));
        Assert.Equal("DrinkWater", serviceWithoutPlayer.ResolveAnimationKey(water, character));
        Assert.Equal("MyStretch", serviceWithoutPlayer.ResolveAnimationKey(customWithKey, character));

        var noCharResult = await serviceWithoutPlayer.PlayForReminderAsync(coffee, null);
        Assert.Equal(ReminderAnimationOutcome.NoActiveCharacter, noCharResult.Outcome);

        var idleResult = await serviceWithoutPlayer.PlayForReminderAsync(coffee, character);
        Assert.Equal(ReminderAnimationOutcome.IdleFallback, idleResult.Outcome);

        var throwingService = new ReminderAnimationService(
            NullLogger<ReminderAnimationService>.Instance,
            new ThrowingAnimationPlayer());
        var safeResult = await throwingService.PlayForReminderAsync(coffee, character);
        Assert.Equal(ReminderAnimationOutcome.IdleFallback, safeResult.Outcome);
        Assert.Equal("CustomSipCoffee", safeResult.RequestedKey);
    }

    [Fact]
    public async Task JsonReminderRepository_RoundTripsAndRecoversFromCorruptJson()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"dc-rem-test-{Guid.NewGuid():N}");
        try
        {
            var paths = new TempStoragePathProvider(tempRoot);
            using var repo = new JsonReminderRepository(paths, NullLogger<JsonReminderRepository>.Instance);

            var expected = new[]
            {
                new Reminder
                {
                    Id = "builtin.coffeetime",
                    Type = ReminderType.CoffeeTime,
                    Title = "Coffee Time",
                    Message = "Break!",
                    ScheduledTime = new TimeOnly(10, 45),
                    Recurrence = RecurrenceType.Weekly,
                    DaysOfWeek = [DayOfWeek.Monday, DayOfWeek.Friday],
                    IntervalMinutes = 60,
                    IsEnabled = true,
                    IsCustom = false,
                    CustomAnimationKey = "Sip",
                    NextTriggerTimeUtc = new DateTimeOffset(2026, 6, 1, 10, 45, 0, TimeSpan.Zero)
                }
            };

            await repo.SaveAsync(expected);
            var loaded = await repo.LoadAsync();

            var item = Assert.Single(loaded);
            Assert.Equal("builtin.coffeetime", item.Id);
            Assert.Equal(ReminderType.CoffeeTime, item.Type);
            Assert.Equal(new TimeOnly(10, 45), item.ScheduledTime);
            Assert.Equal(RecurrenceType.Weekly, item.Recurrence);
            Assert.Equal(new[] { DayOfWeek.Monday, DayOfWeek.Friday }, item.DaysOfWeek);
            Assert.Equal("Sip", item.CustomAnimationKey);
            Assert.True(item.IsEnabled);

            await File.WriteAllTextAsync(repo.RemindersFilePath, "{ not-valid-json");
            var recovered = await repo.LoadAsync();
            Assert.Empty(recovered);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ReminderService_SupportsCustomCrud_TestPreview_Snooze_Dismiss_AndComplete()
    {
        var now = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
        var clock = new TestTimeProvider(now);
        var repo = new InMemoryReminderRepository();
        var queue = new ReminderQueueService();
        var anim = new ReminderAnimationService(NullLogger<ReminderAnimationService>.Instance);
        var coordinator = new FakeCoordinator();

        await using var service = new ReminderService(
            repo,
            queue,
            anim,
            coordinator,
            clock,
            NullLogger<ReminderService>.Instance);

        await service.InitializeAsync();
        Assert.Equal(7, service.Reminders.Count);

        // Built-in cannot be deleted.
        var builtInId = service.Reminders.First(r => !r.IsCustom).Id;
        await service.DeleteCustomReminderAsync(builtInId);
        Assert.Contains(service.Reminders, r => r.Id == builtInId);

        // Custom can be created, tested, snoozed, dismissed, completed, and deleted.
        var custom = await service.SaveReminderAsync(new Reminder
        {
            Id = "custom.stretch",
            Type = ReminderType.Custom,
            Title = "Quick Stretch",
            Message = "Stand up!",
            ScheduledTime = new TimeOnly(10, 0),
            Recurrence = RecurrenceType.Daily,
            IsEnabled = true,
            IsCustom = true
        });
        Assert.Contains(service.Reminders, r => r.Id == custom.Id);

        await service.TestReminderAsync(custom.Id);
        Assert.NotNull(queue.Current);
        Assert.True(queue.Current!.IsTestPreview);

        await service.SnoozeCurrentAsync(10);
        Assert.Null(queue.Current);
        var snoozed = service.Reminders.First(r => r.Id == custom.Id);
        Assert.Equal(now.AddMinutes(10), snoozed.SnoozedUntilUtc);

        await service.TestReminderAsync(custom.Id);
        await service.DismissCurrentAsync();
        Assert.Null(queue.Current);

        await service.TestReminderAsync(custom.Id);
        await service.CompleteCurrentAsync();
        Assert.Null(queue.Current);

        await service.DeleteCustomReminderAsync(custom.Id);
        Assert.DoesNotContain(service.Reminders, r => r.Id == custom.Id);
    }

    private sealed class ThrowingAnimationPlayer : IReminderAnimationPlayer
    {
        public Task<ReminderAnimationResult> TryPlayAsync(
            CharacterDefinition character,
            string? animationKey,
            string genericFallbackKey,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated animation failure.");
    }

    private sealed class InMemoryReminderRepository : IReminderRepository
    {
        private List<Reminder> _items = [];

        public Task<IReadOnlyList<Reminder>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Reminder>>(_items.ToArray());

        public Task SaveAsync(IReadOnlyList<Reminder> reminders, CancellationToken cancellationToken = default)
        {
            _items = reminders.ToList();
            return Task.CompletedTask;
        }
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public TestTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class TempStoragePathProvider : IStoragePathProvider
    {
        public TempStoragePathProvider(string root)
        {
            AppDataRootDirectory = root;
            SettingsFilePath = Path.Combine(root, "settings.json");
            BuiltInCharactersDirectory = Path.Combine(root, "BuiltIn");
            InstalledCharacterPacksDirectory = Path.Combine(root, "Characters");
            LogsDirectory = Path.Combine(root, "Logs");
        }

        public string AppDataRootDirectory { get; }
        public string SettingsFilePath { get; }
        public string BuiltInCharactersDirectory { get; }
        public string InstalledCharacterPacksDirectory { get; }
        public string LogsDirectory { get; }

        public void EnsureDirectoriesExist()
        {
            Directory.CreateDirectory(AppDataRootDirectory);
            Directory.CreateDirectory(LogsDirectory);
        }
    }

    private sealed class FakeCoordinator : IActiveCharacterCoordinator
    {
        public CharacterDefinition? ActiveCharacter { get; private set; }

        public CompanionState State { get; private set; } = CompanionState.Idle;

        public event EventHandler<ActiveCharacterChangedEventArgs>? ActiveCharacterChanged;

        public Task<CharacterActivationResult> ActivateCharacterAsync(
            string characterId,
            CancellationToken cancellationToken = default)
        {
            ActiveCharacter = new CharacterDefinition
            {
                Id = characterId,
                DisplayName = characterId,
                RootDirectory = Path.GetTempPath(),
                ModelEntryFile = "model.model3.json"
            };
            State = CompanionState.Active;
            ActiveCharacterChanged?.Invoke(this, new ActiveCharacterChangedEventArgs(ActiveCharacter, State));
            return Task.FromResult(new CharacterActivationResult(true, State, null, ActiveCharacter));
        }

        public Task DeactivateCharacterAsync(CancellationToken cancellationToken = default)
        {
            ActiveCharacter = null;
            State = CompanionState.Idle;
            ActiveCharacterChanged?.Invoke(this, new ActiveCharacterChangedEventArgs(null, State));
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
